// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// The Windows playback / recording device pickers (Quick Settings and Settings) and the mic button setting.
public static partial class Text
{
	public static string AudioOutput(Language? l = null) => T(l, "Audio.Output");

	public static string AudioInput(Language? l = null) => T(l, "Audio.Input");

	public static string AudioOutputHint(Language? l = null) => T(l, "Audio.OutputHint");

	public static string AudioInputHint(Language? l = null) => T(l, "Audio.InputHint");

	// The virtual controller's own endpoints; slot: shown when several controllers run.
	public static string ControllerSpeakerDevice(int? slot = null, Language? l = null) => slot is int s
		? T(l, "Controller.SpeakerDevice.Slot", A("slot", s))
		: T(l, "Controller.SpeakerDevice");

	// The same output while headphones are in the controller's jack (the sound goes to them, not the speaker).
	public static string ControllerHeadphonesDevice(int? slot = null, Language? l = null) => slot is int s
		? T(l, "Controller.HeadphonesDevice.Slot", A("slot", s))
		: T(l, "Controller.HeadphonesDevice");

	// The controller's microphone endpoint while a headset's mic is in the jack.
	public static string HeadsetMicDevice(int? slot = null, Language? l = null) => slot is int s
		? T(l, "Controller.HeadsetMicDevice.Slot", A("slot", s))
		: T(l, "Controller.HeadsetMicDevice");

	public static string ControllerMicDevice(int? slot = null, Language? l = null) => slot is int s
		? T(l, "Controller.MicDevice.Slot", A("slot", s))
		: T(l, "Controller.MicDevice");

	public static string AudioDevicesUnavailable(Language? l = null) => T(l, "Audio.DevicesUnavailable");

	// The Quick Settings card has one short line (the tooltip has the full sentence).
	public static string AudioDevicesUnavailableShort(Language? l = null) => T(l, "Audio.DevicesUnavailableShort");

	public static string AudioDeviceNotChanged(Language? l = null) => T(l, "Audio.DeviceNotChanged");

	public static string MicButtonModeLabel(Language? l = null) => T(l, "Mic.ButtonModeLabel");

	public static string MicButtonModeHint(Language? l = null) => T(l, "Mic.ButtonModeHint");

	// The mic button's light: lit while the microphone is on (default) or only while it is muted or off.
	public static string MicLedWhenLive(Language? l = null) => T(l, "Mic.LedWhenLive");

	// The Overview's mic light toggle (on: the light follows the setting above, off: always dark).
	public static string QuickMicLed(Language? l = null) => T(l, "Quick.MicLed");
	public static string QuickMicLedTip(Language? l = null) => T(l, "Quick.MicLedTip");

	// The Overview's other controllers: a card's button that selects it, the empty card's caption, the pill of a controller on
	// a profile of its own, and the quick rows' notes (short on the row, whole in the tooltip; a setting the type lacks).
	public static string OverviewShowPad(Language? l = null) => T(l, "Overview.ShowPad");
	public static string OverviewPadPlaceholder(Language? l = null) => T(l, "Overview.PadPlaceholder");
	public static string QuickOwnProfile(Language? l = null) => T(l, "Quick.OwnProfile");
	public static string QuickOwnProfileShort(string name, Language? l = null) => T(l, "Quick.OwnProfileShort", A("name", name));
	public static string QuickNotForPad(string name, Language? l = null) => T(l, "Quick.NotForPad", A("name", name));
	public static string QuickNotOnThisType(Language? l = null) => T(l, "Quick.NotOnThisType");

	public static string MicLedWhenLiveShort(Language? l = null) => T(l, "Mic.LedWhenLiveShort");

	public static string MicButtonMute(Language? l = null) => T(l, "Mic.ButtonMute");

	public static string MicButtonTurnOff(Language? l = null) => T(l, "Mic.ButtonTurnOff");

	// The Quick Settings row has room for a short word only (the tooltip explains).
	public static string MicButtonTurnOffShort(Language? l = null) => T(l, "Mic.ButtonTurnOffShort");

	public static string MicStateMuted(Language? l = null) => T(l, "Mic.StateMuted");

	// The toast after a press of the mic button: the title says what happened in the button's mode ("Kapat": on / off,
	// "Sessize Al": on / muted; a PC microphone is muted in both, shown as "off" in the "Kapat" mode), the body which
	// microphone it was (or why nothing changed).
	public static string MicToastTitle(Audio.MicPress press, Audio.MicButtonMode mode, Language? l = null) => press switch
	{
		Audio.MicPress.ControllerOn or Audio.MicPress.ControllerUnmuted or Audio.MicPress.PcUnmuted => T(l, "Mic.ToastTitle.On"),
		Audio.MicPress.ControllerMuted => T(l, "Mic.ToastTitle.Muted"),
		Audio.MicPress.PcMuted when mode == Audio.MicButtonMode.Mute => T(l, "Mic.ToastTitle.Muted"),
		_ => T(l, "Mic.ToastTitle.Off")
	};

	public static string MicToastBody(Audio.MicPress press, Language? l = null) => press switch
	{
		Audio.MicPress.PcMuted or Audio.MicPress.PcUnmuted => T(l, "Mic.ToastBody.Pc"),
		Audio.MicPress.Ignored => T(l, "Mic.ToastBody.LowPower"),
		_ => T(l, "Mic.ToastBody.Controller")
	};

	// Quick Settings: the shortcuts tile is half as wide now.
	public static string QuickShortcutsShort(Language? l = null) => T(l, "Quick.ShortcutsShort");

	public static string QuickOutputTip(Language? l = null) => T(l, "Quick.OutputTip");

	public static string QuickInputTip(Language? l = null) => T(l, "Quick.InputTip");

	// The Sound card's System Volume row: the selected sound output's volume (Windows' own), the speaker icon mutes it.
	public static string SystemVolume(Language? l = null) => T(l, "Quick.SystemVolume");

	public static string SystemVolumeTip(Language? l = null) => T(l, "Quick.SystemVolumeTip");

	public static string SystemVolumeMute(Language? l = null) => T(l, "Quick.SystemVolumeMute");

	public static string SystemVolumeUnmute(Language? l = null) => T(l, "Quick.SystemVolumeUnmute");

	// The Sound part's controller row: the app's own controller speaker volume (the headphones' while they are plugged in),
	// its gamepad icon the Speaker tile's switch.
	public static string QuickControllerVolume(Language? l = null) => T(l, "Quick.ControllerVolume");

	public static string QuickControllerHeadphoneVolume(Language? l = null) => T(l, "Quick.ControllerHeadphoneVolume");

	public static string QuickControllerVolumeTip(Language? l = null) => T(l, "Quick.ControllerVolumeTip");

	public static string QuickControllerSpeakerOff(Language? l = null) => T(l, "Quick.ControllerSpeakerOff");

	public static string QuickControllerSpeakerOn(Language? l = null) => T(l, "Quick.ControllerSpeakerOn");

	// The Sound part's - / + buttons (every row).
	public static string VolumeDown(Language? l = null) => T(l, "Quick.VolumeDown");

	public static string VolumeUp(Language? l = null) => T(l, "Quick.VolumeUp");

	// The Sound part's microphone row: the selected microphone's level (Windows' own), the mic icon mutes it.
	public static string MicVolume(Language? l = null) => T(l, "Quick.MicVolume");

	public static string MicVolumeTip(Language? l = null) => T(l, "Quick.MicVolumeTip");

	public static string MicMute(Language? l = null) => T(l, "Quick.MicMute");

	public static string MicUnmute(Language? l = null) => T(l, "Quick.MicUnmute");

	// The mixer: opened from the Sound part; the sound devices and one row per app that plays sound.
	public static string Mixer(Language? l = null) => T(l, "Mixer.Title");

	public static string MixerTip(Language? l = null) => T(l, "Mixer.Tip");

	public static string MixerApps(Language? l = null) => T(l, "Mixer.Apps");

	public static string MixerNoApps(Language? l = null) => T(l, "Mixer.NoApps");

	public static string MixerSystemSounds(Language? l = null) => T(l, "Mixer.SystemSounds");

	public static string MixerWindowsSettings(Language? l = null) => T(l, "Mixer.WindowsSettings");

	public static string QuickMicButtonTip(Language? l = null) => T(l, "Quick.MicButtonTip");

	public static string QuickMicTileTip(Language? l = null) => T(l, "Quick.MicTileTip");

	public static string QuickMicOffInSettings(Language? l = null) => T(l, "Quick.MicOffInSettings");

	public static string QuickMicOffInSettingsTip(Language? l = null) => T(l, "Quick.MicOffInSettingsTip");
}
