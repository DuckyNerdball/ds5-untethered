// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// User-facing texts of several controllers at once (player slots, the controller list and selector, per-controller profile).
public static partial class Text
{
	public static string ControllerSlotName(int slot, Language? l = null) => T(l, "Controller.SlotName", A("slot", slot));

	public static string ControllerCount(int count, Language? l = null) => T(l, "Controller.Count", A("count", count));

	public static string ControllerSelectorLabel(Language? l = null) => T(l, "Controller.SelectorLabel");

	public static string ControllerSelectorHelp(Language? l = null) => T(l, "Controller.SelectorHelp");

	public static string ControllerProfileLabel(Language? l = null) => T(l, "Controller.ProfileLabel");

	public static string ControllerProfileGlobal(Language? l = null) => T(l, "Controller.ProfileGlobal");

	// What the Light and Controller pages edit for the selected controller (the line under their title): the label, the
	// profile's name (shown semibold) and whom it reaches.
	public static string ControllerEditingLabel(Language? l = null) => T(l, "Controller.EditingLabel");

	public static string ControllerGlobalProfile(Language? l = null) => T(l, "Controller.GlobalProfile");

	public static string ControllerEditingGlobalScope(Language? l = null) => T(l, "Controller.EditingGlobalScope");

	public static string ControllerEditingOwnScope(string controller, Language? l = null) => T(l, "Controller.EditingOwnScope", A("controller", controller));

	public static string ControllerEditingSharedScope(Language? l = null) => T(l, "Controller.EditingSharedScope");

	// The Controller page's reset beside the tabs (stick and trigger tuning): short, so it fits beside the tab strip and
	// the colour tile in every language; what it resets in its tooltip.
	public static string ControllerResetTuning(Language? l = null) => T(l, "Controller.ResetTuning");

	public static string ControllerResetTuningTip(Language? l = null) => T(l, "Controller.ResetTuningTip");

	// The Light page: a controller in slot 2-4 shows its own number on the player LEDs, not the chosen pattern.
	public static string LightPlayerSlotHint(int slot, Language? l = null) => T(l, "Light.PlayerSlotHint", A("slot", slot));

	public static string NotifyControllerConnectedTitle(int slot, Language? l = null) => T(l, "Notify.ControllerConnectedTitle", A("slot", slot));

	public static string NotifyControllerDisconnectedTitle(int slot, Language? l = null) => T(l, "Notify.ControllerDisconnectedTitle", A("slot", slot));

	// Battery and link notices with several controllers: "DualSense Edge (Controller 2)" over what happened.
	public static string NotifyPadTitle(string name, int slot, Language? l = null) => T(l, "Notify.PadTitle", A("name", name), A("slot", slot));

	public static string NotifyPadBatteryLowBody(double percent, Language? l = null) => T(l, "Notify.PadBatteryLowBody", A("percent", percent, "F0"));

	public static string NotifyPadBatteryCriticalBody(double percent, Language? l = null) =>
		T(l, "Notify.PadBatteryCriticalBody", A("percent", percent, "F0"));

	public static string NotifyPadChargedBody(Language? l = null) => T(l, "Notify.PadChargedBody");

	public static string NotifyPadLinkBody(Language? l = null) => T(l, "Notify.PadLinkBody");

	// A controller beyond the last player slot was left out.
	public static string NotifyTooManyTitle(int count, Language? l = null) => T(l, "Notify.TooManyTitle", A("count", count));

	public static string NotifyTooManyBody(Language? l = null) => T(l, "Notify.TooManyBody");

	// The tray tooltip with several controllers: one line each, or the lowest battery when they don't fit.
	public static string TrayPadBattery(int slot, string name, double percent, Language? l = null) =>
		T(l, "Tray.PadBattery", A("slot", slot), A("name", name), A("percent", percent, "F0"));

	public static string TrayLowestBattery(string name, int slot, double percent, Language? l = null) =>
		T(l, "Tray.LowestBattery", A("name", name), A("slot", slot), A("percent", percent, "F0"));
}
