// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The Controller page's header row (the tab strip and the Test tab's reset button beside it): every button label is whole,
// on one line and inside the row, at every size in the matrix, in Turkish, English, Russian and the pseudo-locale, with one,
// two and four controllers.
public sealed class ControllerHeaderFitTests
{
	[AvaloniaFact]
	public void HeaderRowButtons_AreWhole_AtEverySize()
	{
		List<string> problems = [];
		Language? before = Localizer.Chosen;
		try
		{
			IEnumerable<Language> languages = Localizer.Available.Where(l => l.Code is "tr" or "en" or "ru").Append(Language.Pseudo);
			foreach (Language language in languages)
			{
				Localizer.Chosen = language;
				foreach (int pads in new[] { 1, 2, 4 })
				{
					FakeControllerService fake = new(animate: false);
					for (int slot = 1; slot <= pads && pads > 1; slot++)
					{
						fake.ControllerList.Add(new ControllerEntry(((char)('a' + slot - 1)).ToString(), slot, "DualSense", false, true, 70, false, BridgeState.Running));
					}
					MainWindowViewModel vm = new(fake);
					vm.Sticks.StopPreview();
					foreach ((double width, double height) in FitCheck.Matrix)
					{
						var window = new MainWindow { DataContext = vm, Width = width, Height = height };
						window.Show();
						vm.OpenController(ControllerPageViewModel.TestTab);
						Dispatcher.UIThread.RunJobs();
						FitCheck.Settle(window);
						problems.AddRange(Check(window).Select(p => $"{language.Code} {pads} pads {width}x{height}: {p}"));
						window.Close();
					}
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
	}

	internal static IEnumerable<string> Check(Window window)
	{
		ControllerView page = window.GetVisualDescendants().OfType<ControllerView>().Single(v => v.IsEffectivelyVisible);
		ListBox tabs = page.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "ControllerTabs");
		Grid row = (Grid)tabs.Parent!;
		Rect rowRect = FitCheck.Bounds(row, page);
		foreach (Button button in row.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
		{
			Rect r = FitCheck.Bounds(button, page);
			if (r.Left < rowRect.Left - 0.5 || r.Right > rowRect.Right + 0.5)
			{
				yield return $"button {button.Name} {r} outside the row {rowRect}";
			}
			foreach (TextBlock text in button.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
			{
				var fresh = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
				fresh.Measure(Size.Infinity);
				if (text.TextLayout.TextLines.Count != 1 || text.TextLayout.TextLines.Any(l => l.HasCollapsed) || text.Bounds.Width + 1 < fresh.DesiredSize.Width
					|| FitCheck.Bounds(text, page).Right > r.Right + 0.5)
				{
					yield return $"button {button.Name} label \"{text.Text}\" clipped or wrapped ({text.Bounds.Width:F1} < {fresh.DesiredSize.Width:F1}, {text.TextLayout.TextLines.Count} lines)";
				}
			}
		}
	}
}
