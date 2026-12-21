// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Localization;

namespace Kopru.Core.Diagnostics;

// One controller's part of an adapter test that measured every connected controller at once (null: nothing measured).
public sealed record AdapterPadReport(int Slot, AdapterReport? Report)
{
	public bool IsComplete => Report is { IsComplete: true };
}

// Every controller measured together on the one adapter: the load of all of them at once is exactly the question "how
// many controllers can this adapter carry" (docs/research/coklu-kumanda.md §2.2-2.3). Totals are over the controllers
// that measured properly: input reports a second with haptics playing, haptics reports a second, and the worst delay.
// Verdict: the worst controller's (null when none measured properly).
public sealed record MultiAdapterReport(IReadOnlyList<AdapterPadReport> Pads)
{
	private IEnumerable<AdapterReport> Complete => Pads.Where(p => p.IsComplete).Select(p => p.Report!);

	public double TotalInputHz => Complete.Sum(r => r.Load.RateHz);

	public double TotalHapticsHz => Complete.Sum(r => r.HapticsRateHz);

	public double WorstDelayMs => Complete.Select(r => Math.Max(r.Idle.ExtraDelayMs.P99, r.Load.ExtraDelayMs.P99)).DefaultIfEmpty(0).Max();

	public AdapterVerdict? Verdict => Complete.Any() ? Complete.Max(r => r.Verdict) : null;

	// The controller whose report decides (the worst complete one, else the first): what a single result shows.
	public AdapterReport? Deciding => Complete.OrderByDescending(r => r.Verdict).FirstOrDefault() ?? Pads.FirstOrDefault()?.Report;
}

public static class MultiAdapterCheck
{
	// One controller: the single-controller explanation. Several: a headline with the count and the worst verdict, one
	// line per controller (its reports a second and vibration stream with haptics playing, its worst delay), one total
	// line, and the advice (fewer controllers or the speaker off on the extra ones when not suitable).
	public static AdapterExplanation Explain(MultiAdapterReport report, Language? language = null)
	{
		Language l = language ?? Localizer.Current;
		if (report.Pads.Count <= 1)
		{
			return AdapterCheck.Explain(report.Pads.FirstOrDefault()?.Report, l);
		}
		AdapterVerdict? verdict = report.Verdict;
		string headline = verdict switch
		{
			AdapterVerdict.Suitable => Text.AdapterHeadlineSuitable(l),
			AdapterVerdict.Borderline => Text.AdapterHeadlineBorderline(l),
			AdapterVerdict.Unsuitable => Text.AdapterHeadlineUnsuitable(l),
			_ => Text.AdapterHeadlineNoData(l)
		};
		List<AdapterLine> lines = [];
		foreach (AdapterPadReport pad in report.Pads.OrderBy(p => p.Slot))
		{
			if (pad.Report is not { IsComplete: true } r)
			{
				lines.Add(new AdapterLine(Text.AdapterPadNoData(pad.Slot, l), Text.AdapterNeedPadData(l), LinkQuality.Poor, AdapterCheck.Status(LinkQuality.Poor, l)));
				continue;
			}
			LinkQuality level = Level(r.Verdict);
			double delay = Math.Max(r.Idle.ExtraDelayMs.P99, r.Load.ExtraDelayMs.P99);
			lines.Add(new AdapterLine(Text.AdapterPadMeasured(pad.Slot, r.Load.RateHz, r.HapticsRateHz, l), Text.AdapterMeasuredDelay(delay, l),
				level, AdapterCheck.Status(level, l)));
		}
		LinkQuality total = verdict is { } v ? Level(v) : LinkQuality.Poor;
		lines.Add(new AdapterLine(Text.AdapterTotalMeasured(report.TotalInputHz, report.TotalHapticsHz, l), Text.AdapterMeasuredDelay(report.WorstDelayMs, l),
			total, AdapterCheck.Status(total, l)));
		List<string> advice = [];
		if (report.Pads.Any(p => !p.IsComplete))
		{
			advice.Add(Text.AdapterAdviceRetry(l));
		}
		if (verdict is AdapterVerdict.Borderline or AdapterVerdict.Unsuitable)
		{
			advice.Add(Text.AdapterAdviceFewerPads(l));
			advice.Add(Text.AdapterAdvicePlacement(l));
		}
		return new AdapterExplanation(verdict, Text.AdapterMultiHeadline(report.Pads.Count, headline, l), lines, advice);
	}

	public static LinkQuality Level(AdapterVerdict verdict) => verdict switch
	{
		AdapterVerdict.Suitable => LinkQuality.Good,
		AdapterVerdict.Borderline => LinkQuality.Borderline,
		_ => LinkQuality.Poor
	};
}
