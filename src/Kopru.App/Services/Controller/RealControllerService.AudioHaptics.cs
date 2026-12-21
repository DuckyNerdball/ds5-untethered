// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Audio;
using Kopru.Core.Bridge;

namespace Kopru.App.Services;

// "Turn sound into haptics": the runner follows the active game (each game tick) and its profile (each settings change).
// One capture and one DSP for every controller (AudioHapticsFanOut): its frames go to each connected controller whose
// settings (its own profile, else the global one) have the option on. The lead (the lowest such slot) sets the band,
// sensitivity and strength the DSP runs with; the others get the same frames scaled to their own strength.
public sealed partial class RealControllerService
{
	private readonly object audioHapticsGate = new();
	// Serialises the updates (a settings change on a pool thread and the game tick): each one reads the wanted settings
	// inside it, so an older reading never lands after a newer one (a switch turned off is never turned back on).
	private readonly object audioHapticsUpdateGate = new();
	private AudioHapticsRunner? audioHaptics;
	private readonly AudioHapticsFanOut audioHapticsOut = new();

	// The controllers "turn sound into haptics" feeds now (tests).
	internal IReadOnlyList<AudioHapticsFanOut.Target> AudioHapticsTargets => audioHapticsOut.Targets;

	// What captures the game's sound: given to the constructor, else WASAPI on Windows (every way the app makes the
	// service gets the real capture; tests pass a fake). Fixed at construction, before the runner can be made.
	public IAudioCaptureFactory AudioCapture { get; }

	public AudioHapticsStatus AudioHapticsStatus => audioHaptics?.Status ?? AudioHapticsStatus.Off;

	public event Action? AudioHapticsStatusChanged;

	private static IAudioCaptureFactory DefaultAudioCapture() =>
		OperatingSystem.IsWindows() ? new WasapiCaptureFactory() : NoAudioCapture.Instance;

	private AudioHapticsRunner AudioHaptics
	{
		get
		{
			lock (audioHapticsGate)
			{
				if (audioHaptics == null)
				{
					audioHaptics = new AudioHapticsRunner(AudioCapture, audioHapticsOut);
					audioHaptics.StatusChanged += _ => AudioHapticsStatusChanged?.Invoke();
				}
				return audioHaptics;
			}
		}
	}

	// Starts or stops the capture for the active game and its profile, and hands a changed strength or band to the running
	// one. Never on the UI thread (the capture is set up on a pool thread; a settings change posts it there).
	private void UpdateAudioHaptics()
	{
		if (Volatile.Read(ref disposed) != 0)
		{
			return;
		}
		lock (audioHapticsUpdateGate)
		{
			try
			{
				(AudioHapticsSettings wanted, IReadOnlyList<AudioHapticsFanOut.Target> targets) = WantedAudioHaptics();
				if (!wanted.On && audioHaptics == null)
				{
					return;
				}
				// The targets first: a capture that starts now feeds the right controllers from its first block.
				audioHapticsOut.SetTargets(targets);
				AudioHaptics.Update(Games.ActiveGame, wanted);
			}
			catch (Exception e)
			{
				Kopru.Core.Diagnostics.AppLog.Write($"audio haptics: update failed ({e.GetType().Name})");
			}
		}
	}

	// The settings the shared capture runs with (the lead controller's; the global ones, off, when no controller wants it)
	// and every controller it feeds. Slot 1 always counts (its host waits for a controller); slots 2-4 while connected.
	private (AudioHapticsSettings Wanted, IReadOnlyList<AudioHapticsFanOut.Target> Targets) WantedAudioHaptics()
	{
		AudioHapticsSettings global = Games.Profile.AudioHaptics;
		List<(BridgeHost Host, AudioHapticsSettings Settings)> on = [];
		BridgeManager? m = multi;
		IReadOnlyList<ControllerSlot> present = m?.Controllers ?? [];
		for (int s = 1; s <= (m == null ? 1 : BridgeManager.MaxControllers); s++)
		{
			if (s > 1 && !present.Any(c => c.Slot == s))
			{
				continue;
			}
			AudioHapticsSettings mine = OwnSettings(s)?.Game.AudioHaptics ?? global;
			if (mine.On)
			{
				on.Add((s == 1 ? host : m!.Host(s), mine));
			}
		}
		if (on.Count == 0)
		{
			return (global with { On = false }, []);
		}
		AudioHapticsSettings lead = on[0].Settings;
		return (lead, on.Select(p => new AudioHapticsFanOut.Target(p.Host, AudioHapticsFanOut.GainFor(p.Settings.Strength, lead.Strength))).ToList());
	}

	private void QueueAudioHapticsUpdate() => ThreadPool.QueueUserWorkItem(_ => UpdateAudioHaptics());

	private void DisposeAudioHaptics()
	{
		lock (audioHapticsGate)
		{
			audioHaptics?.Dispose();
		}
	}

	private sealed class NoAudioCapture : IAudioCaptureFactory
	{
		public static readonly NoAudioCapture Instance = new();

		public IAudioCapture? Start(int processId, IAudioCaptureSink sink, Action<string> log)
		{
			log("audio haptics: no sound capture in this build");
			return null;
		}
	}
}
