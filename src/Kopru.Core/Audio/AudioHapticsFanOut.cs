// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Audio;

// "Turn sound into haptics" for several controllers from one capture: AudioHapticsRunner captures and shapes the sound
// once (one WASAPI capture, one AudioHapticsDsp) and this hands every frame block to each controller that has the
// option on. The runner's DSP runs with the lead controller's strength; a controller with another strength gets the
// same frames scaled by Gain (its strength / the lead's), so the capture's cost never grows with the number of pads.
// SetTargets swaps the list (any thread); PushAudioHaptics runs on the capture thread and allocates nothing.
public sealed class AudioHapticsFanOut : IAudioHapticsOutput
{
	// One controller: where its frames go and their gain (1 = the lead's strength).
	public sealed record Target(IAudioHapticsOutput Output, double Gain = 1);

	private sealed class Slot(Target target)
	{
		public readonly Target Target = target;
		// Scratch for a scaled block (only used on the capture thread).
		public readonly sbyte[] Left = new sbyte[AudioHapticsRunner.BlockFrames];
		public readonly sbyte[] Right = new sbyte[AudioHapticsRunner.BlockFrames];
	}

	private readonly object gate = new();
	private Slot[] slots = [];

	public IReadOnlyList<Target> Targets => Volatile.Read(ref slots).Select(s => s.Target).ToList();

	// Replaces the controllers fed. One that left the list gets StopAudioHaptics (nothing queued is felt after it).
	// Returns false when the list was the same (nothing changed).
	public bool SetTargets(IReadOnlyList<Target> next)
	{
		List<IAudioHapticsOutput> removed = [];
		lock (gate)
		{
			Slot[] before = slots;
			if (before.Length == next.Count && before.Select(s => s.Target).SequenceEqual(next))
			{
				return false;
			}
			Slot[] built = new Slot[next.Count];
			for (int i = 0; i < next.Count; i++)
			{
				// A controller already fed keeps its scratch buffers.
				Slot? kept = Array.Find(before, s => s.Target == next[i]);
				built[i] = kept ?? new Slot(next[i]);
			}
			foreach (Slot s in before)
			{
				if (!next.Any(t => ReferenceEquals(t.Output, s.Target.Output)))
				{
					removed.Add(s.Target.Output);
				}
			}
			Volatile.Write(ref slots, built);
		}
		foreach (IAudioHapticsOutput output in removed)
		{
			Stop(output);
		}
		return true;
	}

	// Played when any controller played the block; NativeHaptics when every one that has a controller dropped it for the
	// game's own haptics (the runner then shows "paused"); NoController when none is connected.
	public AudioHapticsPush PushAudioHaptics(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right)
	{
		Slot[] now = Volatile.Read(ref slots);
		bool played = false, native = false;
		foreach (Slot s in now)
		{
			AudioHapticsPush result;
			try
			{
				result = Push(s, left, right);
			}
			catch (Exception)
			{
				// One controller going away never stops the others.
				result = AudioHapticsPush.NoController;
			}
			played |= result == AudioHapticsPush.Played;
			native |= result == AudioHapticsPush.NativeHaptics;
		}
		return played ? AudioHapticsPush.Played : native ? AudioHapticsPush.NativeHaptics : AudioHapticsPush.NoController;
	}

	public void StopAudioHaptics()
	{
		foreach (Slot s in Volatile.Read(ref slots))
		{
			Stop(s.Target.Output);
		}
	}

	private static AudioHapticsPush Push(Slot s, ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right)
	{
		double gain = s.Target.Gain;
		if (gain == 1 || left.Length > s.Left.Length || right.Length > s.Right.Length)
		{
			return s.Target.Output.PushAudioHaptics(left, right);
		}
		Scale(left, s.Left, gain);
		Scale(right, s.Right, gain);
		return s.Target.Output.PushAudioHaptics(s.Left.AsSpan(0, left.Length), s.Right.AsSpan(0, right.Length));
	}

	private static void Scale(ReadOnlySpan<sbyte> from, Span<sbyte> to, double gain)
	{
		for (int i = 0; i < from.Length; i++)
		{
			to[i] = (sbyte)Math.Clamp(Math.Round(from[i] * gain), sbyte.MinValue + 1, sbyte.MaxValue);
		}
	}

	private static void Stop(IAudioHapticsOutput output)
	{
		try
		{
			output.StopAudioHaptics();
		}
		catch (Exception)
		{
			// Stopping never fails the caller.
		}
	}

	// The gain for a controller whose strength is `strength` while the shared DSP runs at `leadStrength` (0..MaxStrength).
	public static double GainFor(double strength, double leadStrength) =>
		leadStrength <= 0 ? (strength <= 0 ? 0 : 1) : Math.Clamp(strength / leadStrength, 0, MaxGain);

	// A lead turned almost to zero would otherwise ask for an endless gain; the soft limit is the DSP's, not ours.
	public const double MaxGain = 8;
}
