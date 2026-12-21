// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.Input;
using Kopru.App.Controls;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// One of the other controllers on the Overview, in its card beside the selected one's: the drawing, its name and battery
// (with a pill while it runs a profile of its own), the type games see while its virtual controller runs, its profile
// picker, and at the bottom its link line with its slot name and a button that makes it the selected controller.
// Rebuilt by the picker whenever what it shows changed (ControllerPickerViewModel.Refresh).
public sealed class PadCardViewModel(ControllerChipViewModel chip, ControllerPickerViewModel owner, Func<string> gameSees) : ViewModelBase
{
	public ControllerChipViewModel Chip { get; } = chip;
	public string Id => Chip.Id;
	public string Name => Chip.Name;
	public bool IsEdge => Chip.IsEdge;
	public bool HasBattery => Chip.HasBattery;
	public double BatteryPercent => Chip.BatteryPercent;
	public bool IsCharging => Chip.IsCharging;
	public string BatteryShort => Chip.BatteryShort;
	public string SlotText => Chip.SlotText;
	public string SlotNumber => Chip.SlotNumber;

	// Its virtual controller runs: the type games see (the same type for every controller), and the link in the accent.
	public bool IsRunning => Chip.Entry.State == BridgeState.Running;
	public string GameSeesText => gameSees();

	// The link line: the other controllers are on Bluetooth (BridgeManager binds one Bluetooth DualSense per slot).
	public LinkUse BluetoothUse => IsRunning ? LinkUse.InUse : LinkUse.Standby;
	// (Waiting means for the real controller: its virtual controller passes nothing on yet.)
	public string LinkText => Chip.Entry.State switch
	{
		BridgeState.Running => Text.HeroLinkBluetooth(),
		BridgeState.WaitingForController => Text.OverviewWaitingController(),
		BridgeState.Connecting => Text.BridgeConnecting(),
		_ => Text.BridgeStateStopped()
	};
	// The compact row's Bluetooth mark (accent only while it runs): its state as a sentence, so a muted mark says why.
	public string LinkTip => Chip.Entry.State switch
	{
		BridgeState.Running => Text.HeroLinkBluetooth(),
		BridgeState.WaitingForController => Text.HealthBridgeWaiting(),
		BridgeState.Connecting => Text.BridgeConnecting(),
		_ => Text.BridgeStateStopped()
	};

	public string SelectText => Text.OverviewShowPad();
	public IRelayCommand SelectCommand => Chip.SelectCommand;

	// Its profile: the global settings or a profile of its own.
	public IReadOnlyList<ControllerProfileOption> ProfileOptions => owner.ProfileOptions;
	public string ProfileLabel => Text.ControllerProfileLabel();
	public ControllerProfileOption? Profile
	{
		get => owner.ProfileOf(Id);
		set
		{
			if (value != null)
			{
				owner.AssignProfile(Id, value.Id);
			}
		}
	}
	public bool HasOwnProfile => owner.HasOwnProfile(Id);
	public string OwnProfileText => Text.QuickOwnProfile();
}
