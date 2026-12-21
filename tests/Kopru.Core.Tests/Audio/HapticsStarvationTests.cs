// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Haptics;
using Xunit;

namespace Kopru.Core.Tests;

// The haptics mixer fed like the game's audio over USB/IP (30 frames every 10 ms, with bursts held back 20-200 ms and
// some of them lost) and taken like the Bluetooth stream (32 frames every 10.67 ms). Time runs in frames (1/3000 s).
public sealed class HapticsStarvationTests
{
	private const int Take = 32;

	private const int Chunk = 30;

	// A steady 80 Hz sine at 100 moves at most ~17 per frame; a step above this is a click.
	private const int StepLimit = 40;

	private sealed record Run(int Clicks, int SilentFrames, long Holds, int Cushion, int MaxBuffered, string Gaps);

	// lossShare: share of held-back bursts whose audio never arrives (iso packets lost while USB/IP stalled).
	private static Run Simulate(bool hold, int seconds, double burstChance, double lossShare, int seed, HapticsMixer? mixer = null)
	{
		mixer ??= new HapticsMixer();
		Random random = new(seed);
		int end = seconds * HapticsMixer.Rate;
		// Nominal arrival of each chunk, then when it really arrives (or -1: lost).
		List<(int At, bool Lost)> chunks = new();
		int heldUntil = -1;
		bool heldLost = false;
		for (int t = Chunk; t < end; t += Chunk)
		{
			if (t >= heldUntil && random.NextDouble() < burstChance)
			{
				// Lost: 20-200 ms of audio never arrives. Late: 20-50 ms held back, then delivered at once (the user's log
				// shows the ring filled up to ~59 ms, none dropped).
				heldLost = random.NextDouble() < lossShare;
				heldUntil = t + (heldLost ? random.Next(60, 601) : random.Next(60, 151));
			}
			chunks.Add(t < heldUntil ? (heldLost ? (-1, true) : (heldUntil, false)) : (t, false));
		}
		chunks.Sort((a, b) => a.At.CompareTo(b.At));
		int next = 0;
		long phase = 0;
		sbyte[] l = new sbyte[Chunk], r = new sbyte[Chunk];
		sbyte[] outL = new sbyte[Take], outR = new sbyte[Take];
		int clicks = 0, silent = 0, maxBuffered = 0;
		int last = 0;
		for (int t = Take; t < end; t += Take)
		{
			while (next < chunks.Count && chunks[next].At <= t)
			{
				if (!chunks[next].Lost && chunks[next].At >= 0)
				{
					for (int i = 0; i < Chunk; i++)
					{
						l[i] = r[i] = (sbyte)Math.Round(100 * Math.Sin(2 * Math.PI * 80 * phase++ / HapticsMixer.Rate));
					}
					mixer.Push(l, r);
				}
				next++;
			}
			maxBuffered = Math.Max(maxBuffered, mixer.Buffered);
			mixer.Take(outL, outR, hold);
			foreach (sbyte v in outL)
			{
				if (Math.Abs(v - last) > StepLimit)
				{
					clicks++;
				}
				if (v == 0)
				{
					silent++;
				}
				last = v;
			}
		}
		(long holds, int cushion, _) = mixer.HoldState;
		return new Run(clicks, silent, holds, cushion, maxBuffered, mixer.ReadGaps().Gaps);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	public void Bursty_feed_clicks_without_hold_and_not_with_it(int seed)
	{
		Run cut = Simulate(false, 60, 0.03, 0.5, seed);
		Run held = Simulate(true, 60, 0.03, 0.5, seed);

		// The old take cuts to silence wherever a burst is late: a click at nearly every gap edge.
		Assert.True(cut.Clicks > 50, $"expected clicks without hold, got {cut.Clicks}");
		// Hold fades out and in: no step above what the sine itself does.
		Assert.Equal(0, held.Clicks);
		Assert.True(held.Holds > 0);
		Assert.InRange(held.Cushion, HapticsMixer.MinCushionFrames, HapticsMixer.MaxCushionFrames);
		// The cushion stays bounded (latency): at most what was waited for plus a held-back burst.
		// Frames dropped when a burst lands on a held ring are never heard (the ring plays silence then); the trim keeps the
		// latency bounded once it plays again.
		Assert.True(held.MaxBuffered <= HapticsMixer.MaxFrames);
		Assert.NotEqual("0", held.Gaps);
	}

	[Fact]
	public void Lost_bursts_leave_the_old_take_starving_while_hold_rebuilds_a_cushion()
	{
		// Only lost bursts (no late ones): each takes the cushion away for good in the old take, so later small jitter
		// keeps cutting; hold builds it back up and runs dry far less often than the old take cut.
		HapticsMixer oldMixer = new();
		Run cut = Simulate(false, 60, 0.02, 1.0, 7, oldMixer);
		Run held = Simulate(true, 60, 0.02, 1.0, 7);

		Assert.True(oldMixer.Glitches.Missing > 0);
		Assert.Equal(0, held.Clicks);
		Assert.True(cut.Clicks > held.Holds, $"clicks {cut.Clicks}, holds {held.Holds}");
	}

	[Fact]
	public void Steady_feed_with_a_cushion_never_holds_and_plays_unchanged()
	{
		HapticsMixer plain = new(), holding = new();
		sbyte[] cushion = new sbyte[64];
		plain.Push(cushion, cushion);
		holding.Push(cushion, cushion);
		Run a = Simulate(false, 10, 0, 0, 1, plain);
		Run b = Simulate(true, 10, 0, 0, 1, holding);

		Assert.Equal(0, b.Holds);
		Assert.Equal(a.Clicks, b.Clicks);
		Assert.Equal(a.SilentFrames, b.SilentFrames);
	}

	[Fact]
	public void Running_dry_fades_out_then_waits_for_the_cushion_then_fades_in()
	{
		HapticsMixer mixer = new();
		sbyte[] loud = Enumerable.Repeat((sbyte)80, 40).ToArray();
		mixer.Push(loud, loud);
		sbyte[] l = new sbyte[Take], r = new sbyte[Take];

		mixer.Take(l, r, true);
		Assert.All(l, v => Assert.Equal(80, v));

		mixer.Take(l, r, true);
		// 8 real frames, then a ramp down to silence (no step bigger than 80 / FadeFrames).
		Assert.All(l.Take(8), v => Assert.Equal(80, v));
		for (int i = 8; i < 8 + HapticsMixer.FadeFrames; i++)
		{
			Assert.True(l[i - 1] - l[i] <= 80 / HapticsMixer.FadeFrames + 1);
		}
		Assert.All(l.Skip(8 + HapticsMixer.FadeFrames), v => Assert.Equal(0, v));
		Assert.Equal(1, mixer.HoldState.Holds);

		// Less than a take plus the cushion buffered: still silent.
		sbyte[] more = Enumerable.Repeat((sbyte)80, Take + mixer.HoldState.Cushion - 1).ToArray();
		mixer.Push(more, more);
		mixer.Take(l, r, true);
		Assert.All(l, v => Assert.Equal(0, v));

		// One more frame: plays again, fading in.
		mixer.Push([80], [80]);
		mixer.Take(l, r, true);
		Assert.True(l[0] > 0 && l[0] < 80 / 2);
		for (int i = 1; i < HapticsMixer.FadeFrames; i++)
		{
			Assert.True(l[i] >= l[i - 1]);
		}
		Assert.Equal(80, l[Take - 1]);
		Assert.StartsWith("1 (", mixer.ReadGaps().Gaps, StringComparison.Ordinal);
	}

	[Fact]
	public void Leaving_hold_plays_what_is_buffered_at_once()
	{
		// The rumble refill (game audio stopped feeding) must not wait for the game's cushion.
		HapticsMixer mixer = new();
		sbyte[] l = new sbyte[Take], r = new sbyte[Take];
		mixer.Take(l, r, true);
		Assert.Equal(1, mixer.HoldState.Holds);
		sbyte[] rumble = Enumerable.Repeat((sbyte)50, Take).ToArray();
		mixer.Push(rumble, rumble);

		mixer.Take(l, r, false);

		Assert.All(l, v => Assert.Equal(50, v));
	}

	[Fact]
	public void Cushion_grows_per_hold_and_relaxes_after_clean_takes()
	{
		HapticsMixer mixer = new();
		sbyte[] l = new sbyte[Take], r = new sbyte[Take];
		sbyte[] block = Enumerable.Repeat((sbyte)10, 300).ToArray();
		for (int i = 0; i < 10; i++)
		{
			// Run dry, let the fade finish, then refill past the cushion.
			mixer.Take(l, r, true);
			mixer.Take(l, r, true);
			mixer.Push(block.AsSpan(0, Take + HapticsMixer.MaxCushionFrames), block.AsSpan(0, Take + HapticsMixer.MaxCushionFrames));
			mixer.Take(l, r, true);
			while (mixer.Buffered > 0)
			{
				mixer.Take(l, r, true);
			}
		}
		Assert.Equal(HapticsMixer.MaxCushionFrames, mixer.HoldState.Cushion);

		sbyte[] steady = new sbyte[Take];
		mixer.Push(block.AsSpan(0, 2 * Take), block.AsSpan(0, 2 * Take));
		for (int i = 0; i < HapticsMixer.CushionRelaxTakes; i++)
		{
			mixer.Push(steady, steady);
			mixer.Take(l, r, true);
		}
		Assert.Equal(HapticsMixer.MaxCushionFrames - HapticsMixer.CushionStep, mixer.HoldState.Cushion);
	}

	[Fact]
	public void Gap_histogram_buckets_and_text()
	{
		GapHistogram h = new(15, 20, 50, 100, 200);
		h.Add(10);
		h.Add(16);
		h.Add(45);
		h.Add(250);

		Assert.Equal(3, h.Count);
		Assert.Equal("3 (15-20 ms 1, 20-50 1, 50-100 0, 100-200 0, 200+ 1, worst 250 ms)", h.Describe());
		h.Clear();
		Assert.Equal("0", h.Describe());
		GapHistogram g = new(0, 10, 20);
		g.Add(3);
		Assert.Equal("1 (<10 ms 1, 10-20 0, 20+ 0, worst 3 ms)", g.Describe());
	}
}
