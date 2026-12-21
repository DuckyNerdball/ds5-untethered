// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.App.Services;
using Kopru.Core.Audio;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// The mic button ("Mikrofon Tuşu", global, not per profile) and the microphone it acts on: always the Windows default
// recording device chosen in the "Mikrofon" picker (Core MicButtonRules). The controller's button and the Quick Settings
// Microphone tile do the same thing (PressMicButton); the Settings "pass microphone to games" switch stays the controller
// microphone feature switch (MicEnabled). MicMuted (the "Mute" mode's state) lasts for this run only.
// Several controllers: each controller's button mutes (or, in "Turn Off" mode, turns off) that controller's own
// microphone only (IControllerService.SetControllerMic, which its mute LED follows); the global switch stays global, so a
// press while it is off turns it on for all, and turning it off ends every controller's own state. A controller left
// alone again gets the global microphone back with its next press. A selected PC microphone is one for all (unchanged).
public sealed partial class SettingsState
{
	[ObservableProperty]
	private MicButtonMode _micButtonMode = MicButtonMode.TurnOff;

	[ObservableProperty]
	private bool _micMuted;

	// The mic button's light: lit while the microphone is live (default), or dark while live and lit while muted or off
	// (MicSettings.LedWhenLive; global, saved).
	[ObservableProperty]
	private bool _micLedWhenLive = true;

	// The mic button's light kept off (MicSettings.LedOff; global, saved).
	[ObservableProperty]
	private bool _micLedOff;

	private AudioDeviceSnapshot _audio = AudioDeviceSnapshot.Empty;
	private bool? _pcMicMuted;

	// The device pickers (Quick Settings and Settings share them).
	public AudioDevicesViewModel Audio { get; private set; } = null!;

	// The default recording device is the controller's microphone (or there is none).
	public bool ControllerMicSelected => _audio.ControllerMicSelected;

	// The selected PC microphone's mute switch as last read (or just set); null: unknown.
	public bool? PcMicMuted => _pcMicMuted;

	public MicState MicState => MicButtonRules.State(ControllerMicSelected, MicEnabled, MicMuted, PcMicMuted, LowPowerOn);

	public bool MicLive => MicState == MicState.On;

	public string MicStateText => MicState switch
	{
		MicState.On => Text.QuickStateOn(),
		MicState.Muted => Text.MicStateMuted(),
		_ => Text.QuickStateOff()
	};

	// Low Power holds the controller microphone off; a PC microphone can still be muted.
	public bool CanPressMic => !(LowPowerOn && ControllerMicSelected);

	// The names of the values above (not settings: no save, no push of their own).
	private static readonly HashSet<string> MicStateNames =
		[nameof(MicState), nameof(MicLive), nameof(MicStateText), nameof(CanPressMic), nameof(ControllerMicSelected), nameof(PcMicMuted)];

	partial void OnMicButtonModeChanged(MicButtonMode value) =>
		Kopru.Core.Diagnostics.AppLog.Write($"settings: mic button mode {(value == MicButtonMode.Mute ? "mute" : "turn off")} ({ChangeSource})");

	partial void OnMicMutedChanged(bool value) => NotifyMicState();

	// Controllers with their own mic button state (by id; see above).
	private readonly Dictionary<string, ControllerMic> _controllerMics = new(StringComparer.OrdinalIgnoreCase);

	// A controller's own mic button state, or null (it follows the global microphone).
	public ControllerMic? ControllerMicOf(string controllerId) =>
		_controllerMics.TryGetValue(controllerId, out ControllerMic mic) ? mic : null;

	// The controller's mic button (fromButton: a toast says what happened; slot: the controller that pressed it) or the
	// Quick Settings tile.
	public void PressMicButton(bool fromButton = true, int slot = 1)
	{
		if (fromButton && PressOwnMic(slot))
		{
			return;
		}
		bool controller = ControllerMicSelected;
		MicPress press = MicButtonRules.Press(controller, MicButtonMode, MicEnabled, MicMuted, PcMicMuted, LowPowerOn);
		Kopru.Core.Diagnostics.AppLog.Write($"mic button: {press} ({(fromButton ? "button" : "tile")}, {(MicButtonMode == MicButtonMode.Mute ? "mute" : "turn off")} mode, {(controller ? "controller" : "PC")} microphone selected{(LowPowerOn ? ", Low Power" : string.Empty)})");
		_micFromButton = fromButton;
		try
		{
			switch (press)
			{
				case MicPress.Ignored:
					// Low Power holds the controller microphone off: nothing changes (the toast says why).
					break;
				case MicPress.ControllerOn:
					MicMuted = false;
					MicEnabled = true;
					break;
				case MicPress.ControllerOff:
					MicEnabled = false;
					break;
				case MicPress.ControllerMuted:
				case MicPress.ControllerUnmuted:
					MicMuted = press == MicPress.ControllerMuted;
					break;
				default:
					bool mute = press == MicPress.PcMuted;
					_pcMicMuted = mute;
					Audio.SetMicMute(mute);
					NotifyMicState();
					Push();
					break;
			}
		}
		finally
		{
			_micFromButton = false;
		}
		if (fromButton)
		{
			ShortcutFeedback?.Invoke(Text.MicToastTitle(press, MicButtonMode), Text.MicToastBody(press));
		}
	}

	// A press handled for that controller alone (several controllers, the controller microphone on), or a controller's own
	// state from when there were several cleared. False: the global rules apply.
	private bool PressOwnMic(int slot)
	{
		if (!ControllerMicSelected || ControllerIdAt(slot) is not { } id)
		{
			return false;
		}
		ControllerMic? own = ControllerMicOf(id);
		bool several = _service.Controllers.Count > 1;
		if (!MicEnabled || LowPowerOn || !several)
		{
			if (own == null)
			{
				return false;
			}
			SetOwnMic(id, null);
			if (!MicEnabled || LowPowerOn)
			{
				return false;
			}
			// Alone again: the press gives it the global microphone back.
			MicPress back = MicMuted ? MicPress.ControllerMuted : MicPress.ControllerOn;
			Kopru.Core.Diagnostics.AppLog.Write($"mic button: slot {slot} back to the global microphone ({back})");
			ShortcutFeedback?.Invoke(Text.MicToastTitle(back, MicButtonMode), Text.MicToastBody(back));
			return true;
		}
		if (MicMuted)
		{
			// Muted for every controller: its own state alone cannot turn it on, so the press unmutes the global microphone.
			SetOwnMic(id, null);
			return false;
		}
		MicPress press = MicButtonRules.Press(true, MicButtonMode, own != ControllerMic.Off, own == ControllerMic.Muted, null, false);
		Kopru.Core.Diagnostics.AppLog.Write($"mic button: {press} (slot {slot} only, {(MicButtonMode == MicButtonMode.Mute ? "mute" : "turn off")} mode)");
		SetOwnMic(id, press switch
		{
			MicPress.ControllerOff => ControllerMic.Off,
			MicPress.ControllerMuted => ControllerMic.Muted,
			_ => null
		});
		ShortcutFeedback?.Invoke(Text.MicToastTitle(press, MicButtonMode), Text.MicToastBody(press));
		return true;
	}

	private void SetOwnMic(string id, ControllerMic? mic)
	{
		if (mic is { } m)
		{
			_controllerMics[id] = m;
		}
		else if (!_controllerMics.Remove(id))
		{
			return;
		}
		_service.SetControllerMic(id, mic);
	}

	// The global switch turned off: every controller follows it again.
	private void ClearOwnMics()
	{
		foreach (string id in _controllerMics.Keys.ToList())
		{
			SetOwnMic(id, null);
		}
	}

	// Constructor: the pickers, and the selected microphone's state from them.
	private void InitAudioDevices()
	{
		Audio = new AudioDevicesViewModel(_service);
		Audio.SnapshotChanged += OnAudioSnapshot;
		OnAudioSnapshot(Audio.Snapshot);
	}

	private void OnAudioSnapshot(AudioDeviceSnapshot snapshot)
	{
		_audio = snapshot;
		_pcMicMuted = snapshot.CaptureMuted;
		NotifyMicState();
		// The mute LED follows a selected PC microphone (MicSettings.Live).
		Push();
	}

	private void NotifyMicState()
	{
		foreach (string name in MicStateNames)
		{
			OnPropertyChanged(name);
		}
	}
}
