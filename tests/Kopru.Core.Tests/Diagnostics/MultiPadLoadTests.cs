// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Audio;
using Kopru.Core.Diagnostics;
using Kopru.Core.Localization;

namespace Kopru.Core.Tests;

// Several controllers on one adapter: the adapter test over all of them (MultiAdapterCheck), the overload watch
// (AdapterLoadMonitor) and one sound capture feeding several controllers (AudioHapticsFanOut).
public class MultiPadLoadTests
{
	private static LinkResult Link(double rate, double p99 = 4.8, int lost = 0, int reports = 3200, double seconds = 5) =>
		new(reports, seconds, rate, new Spread(1.3, 2.5, 4.4, 20), new Spread(1, 2, p99, p99 + 10), lost);

	private static AdapterReport Good(double rate = 400, double haptics = 93.9) => AdapterCheck.Grade(Link(rate + 20), Link(rate), haptics, Language.English);

	private static AdapterReport Borderline(double p99 = 19) => AdapterCheck.Grade(Link(300, p99), Link(280, p99 + 2), 94, Language.English);

	[Fact]
	public void TwoPads_TotalsAndOneLineEach_VerdictIsTheWorst()
	{
		MultiAdapterReport all = new([new AdapterPadReport(1, Good(400, 93)), new AdapterPadReport(2, Borderline())]);

		Assert.Equal(680, all.TotalInputHz, 3);
		Assert.Equal(187, all.TotalHapticsHz, 3);
		Assert.Equal(21, all.WorstDelayMs, 3);
		Assert.Equal(AdapterVerdict.Borderline, all.Verdict);
		Assert.Same(all.Pads[1].Report, all.Deciding);

		AdapterExplanation e = MultiAdapterCheck.Explain(all, Language.English);
		Assert.Equal(AdapterVerdict.Borderline, e.Verdict);
		Assert.StartsWith("2 controllers measured together.", e.Headline, StringComparison.Ordinal);
		Assert.Equal(3, e.Lines.Count);
		Assert.Equal("Controller 1: 400 reports a second, vibration 93 a second", e.Lines[0].Measured);
		Assert.Equal(LinkQuality.Good, e.Lines[0].Level);
		Assert.Equal(LinkQuality.Borderline, e.Lines[1].Level);
		Assert.Equal("Together: 680 reports a second, vibration 187 a second", e.Lines[2].Measured);
		Assert.Contains(e.Advice, a => a.Contains("one controller fewer", StringComparison.Ordinal));
	}

	[Fact]
	public void ThreePads_OneWithoutData_IsNamed_AndLeftOutOfTheTotals()
	{
		MultiAdapterReport all = new([new AdapterPadReport(1, Good(300)), new AdapterPadReport(2, Good(290)), new AdapterPadReport(3, null)]);

		Assert.Equal(590, all.TotalInputHz, 3);
		Assert.Equal(AdapterVerdict.Suitable, all.Verdict);
		AdapterExplanation e = MultiAdapterCheck.Explain(all, Language.Turkish);
		Assert.Equal(4, e.Lines.Count);
		Assert.Equal("Kumanda 3: veri yok", e.Lines[2].Measured);
		Assert.Equal(LinkQuality.Poor, e.Lines[2].Level);
		Assert.Single(e.Advice);
	}

	[Fact]
	public void OnePad_ExplainsLikeTheSingleTest()
	{
		AdapterReport one = Good();
		AdapterExplanation multi = MultiAdapterCheck.Explain(new MultiAdapterReport([new AdapterPadReport(1, one)]), Language.English);
		AdapterExplanation single = AdapterCheck.Explain(one, Language.English);
		Assert.Equal(single.Headline, multi.Headline);
		Assert.Equal(single.Lines, multi.Lines);
	}

	// --- AdapterLoadMonitor ---

	private const long Second = 1000;

	// Feeds `seconds` samples, one a second from `start`; returns how many times the notice came due.
	private static int Feed(AdapterLoadMonitor monitor, ref long now, int seconds, Func<long, IReadOnlyList<PadLoadSample>> pads)
	{
		int due = 0;
		for (int i = 0; i < seconds; i++)
		{
			now += Second;
			if (monitor.Add(pads(now), now))
			{
				due++;
			}
		}
		return due;
	}

	[Fact]
	public void TwoWeakLinksAtOnce_Sustained_RaiseOneNotice()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		PadLoadSample[] weak = [new(1, LinkQuality.Borderline), new(2, LinkQuality.Poor)];
		Assert.Equal(1, Feed(monitor, ref now, 120, _ => weak));
		Assert.True(monitor.IsStrained);
		Assert.Equal(2, monitor.WeakPads);
	}

	[Fact]
	public void OneWeakLink_OrASinglePad_IsNotOverload()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		Assert.Equal(0, Feed(monitor, ref now, 120, _ => [new(1, LinkQuality.Poor), new(2, LinkQuality.Good), new(3, LinkQuality.Good)]));
		Assert.Equal(0, Feed(monitor, ref now, 120, _ => [new(1, LinkQuality.Poor, 1000, 100)]));
	}

	[Fact]
	public void ShortStrain_OrWithinGraceOfAJoin_RaisesNothing()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		Assert.Equal(0, Feed(monitor, ref now, 60, _ => [new(1, LinkQuality.Good), new(2, LinkQuality.Good)]));
		// Ten seconds weak, then good again: shorter than SustainTime.
		Assert.Equal(0, Feed(monitor, ref now, 10, _ => [new(1, LinkQuality.Borderline), new(2, LinkQuality.Borderline)]));
		Assert.Equal(0, Feed(monitor, ref now, 5, _ => [new(1, LinkQuality.Good), new(2, LinkQuality.Good)]));
		// A third controller joins and every link turns weak at once: nothing during the grace after the join.
		int due = Feed(monitor, ref now, 19, _ => [new(1, LinkQuality.Borderline), new(2, LinkQuality.Borderline), new(3, LinkQuality.Borderline)]);
		Assert.Equal(0, due);
		Assert.Equal(1, Feed(monitor, ref now, 5, _ => [new(1, LinkQuality.Borderline), new(2, LinkQuality.Borderline), new(3, LinkQuality.Borderline)]));
	}

	// Three controllers with good-looking links whose haptics resyncs and late reports climb together: the haptics
	// side of the overload counts too.
	[Fact]
	public void ThreePads_HapticsTroubleClimbingAcrossPads_RaisesTheNotice()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		int due = Feed(monitor, ref now, 60, t =>
		[
			new(1, LinkQuality.Good, t / Second * 5, t / Second / 4),
			new(2, LinkQuality.Good, t / Second * 5, t / Second / 4),
			new(3, LinkQuality.Good, 0, 0)
		]);
		Assert.Equal(1, due);
		Assert.Equal(2, monitor.TroubledPads);
	}

	[Fact]
	public void OneNoticePerEpisode_AndACooldownBetweenEpisodes()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		PadLoadSample[] weak = [new(1, LinkQuality.Poor), new(2, LinkQuality.Poor)];
		PadLoadSample[] good = [new(1, LinkQuality.Good), new(2, LinkQuality.Good)];
		Assert.Equal(1, Feed(monitor, ref now, 60, _ => weak));
		// A short good spell does not end the episode.
		Assert.Equal(0, Feed(monitor, ref now, 5, _ => good));
		Assert.Equal(0, Feed(monitor, ref now, 60, _ => weak));
		// A long good spell ends it, but the next one still waits for the cooldown.
		Assert.Equal(0, Feed(monitor, ref now, 60, _ => good));
		Assert.Equal(0, Feed(monitor, ref now, 60, _ => weak));
		Assert.Equal(0, Feed(monitor, ref now, 60, _ => good));
		Assert.Equal(1, Feed(monitor, ref now, 600, _ => weak));
	}

	// A counter that went down (a reconnect) starts that controller's history over instead of looking like trouble.
	[Fact]
	public void ACounterReset_IsNotTrouble()
	{
		AdapterLoadMonitor monitor = new();
		long now = 0;
		Assert.Equal(0, Feed(monitor, ref now, 60, t => t < 30 * Second
			? [new(1, LinkQuality.Good, 500, 40), new(2, LinkQuality.Good, 500, 40)]
			: [new(1, LinkQuality.Good, 0, 0), new(2, LinkQuality.Good, 0, 0)]));
		Assert.Equal(0, monitor.TroubledPads);
	}

	// --- AudioHapticsFanOut ---

	private sealed class Pad(AudioHapticsPush answer = AudioHapticsPush.Played) : IAudioHapticsOutput
	{
		public AudioHapticsPush Answer = answer;
		public readonly List<sbyte> Left = [];
		public int Stops;

		public AudioHapticsPush PushAudioHaptics(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right)
		{
			Left.AddRange(left.ToArray());
			return Answer;
		}

		public void StopAudioHaptics() => Stops++;
	}

	[Fact]
	public void FanOut_TwoPads_GetTheSameFrames_ScaledToTheirOwnStrength()
	{
		Pad lead = new(), other = new();
		AudioHapticsFanOut fan = new();
		Assert.True(fan.SetTargets([new(lead), new(other, AudioHapticsFanOut.GainFor(0.5, 1))]));
		Assert.False(fan.SetTargets([new(lead), new(other, 0.5)]));

		Assert.Equal(AudioHapticsPush.Played, fan.PushAudioHaptics([10, -20, 127], [0, 0, 0]));
		Assert.Equal(new sbyte[] { 10, -20, 127 }, lead.Left);
		Assert.Equal(new sbyte[] { 5, -10, 64 }, other.Left);
	}

	[Fact]
	public void FanOut_ThreePads_ResultAndStops()
	{
		Pad a = new(AudioHapticsPush.NoController), b = new(AudioHapticsPush.NativeHaptics), c = new(AudioHapticsPush.NativeHaptics);
		AudioHapticsFanOut fan = new();
		fan.SetTargets([new(a), new(b), new(c)]);
		// Nobody played it and the connected ones have the game's own haptics: paused.
		Assert.Equal(AudioHapticsPush.NativeHaptics, fan.PushAudioHaptics([1], [1]));
		c.Answer = AudioHapticsPush.Played;
		Assert.Equal(AudioHapticsPush.Played, fan.PushAudioHaptics([1], [1]));

		// One leaves: it alone is stopped (nothing queued is felt after it), the others keep going.
		fan.SetTargets([new(a), new(c)]);
		Assert.Equal(1, b.Stops);
		Assert.Equal(0, a.Stops + c.Stops);
		fan.StopAudioHaptics();
		Assert.Equal((1, 1, 1), (a.Stops, b.Stops, c.Stops));
		fan.SetTargets([]);
		Assert.Equal(AudioHapticsPush.NoController, fan.PushAudioHaptics([1], [1]));
	}

	[Fact]
	public void FanOut_Gain_SaturatesAndHandlesAZeroLead()
	{
		Assert.Equal(2, AudioHapticsFanOut.GainFor(1.6, 0.8), 6);
		Assert.Equal(AudioHapticsFanOut.MaxGain, AudioHapticsFanOut.GainFor(2, 0.01));
		Assert.Equal(1, AudioHapticsFanOut.GainFor(1, 0));
		Pad loud = new();
		AudioHapticsFanOut fan = new();
		fan.SetTargets([new(loud, 4)]);
		fan.PushAudioHaptics([100, -100], [0, 0]);
		Assert.Equal(new sbyte[] { 127, -127 }, loud.Left);
	}
}
