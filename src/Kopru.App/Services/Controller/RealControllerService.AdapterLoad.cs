// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;

namespace Kopru.App.Services;

// Several controllers on the one Bluetooth adapter: the adapter test measures all of them at once, and while they run the
// game tick watches their links together (AdapterLoadMonitor) for the one "too many controllers" notice. Nothing is
// turned down by itself.
public sealed partial class RealControllerService
{
	private readonly AdapterLoadMonitor adapterLoad = new(AppLog.Write);

	// Each phase of the adapter test (tests shorten it).
	internal TimeSpan AdapterTestPhase { get; set; } = AdapterPhase;

	// The slot hosts with a controller to measure: every connected one (slot 1 alone without the manager).
	private IReadOnlyList<int> AdapterTestSlots() =>
		multi?.Controllers.Select(c => c.Slot).Order().ToList() is { Count: > 0 } slots ? slots : [1];

	private BridgeHost? HostAt(int slot) => slot == 1 ? host : multi is { } m && slot <= BridgeManager.MaxControllers ? m.Host(slot) : null;

	// Every slot's test at the same time, each on its own controller; a slot that cannot measure reports nothing.
	private async Task<MultiAdapterReport> RunAdapterChecksAsync(IReadOnlyList<int> slots, CancellationToken cancel)
	{
		Task<AdapterPadReport>[] runs = slots.Select(async s =>
		{
			BridgeHost? target = HostAt(s);
			AdapterReport? r = target == null ? null : await target.RunAdapterCheckAsync(AdapterTestPhase, AdapterTestPhase, cancel).ConfigureAwait(false);
			return new AdapterPadReport(s, r);
		}).ToArray();
		return new MultiAdapterReport(await Task.WhenAll(runs).ConfigureAwait(false));
	}

	private static void LogAdapterResult(MultiAdapterReport? all, AdapterReport? report)
	{
		static string One(AdapterReport? r) => r == null ? "nothing measured"
			: string.Create(System.Globalization.CultureInfo.InvariantCulture,
				$"{(r.IsComplete ? r.Verdict.ToString() : "incomplete")} ({string.Join(", ", r.Findings.Select(f => $"{f.Kind} {f.Value:F1} {f.Level}"))}, coverage {r.Coverage:F2})");
		if (all == null)
		{
			AppLog.Write("adapter test: " + One(report));
			return;
		}
		foreach (AdapterPadReport pad in all.Pads)
		{
			AppLog.Write($"adapter test (slot {pad.Slot}): " + One(pad.Report));
		}
		AppLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
			$"adapter test: {all.Pads.Count} controllers together: {all.Verdict?.ToString() ?? "no verdict"}, input {all.TotalInputHz:F0}/s, haptics {all.TotalHapticsHz:F0}/s, worst delay {all.WorstDelayMs:F1} ms"));
	}

	// At the game tick: every running controller's link and haptics trouble into the monitor; its notice once an episode.
	private void CheckAdapterLoad()
	{
		if (!started)
		{
			adapterLoad.Add([], Environment.TickCount64);
			return;
		}
		if (adapterLoad.Add(AdapterLoadSamples(), Environment.TickCount64))
		{
			RaiseNotice(new ServiceNotice(ServiceNoticeKind.AdapterOverloaded,
				AdapterLoadSamples().Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
		}
	}

	// The controllers running over Bluetooth now (a wired one does not use the adapter).
	internal IReadOnlyList<PadLoadSample> AdapterLoadSamples()
	{
		List<PadLoadSample> pads = [];
		for (int s = 1; s <= BridgeManager.MaxControllers; s++)
		{
			if (HostAt(s) is not { } h || h.State != BridgeState.Running || h.Status.Link is not { } link)
			{
				continue;
			}
			(long late, long resyncs) = h.HapticsTrouble;
			pads.Add(new PadLoadSample(s, link.State, late, resyncs));
		}
		return pads;
	}
}
