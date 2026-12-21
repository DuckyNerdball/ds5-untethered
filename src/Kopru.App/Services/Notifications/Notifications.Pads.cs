// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.App.ViewModels;
using Kopru.Core.Localization;

namespace Kopru.App.Services;

// Battery and weak link notices for every connected controller, not only the selected one. Each controller keeps its own
// thresholds (once per discharge, see CheckBattery). With several controllers the toast names the controller and its
// slot ("DualSense Edge (Controller 2)") and skips the per-type cooldown (two controllers may run low together); a single
// controller gets the usual texts. Services without a controller list keep the single-controller checks.
public sealed partial class NotificationCenter
{
	private sealed class PadBatteryState
	{
		public bool Low;
		public bool Critical;
		public bool Charged;
		public bool WasCharging;
	}

	private readonly Dictionary<string, PadBatteryState> _padBattery = new(StringComparer.OrdinalIgnoreCase);

	// "DualSense Edge (Controller 2)": the controller's name (the user's own or the model) and its slot.
	private string PadTitle(ControllerEntry c) => Text.NotifyPadTitle(_settings.ControllerName(c), c.Slot);

	// Caller holds _gate. False when the service has no controller list (the single-controller check runs instead).
	private bool CheckPadBatteries(List<AppNotification> pending)
	{
		IReadOnlyList<ControllerEntry> list = _service.Controllers;
		if (list.Count == 0)
		{
			return false;
		}
		bool many = list.Count > 1;
		double low = SettingsState.ClampBatteryAlert(_settings.LowBatteryAlert);
		bool warn = low > 0;
		foreach (ControllerEntry c in list)
		{
			if (!_padBattery.TryGetValue(c.Id, out PadBatteryState? state))
			{
				state = new PadBatteryState { WasCharging = c.IsCharging };
				_padBattery[c.Id] = state;
			}
			if (!c.HasBattery)
			{
				continue;
			}
			double percent = Math.Round(c.BatteryPercent);
			bool charging = c.IsCharging;
			if (charging || percent > Math.Max(BatteryRearmPercent, low + BatteryRearmMargin))
			{
				state.Low = state.Critical = false;
			}
			if (percent < 95)
			{
				state.Charged = false;
			}
			Kopru.App.Controls.PadLook look = _settings.LookOf(c.Id, c.IsEdge);
			AppNotification? n = null;
			if (warn && !charging && percent <= CriticalBatteryPercent && !state.Critical)
			{
				state.Critical = state.Low = true;
				n = many
					? new(NotificationType.BatteryCritical, NotificationKind.Error, PadTitle(c), Text.NotifyPadBatteryCriticalBody(percent), AppPage.Overview,
						percent, c.IsEdge, Look: look)
					: new(NotificationType.BatteryCritical, NotificationKind.Error, Text.NotifyBatteryCriticalTitle(), Text.NotifyBatteryCriticalBody(percent),
						AppPage.Overview, percent, c.IsEdge, Look: look);
			}
			else if (warn && low > CriticalBatteryPercent && !charging && percent <= low && !state.Low)
			{
				state.Low = true;
				n = many
					? new(NotificationType.BatteryLow, NotificationKind.Warning, PadTitle(c), Text.NotifyPadBatteryLowBody(percent), AppPage.Overview, percent,
						c.IsEdge, Look: look)
					: new(NotificationType.BatteryLow, NotificationKind.Warning, Text.NotifyBatteryLowTitle(), Text.NotifyBatteryLowBody(percent),
						AppPage.Overview, percent, c.IsEdge, Look: look);
			}
			AddPadNotice(pending, n, many);
			if (percent >= 100 && (charging || state.WasCharging) && !state.Charged)
			{
				state.Charged = true;
				AddPadNotice(pending, many
					? new(NotificationType.Charged, NotificationKind.Success, PadTitle(c), Text.NotifyPadChargedBody(), AppPage.Overview, 100, c.IsEdge, charging,
						Look: look)
					: new(NotificationType.Charged, NotificationKind.Success, Text.NotifyChargedTitle(), Text.NotifyChargedBody(), AppPage.Overview, 100,
						c.IsEdge, charging, Look: look), many);
			}
			state.WasCharging = charging;
		}
		return true;
	}

	// Caller holds _gate.
	private void AddPadNotice(List<AppNotification> pending, AppNotification? n, bool many)
	{
		if (n == null)
		{
			return;
		}
		if (many)
		{
			_slotNotices.Add(n);
		}
		pending.Add(n);
	}

	// The weak link warning of every controller whose link stayed weak (several controllers; one controller uses the
	// selected controller's check). Acknowledged per controller, only when shown. False: not several controllers.
	private bool CheckPadLinks()
	{
		IReadOnlyList<ControllerEntry> list = _service.Controllers;
		if (list.Count < 2)
		{
			return false;
		}
		foreach (ControllerEntry c in list)
		{
			if (c.Link is not { WarningDue: true })
			{
				continue;
			}
			AppNotification n = new(NotificationType.LinkWeak, NotificationKind.Warning, PadTitle(c), Text.NotifyPadLinkBody(), AppPage.Overview,
				IsEdge: c.IsEdge, Look: _settings.LookOf(c.Id, c.IsEdge));
			lock (_gate)
			{
				_slotNotices.Add(n);
			}
			if (Post(n))
			{
				_service.AcknowledgeLinkWarning(c.Id);
			}
			// Only Post reads the mark, and a warning that stays blocked comes back with every status update.
			lock (_gate)
			{
				_slotNotices.Remove(n);
			}
		}
		return true;
	}

	// A controller beyond the last slot was left out ("Up To 4 Controllers").
	public static AppNotification ControllerIgnored() =>
		new(NotificationType.TooManyControllers, NotificationKind.Warning, Text.NotifyTooManyTitle(Kopru.Core.Bridge.BridgeManager.MaxControllers),
			Text.NotifyTooManyBody(), AppPage.Overview);
}
