// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Diagnostics;

namespace Kopru.App.Tests;

// The Overview's live card: the delay chart (a bounded height, a scale that never zooms in tighter than its minimum, a
// minute of the bridge's history with ticks under the troubled seconds) and the quality gauge.
public class OverviewLiveChartTests
{
	[Fact]
	public void Scale_NeverBelowTheMinimum_SoSmallJitterStaysFlat()
	{
		// ~1 ms with sub-millisecond jitter: the axis stays at 0-5 ms.
		Assert.Equal(5, Sparkline.ScaleTop(5, [0.9, 1.1, 1.3], [1.8, 2.2]));
		// Nothing yet.
		Assert.Equal(5, Sparkline.ScaleTop(5, [], []));
		// A real spike above the minimum: the highest value with 15 % headroom.
		Assert.Equal(12 * 1.15, Sparkline.ScaleTop(5, [1.0, 1.2], [3.0, 12.0]), 6);
		Assert.Equal(6 * 1.15, Sparkline.ScaleTop(5, [6.0]), 6);
		// Just under the minimum after headroom: still the minimum; a second without a reading is no value.
		Assert.Equal(5, Sparkline.ScaleTop(5, [4.3, double.NaN]));
	}

	[AvaloniaFact]
	public void Graph_KeepsItsHeight_AtTheDefaultAndALargeWindow()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Show();
		for (int s = 0; s < LivePanelViewModel.HistoryLength; s++)
		{
			fake.AddSecond(1.0, 2.0);
		}
		vm.Overview.Live.Sample();
		Dispatcher.UIThread.RunJobs();
		window.UpdateLayout();

		// The graph takes the little height the live card gets to end on the quick settings' line: never under its
		// minimum (40) and never over its cap (260; a tall window's spare height also reaches it), whatever the window size.
		Sparkline graph = window.GetVisualDescendants().OfType<Sparkline>().Single(g => g.IsEffectivelyVisible);
		Assert.InRange(graph.Bounds.Height, 39, 261);
		// Scaled to the data: a 2 ms worst on a 0-10 ms axis; a minute across the full width.
		Assert.Equal(10, graph.Maximum);
		Assert.Equal(LivePanelViewModel.HistoryLength, graph.Capacity);
		Assert.Equal(LivePanelViewModel.HistoryLength, graph.Values!.Count);

		window.Width = 1680;
		window.Height = 1050;
		Dispatcher.UIThread.RunJobs();
		window.UpdateLayout();
		Assert.InRange(graph.Bounds.Height, 39, 261);
		// A larger window shows the same layout scaled up (UiScale), not stretched cards: the live card keeps its layout height
		// and is drawn 1.5 times as large.
		Assert.Equal(1.5, window.ContentScale);
		Border card = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("panel") && b.GetVisualDescendants().Contains(graph));
		Avalonia.Point? top = card.TranslatePoint(new Avalonia.Point(0, 0), window);
		Avalonia.Point? bottom = card.TranslatePoint(new Avalonia.Point(0, card.Bounds.Height), window);
		Assert.InRange(bottom!.Value.Y - top!.Value.Y, card.Bounds.Height * 1.5 - 1, card.Bounds.Height * 1.5 + 1);
		window.Close();
	}

	// The chart is fed from the bridge's own history (kept while the page is hidden): a minute with its lost seconds and
	// pauses as ticks, and nothing once the bridge stops.
	[AvaloniaFact]
	public void Chart_ShowsTheBridgesMinute_WithTicksForTroubledSeconds()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Show();
		vm.Overview.SetVisible(false);
		for (int s = 0; s < LivePanelViewModel.HistoryLength + 10; s++)
		{
			fake.AddSecond(1.0, 3.0 + s % 3, lost: s == 50 ? 4 : 0, longGaps: s == 60 ? 1 : 0);
		}
		// Shown again: the whole minute is there at once, without waiting for the page's own samples.
		vm.Overview.SetVisible(true);
		LivePanelViewModel live = vm.Overview.Live;
		Assert.Equal(LivePanelViewModel.HistoryLength, live.WorstHistory.Count);
		Assert.Equal(LivePanelViewModel.HistoryLength, live.TroubleMarks.Count);
		// Seconds 50 and 60 of 70, in a window of the last 60 (10 to 69).
		Assert.Equal([40, 50], live.TroubleMarks.Select((t, i) => (t, i)).Where(x => x.t).Select(x => x.i));
		Settle();
		Sparkline graph = window.GetVisualDescendants().OfType<Sparkline>().Single(g => g.IsEffectivelyVisible);
		Assert.Same(live.TroubleMarks, graph.Marks);
		// The newest second sits at the right edge of the plot.
		Assert.Equal(graph.PlotWidth, graph.XOf(59, 60), 3);

		fake.StopBridgeAsync();
		Assert.Empty(live.WorstHistory);
		Assert.Empty(live.TroubleMarks);
		window.Close();
	}

	// The gauge: three pieces in the verdict's colour for Good, two for Fair, one for Weak, none while measuring.
	[AvaloniaFact]
	public void Gauge_LightsAPieceForEachStepOfQuality()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Show();
		QualityGauge gauge = window.GetVisualDescendants().OfType<QualityGauge>().Single(g => g.Name == "LinkGauge");
		foreach ((LinkQuality state, int level, string brush) in new[] { (LinkQuality.Good, 3, "IndicatorOnBrush"), (LinkQuality.Borderline, 2, "IndicatorWaitBrush"),
			(LinkQuality.Poor, 1, "DangerBrush"), (LinkQuality.Measuring, 0, "MutedBrush") })
		{
			fake.LinkQuality = new LinkQualityReading(state, 4, 0, 0, 700);
			fake.RaiseStateChanged();
			Settle();
			Assert.Equal(level, gauge.Level);
			Assert.Equal(((Avalonia.Media.ISolidColorBrush)window.FindResource(brush)!).Color, ((Avalonia.Media.ISolidColorBrush)gauge.Fill!).Color);
		}
		window.Close();
	}

	private static (MainWindowViewModel, FakeControllerService, MainWindow) Show()
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake);
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.SelectedNav = vm.NavItems[0];
		vm.Overview.ToggleBridgeCommand.Execute(null);
		fake.Tick();
		fake.LinkQuality = new LinkQualityReading(LinkQuality.Good, 4.6, 0, 0, 718);
		fake.RaiseStateChanged();
		Settle();
		return (vm, fake, window);
	}

	private static void Settle() => LiveCardRenderTests.Settle();
}
