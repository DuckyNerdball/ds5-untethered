// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.App.Services;
using Kopru.Core.Bridge;

namespace Kopru.App.ViewModels;

// Low Power mode: an override on top of the active profile, applied only to what goes to the controller (see
// Core LowPower). The values here and in the profile stay the user's; only the switch itself is saved.
public sealed partial class SettingsState
{
	private readonly LowPowerAutoSwitch _autoLowPowerSwitch = new();

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(KeepOnWhileChargingAvailable))]
	private bool _lowPowerOn;

	// Turn Low Power on when the battery drops below 20 % while not charging (once per discharge).
	[ObservableProperty]
	private bool _autoLowPower;

	// What the controller gets: the settings with Low Power on top (it turns the light, speaker and microphone off).
	public ControllerSettings Effective(ControllerSettings settings) => LowPower.Apply(settings, LowPowerOn);

	partial void OnAutoLowPowerChanged(bool value)
	{
		if (!_loading)
		{
			CheckAutoLowPower();
		}
	}

	private void InitLowPower() => _service.StateChanged += (_, _) => RunOnUi(CheckAutoLowPower);

	// On every state change (battery readings included). Low Power is one switch for every controller (it goes into the
	// settings all of them get), so with several controllers it follows the lowest battery among those not charging: the
	// controller about to run out is the one to save, and one switch can't act per controller. Charging only counts when
	// every controller with a reading charges.
	private void CheckAutoLowPower()
	{
		(double? percent, bool charging) = LowestBattery();
		if (_autoLowPowerSwitch.Update(AutoLowPower, percent, charging, LowPowerOn))
		{
			LowPowerOn = true;
		}
	}

	private (double? Percent, bool Charging) LowestBattery()
	{
		List<ControllerEntry> read = [.. _service.Controllers.Where(c => c.HasBattery)];
		if (read.Count == 0)
		{
			return (_service.IsConnected && _service.HasBattery ? _service.BatteryPercent : null, _service.IsCharging);
		}
		ControllerEntry? draining = read.Where(c => !c.IsCharging).MinBy(c => c.BatteryPercent);
		return draining != null ? (draining.BatteryPercent, false) : (read.Min(c => c.BatteryPercent), true);
	}
}
