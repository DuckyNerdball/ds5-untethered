// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Edges and lines the monitor sheet review asked for: the header buttons end on the cards' right edge (the Overview's last
// header button, the Controller page's Reset without the colour tile), a segmented choice beside its name sits in the middle
// of its row (clear of the separators), and the hairline width rule.
public sealed class PageEdgesTests
{
	private static readonly (double Width, double Height)[] Sizes = [(960, 640), (1280, 720), (1920, 1080), (2560, 1080), (3840, 2160)];

	[AvaloniaFact]
	public void HeaderButtons_EndOnTheCardsRightEdge()
	{
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in new[] { (Language.English, "en"), (Language.Turkish, "tr") })
			{
				Localizer.Chosen = language;
				foreach ((double w, double h) in Sizes)
				{
					foreach (bool running in new[] { true, false })
					{
						(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene(code);
						Localizer.Chosen = language;
						if (!running)
						{
							vm.Overview.ToggleBridgeCommand.Execute(null);
						}
						var window = new MainWindow { DataContext = vm, Width = w, Height = h };
						window.Show();
						string at = $"{code} {w}x{h} {(running ? "running" : "stopped")}";

						vm.Navigate(vm.Overview);
						MonitorSheet.Settle(window);
						OverviewView overview = window.GetVisualDescendants().OfType<OverviewView>().Single();
						Rect cards = MonitorSheet.InWindow(overview.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "CardsGrid"), window);
						Grid header = overview.GetVisualDescendants().OfType<Grid>().First(g => g.Classes.Contains("pageHeader"));
						Button last = header.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0)
							.OrderBy(b => MonitorSheet.InWindow(b, window).Right).Last();
						Assert.True(Math.Abs(MonitorSheet.InWindow(last, window).Right - cards.Right) <= 0.5,
							$"{at}: Overview's {last.Name} ends at {MonitorSheet.InWindow(last, window).Right:0.#}, the cards at {cards.Right:0.#}");

						vm.OpenController(ControllerPageViewModel.TestTab);
						MonitorSheet.Settle(window);
						Button reset = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ResetButton");
						TesterLayout tester = window.GetVisualDescendants().OfType<TesterLayout>().Single();
						Control tile = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LookCardControl");
						Assert.False(tile.IsVisible && tile.Bounds.Width > 0, $"{at}: the colour tile shows (the scene has no look)");
						Assert.True(Math.Abs(MonitorSheet.InWindow(reset, window).Right - MonitorSheet.InWindow(tester, window).Right) <= 0.5,
							$"{at}: Reset ends at {MonitorSheet.InWindow(reset, window).Right:0.#}, the cards at {MonitorSheet.InWindow(tester, window).Right:0.#}");
						window.Close();
						fake.Dispose();
					}
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// The Controller page's Motion Sensors card is as tall as its numbers at every size with three columns (stretched to the sides' bottom it had an
	// empty band of about 100 px under them at 1440p).
	[AvaloniaFact]
	public void MotionCard_FitsItsContent()
	{
		foreach ((double w, double h) in Sizes.Append((2560, 1440)))
		{
			(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene("en");
			var window = new MainWindow { DataContext = vm, Width = w, Height = h };
			window.Show();
			vm.OpenController(ControllerPageViewModel.TestTab);
			MonitorSheet.Settle(window);
			TesterLayout tester = window.GetVisualDescendants().OfType<TesterLayout>().Single();
			if (!tester.IsWide)
			{
				// (Stacked: it shares the top row with the calibration and the controller, as tall as the row.)
				window.Close();
				fake.Dispose();
				continue;
			}
			Border motion = (Border)tester.Children[2];
			double content = motion.Child!.DesiredSize.Height + motion.Padding.Top + motion.Padding.Bottom + motion.BorderThickness.Top + motion.BorderThickness.Bottom;
			Assert.True(motion.Bounds.Height - content <= 1, $"{w}x{h}: the motion card is {motion.Bounds.Height:0.#} high for {content:0.#} of content");
			window.Close();
			fake.Dispose();
		}
	}

	// Mouse Mode's Pointer Stick and Right Click: the choice in the middle of its row (as tall as the shared row height), so the
	// separators above and below it stay clear.
	[AvaloniaFact]
	public void MouseMode_Choices_SitInTheMiddleOfTheirRows()
	{
		foreach ((double w, double h) in Sizes)
		{
			(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene("en");
			var window = new MainWindow { DataContext = vm, Width = w, Height = h };
			window.Show();
			vm.OpenSettingsAt(Kopru.App.ViewModels.SettingsViewModel.MouseTab);
			MonitorSheet.Settle(window);
			foreach (string name in new[] { "PointerStickChoice", "RightClickChoice" })
			{
				ListBox choice = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == name);
				Grid row = choice.GetVisualAncestors().OfType<Grid>().First(g => g.Classes.Contains("settingRow"));
				Rect c = MonitorSheet.InWindow(choice, window), r = MonitorSheet.InWindow(row, window);
				double above = c.Top - r.Top, below = r.Bottom - c.Bottom;
				Assert.True(above >= 4 && Math.Abs(above - below) <= 1, $"{w}x{h} {name}: {above:0.#} above, {below:0.#} below in its row");
			}
			window.Close();
			fake.Dispose();
		}
	}

	[Theory]
	[InlineData(1.0, 1.0, 1.0)]      // design size at 100 %: whole pixels already
	[InlineData(1.0, 1.25, 1.0)]     // factor 1: the layout rounds to the pixels
	[InlineData(1.2, 1.25, 2 / 1.5)] // 1.5 px: two device pixels
	[InlineData(1.5, 1.0, 2 / 1.5)]  // 1920x1080 at 100 %
	[InlineData(1.75, 1.0, 2 / 1.75)]
	[InlineData(2.0, 1.0, 1.0)]      // 2 px already
	[InlineData(1.35, 1.5, 1.0)]     // 2.025 px
	[InlineData(0.85, 1.0, 2 / 0.85)] // the minimum window
	public void HairlineWidth_IsTwoDevicePixels_WhereOneDipWouldBeFaint(double factor, double scaling, double expected) =>
		Assert.Equal(expected, MainWindow.HairlineWidth(factor, scaling), 6);
}
