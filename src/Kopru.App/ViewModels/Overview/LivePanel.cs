// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.App.Controls;
using Kopru.App.Services;
using Kopru.Core.Diagnostics;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// The Overview's live card while the bridge runs: the typical delay as the headline beside a small quality gauge, and the
// last 60 seconds as an area chart (the worst delay of each second; the bridge keeps that history whatever page is shown,
// Sample() only reads it once a second while the page is shown), with small ticks under seconds that lost reports or paused,
// and the input rate on the delay's caption line.
// Motion (IsAnimating): only while the page is shown, the window is in front (never while a game is) and Windows'
// animation effects are on, the chart slides between samples and the numbers and gauge move to new values; the sampling
// itself is the same either way.
public sealed partial class LivePanelViewModel : ViewModelBase
{
	public const int HistoryLength = LinkHistory.Seconds;

	private readonly IControllerService _service;
	private bool _shown;
	private bool _inFront;
	private bool _motionAllowed = true;
	private IReadOnlyList<LinkSecondPoint>? _lastSeconds;

	public LivePanelViewModel(IControllerService service)
	{
		_service = service;
	}

	private bool IsLive => _service.IsBridgeRunning && _service.IsConnected;

	// Labels.
	public string RateLabel => Text.StatInputRate();
	// Between the delay's caption and the input rate on its line.
	public string RateSeparator => " · ";
	public string GraphCaption => Text.LiveLast60s();
	public string GraphTip => Text.LinkGraphTip();
	public string DelayCaption => _service.IsWired ? Text.LiveTypicalDelayWired() : Text.LiveTypicalDelayBluetooth();
	public double LimitMs => LinkLimits.PoorDelayMs;
	public string Unit => "ms";

	// The headline: the typical delay ("1,2 ms"); a dash while there is no reading yet.
	public string DelayValue => _service.Latency is { } r ? Text.DelayMs(r.LinkP50Ms) : "—";

	// The same as numbers for the headline and rate that count to a new value (NaN: no reading), and how a number between
	// two readings reads.
	public double DelayNumber => _service.Latency is { } r ? r.LinkP50Ms : double.NaN;
	public Func<double, string> DelayFormat { get; } = v => double.IsFinite(v) ? Text.DelayMs(v) : "—";
	public double RateNumber => _service.InputRateHz;
	public Func<double, string> RateFormat { get; } = v => Text.InputRate(Math.Round(v));

	// Whether the live card moves (see Motion above).
	public bool IsAnimating => _shown && _inFront && _motionAllowed && IsLive;

	// Samples the chart has received since the app started (each new one slides in from the right).
	public long HistoryHead { get; private set; }

	// Input rate now, one muted line under the chart ("718 rapor/sn").
	public string RateValue => Text.InputRate(Math.Round(_service.InputRateHz));
	public bool HasRate => _service.InputRateHz > 0;

	// The last minute, oldest first: the worst and typical delay of each second (NaN: no reading that second) and the
	// seconds that lost reports or paused.
	public IReadOnlyList<double> WorstHistory { get; private set; } = [];
	public IReadOnlyList<double> TypicalHistory { get; private set; } = [];
	public IReadOnlyList<bool> TroubleMarks { get; private set; } = [];

	// The chart's scale: from 0 to a round value over the recent worst (ChartTop); the limit line only when it is inside
	// that range.
	public double ChartTop { get; private set; } = ChartTopFor([]);
	public double ShownLimitMs => LimitMs <= ChartTop ? LimitMs : 0;
	// The scale's top value ("10 ms"), in a band of its own above the plot (never over the data or the limit line).
	public string ChartTopText => ChartTop.ToString("0.#", Localizer.Culture(Localizer.Current)) + " ms";

	// Round ceilings for the chart, so the axis reads well ("10 ms", "20 ms", ...).
	private static readonly double[] NiceTops = [10, 15, 20, 25, 30, 40, 50, 60, 80, 100, 150, 200, 300, 500, 1000];

	// The top of the scale for these samples: about 1.2 times the highest, rounded up to a round value, never under 10 ms.
	public static double ChartTopFor(IReadOnlyList<double> values, bool wired = false)
	{
		double want = Math.Max(wired ? 2 : 10, 1.2 * values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max());
		return (wired ? WiredTops : NiceTops).FirstOrDefault(n => n >= want, Math.Ceiling(want / 500) * 500);
	}

	// The cable's delay is a millisecond or two: its chart starts at 2 ms instead of 10 so the line is not flat.
	private static readonly double[] WiredTops = [2, 3, 4, 5, 6, 8, .. NiceTops];

	// The page was shown or left (set by the Overview).
	public void SetShown(bool shown)
	{
		_shown = shown;
		if (shown)
		{
			Sample();
		}
		OnPropertyChanged(nameof(IsAnimating));
	}

	// The window became the foreground window or left it (set by the main window; false while a game or another app is in
	// front, hidden or minimised). Windows' animation setting is read again here.
	public void SetInFront(bool inFront)
	{
		_inFront = inFront;
		if (inFront)
		{
			_motionAllowed = SystemMotion.Allowed();
		}
		OnPropertyChanged(nameof(IsAnimating));
	}

	// Called on every state change: the headline follows the reading; the history is cleared when the bridge stops.
	public void OnStateChanged()
	{
		if (!IsLive && WorstHistory.Count > 0)
		{
			Publish([]);
		}
		OnPropertyChanged(nameof(DelayNumber));
		OnPropertyChanged(nameof(DelayValue));
		OnPropertyChanged(nameof(RateNumber));
		OnPropertyChanged(nameof(RateValue));
		OnPropertyChanged(nameof(HasRate));
		OnPropertyChanged(nameof(IsAnimating));
	}

	// Once a second while the page is shown: the last minute as the bridge kept it.
	public void Sample() => Publish(IsLive ? _service.LinkSeconds ?? [] : []);

	private void Publish(IReadOnlyList<LinkSecondPoint> seconds)
	{
		// A new snapshot from the bridge is one new second (or more, when the history grew by more).
		if (seconds.Count > 0 && !ReferenceEquals(seconds, _lastSeconds))
		{
			HistoryHead += Math.Max(1, seconds.Count - (_lastSeconds?.Count ?? 0));
		}
		_lastSeconds = seconds;
		WorstHistory = [.. seconds.Select(s => s.WorstMs)];
		TypicalHistory = [.. seconds.Select(s => s.TypicalMs)];
		TroubleMarks = [.. seconds.Select(s => s.HasTrouble)];
		ChartTop = ChartTopFor([.. WorstHistory, .. TypicalHistory], _service.IsWired);
		foreach (string p in new[] { nameof(HistoryHead), nameof(WorstHistory), nameof(TypicalHistory), nameof(TroubleMarks), nameof(ChartTop), nameof(ChartTopText), nameof(ShownLimitMs),
			nameof(RateNumber), nameof(RateValue), nameof(HasRate), nameof(DelayNumber), nameof(DelayValue), nameof(DelayCaption) })
		{
			OnPropertyChanged(p);
		}
	}
}
