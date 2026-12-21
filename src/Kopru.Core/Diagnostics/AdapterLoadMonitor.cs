// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Diagnostics;

// One connected controller at one moment: its link state (LinkQualityMonitor, null while it does not run over Bluetooth)
// and its haptics trouble counters since its connection started (BluetoothSession.HapticsLateReports / HapticsResyncs).
public readonly record struct PadLoadSample(int Slot, LinkQuality? Link, long LateReports = 0, long Resyncs = 0);

// Whether the one Bluetooth adapter carries more controllers than it can (docs/research/coklu-kumanda.md §2.2: two pads
// with haptics are fine, three borderline, four unlikely). Fed once a second with every running controller; with two or
// more it counts the adapter as strained while at least StrainedPads of them at once
// - show a Borderline or Poor link (each already smoothed by its own LinkQualityMonitor), or
// - had haptics trouble in the last TroubleWindow: LateReportsPerWindow late reports or ResyncsPerWindow resyncs.
// A strain that lasts SustainTime makes the one notice of this episode due (never within Grace of a change in the set of
// controllers, at most one per Cooldown); the episode ends after ClearAfter without strain. It only advises (fewer
// controllers, the speaker off on the extra ones): nothing is turned down by itself. Not thread-safe (one timer feeds it).
public sealed class AdapterLoadMonitor
{
	public const int StrainedPads = 2;
	public const int LateReportsPerWindow = 30;
	public const int ResyncsPerWindow = 2;
	public static readonly TimeSpan TroubleWindow = TimeSpan.FromSeconds(10);
	public static readonly TimeSpan SustainTime = TimeSpan.FromSeconds(15);
	public static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);
	public static readonly TimeSpan ClearAfter = TimeSpan.FromSeconds(30);
	public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);

	private readonly Action<string>? log;
	private readonly Dictionary<int, Queue<(long At, long Late, long Resyncs)>> history = [];
	private string padSet = string.Empty;
	private long setSince;
	private long? strainedSince;
	private long lastStrained = long.MinValue;
	private bool warnedThisEpisode;
	private long? lastWarned;

	public AdapterLoadMonitor(Action<string>? log = null) => this.log = log;

	// The controllers counted as weak or troubled at the last sample.
	public int WeakPads { get; private set; }
	public int TroubledPads { get; private set; }

	public bool IsStrained => strainedSince != null;

	// One sample of every running controller at nowMs (a monotonic clock in ms). True when the notice is due now.
	public bool Add(IReadOnlyList<PadLoadSample> pads, long nowMs)
	{
		string set = string.Join(",", pads.Select(p => p.Slot).Order());
		if (set != padSet)
		{
			padSet = set;
			setSince = nowMs;
			foreach (int slot in history.Keys.Where(s => !pads.Any(p => p.Slot == s)).ToList())
			{
				history.Remove(slot);
			}
		}
		int weak = 0, troubled = 0;
		foreach (PadLoadSample pad in pads)
		{
			if (pad.Link is LinkQuality.Borderline or LinkQuality.Poor)
			{
				weak++;
			}
			if (Troubled(pad, nowMs))
			{
				troubled++;
			}
		}
		WeakPads = weak;
		TroubledPads = troubled;
		bool strained = pads.Count >= StrainedPads && (weak >= StrainedPads || troubled >= StrainedPads);
		if (!strained)
		{
			if (strainedSince != null)
			{
				log?.Invoke($"adapter load: strain over ({pads.Count} controllers)");
			}
			strainedSince = null;
			if (warnedThisEpisode && nowMs - lastStrained >= ClearAfter.TotalMilliseconds)
			{
				warnedThisEpisode = false;
			}
			return false;
		}
		lastStrained = nowMs;
		if (strainedSince == null)
		{
			strainedSince = nowMs;
			log?.Invoke($"adapter load: strained ({pads.Count} controllers, {weak} weak links, {troubled} with haptics trouble)");
		}
		bool due = nowMs - strainedSince.Value >= SustainTime.TotalMilliseconds
			&& nowMs - setSince >= Grace.TotalMilliseconds
			&& !warnedThisEpisode
			&& (lastWarned is not { } last || nowMs - last >= Cooldown.TotalMilliseconds);
		if (due)
		{
			warnedThisEpisode = true;
			lastWarned = nowMs;
			log?.Invoke($"adapter load: notice shown ({pads.Count} controllers, {weak} weak links, {troubled} with haptics trouble)");
		}
		return due;
	}

	// Whether the controller's late reports or resyncs over the last TroubleWindow reached their limit. A counter that went
	// down (a new connection) starts its history over.
	private bool Troubled(PadLoadSample pad, long nowMs)
	{
		if (!history.TryGetValue(pad.Slot, out Queue<(long At, long Late, long Resyncs)>? q))
		{
			q = new Queue<(long, long, long)>();
			history[pad.Slot] = q;
		}
		if (q.Count > 0 && (pad.LateReports < q.Last().Late || pad.Resyncs < q.Last().Resyncs))
		{
			q.Clear();
		}
		q.Enqueue((nowMs, pad.LateReports, pad.Resyncs));
		while (q.Count > 1 && nowMs - q.Peek().At > TroubleWindow.TotalMilliseconds)
		{
			q.Dequeue();
		}
		(long _, long late0, long resyncs0) = q.Peek();
		return pad.LateReports - late0 >= LateReportsPerWindow || pad.Resyncs - resyncs0 >= ResyncsPerWindow;
	}
}
