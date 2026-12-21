// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Every main page with the system's display scaling on common screens (1366x768 and 1080p at 100 %, 1080p at 125 % and
// 150 %, 1440p at 100 % and 150 %, 4K at 150 % and 200 %: the window gets the screen's size in DIPs and draws at the scaled pixel size), in English and
// Turkish. At each scaling: MonitorSheet's checks (nothing outside its card, button contents inside their button), and no
// text cut that is whole at 100 % in the same window size (layout rounding to the scaled pixels must not cost a text its
// room).
//
// Hairlines (separators and card borders) under the UiScale transform could fall between two pixel rows and draw as two
// faint rows; MainWindow.HairlineWidth draws them two device pixels wide where that can happen, so every one covers a pixel
// row (or column) whole. With KOPRU_SCALING_REPORT_DIR set, report.md lists the count per page.
public sealed class DisplayScalingTests
{
	public static readonly (double Width, double Height, double Scaling, string Screen)[] Screens =
	[
		(1366, 768, 1.0, "1366x768 at 100 %"), (1920, 1080, 1.0, "1920x1080 at 100 %"), (1536, 864, 1.25, "1920x1080 at 125 %"),
		(1280, 720, 1.5, "1920x1080 at 150 %"), (1707, 960, 1.5, "2560x1440 at 150 %"), (2560, 1440, 1.0, "2560x1440 at 100 %"),
		(2560, 1440, 1.5, "3840x2160 at 150 %"), (1920, 1080, 2.0, "3840x2160 at 200 %"),
	];

	[AvaloniaFact]
	public void EveryPage_AtDisplayScaling_StaysWhole()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_SCALING_REPORT_DIR") is { Length: > 0 } d ? d : null;
		List<string> problems = [];
		var report = new StringBuilder("# Display scaling\n\nHairlines (separators and card borders) with no whole pixel row or column, per page (English).\n");
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in new[] { (Language.English, "en"), (Language.Turkish, "tr") })
			{
				Localizer.Chosen = language;
				foreach ((double w, double h, double scaling, string screen) in Screens)
				{
					if (code == "en")
					{
						report.Append(FormattableString.Invariant($"\n## {screen} (window {w}x{h} DIPs, UiScale {UiScale.Factor(w, h):0.00})\n\n| page | faint hairlines | of |\n|---|---|---|\n"));
					}
					// The same scene twice: at 100 % (what is cut there is not this test's business) and at the scaling.
					Dictionary<string, HashSet<string>> cutAt100 = [];
					foreach (double s in new[] { 1.0, scaling })
					{
						(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene(code);
						Localizer.Chosen = language;
						var window = new MainWindow { DataContext = vm, Width = w, Height = h };
						window.Show();
						MonitorSheet.SetRenderScaling(window, s);
						try
						{
							foreach (string page in MonitorSheet.Pages(vm, fake))
							{
								MonitorSheet.Settle(window);
								HashSet<string> cut = Cut(window, vm);
								if (s == 1.0)
								{
									cutAt100[page] = cut;
									continue;
								}
								Assert.Equal(s, window.RenderScaling);
								string at = $"{page} {screen} {code}";
								problems.AddRange(MonitorSheet.Check(window, vm).Problems.Select(p => $"{at}: {p}"));
								problems.AddRange(cut.Except(cutAt100.GetValueOrDefault(page) ?? []).Select(t => $"{at}: {t} is cut (whole at 100 %)"));
								(List<string> faint, int all) = FaintHairlines(window, vm, s);
								problems.AddRange(faint.Select(f => $"{at}: the hairline {f} covers no pixel row whole"));
								if (code == "en")
								{
									report.Append($"| {page} | {faint.Count} | {all} |\n");
								}
							}
						}
						finally
						{
							window.Close();
							fake.Dispose();
						}
					}
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		if (dir != null)
		{
			Directory.CreateDirectory(dir);
			File.WriteAllText(Path.Combine(dir, "report.md"), report.ToString());
		}
		Assert.True(problems.Count == 0, string.Join("\n", problems.Take(40)));
	}

	// The tab strip's widths at a display scaling: every item at least its natural width, every edge on a device pixel, the
	// row filled to its edge (at 150 % the "Audio" tab got a third of a pixel too little and lost its last letters).
	[Theory]
	[InlineData(1.0)]
	[InlineData(1.25)]
	[InlineData(1.5)]
	[InlineData(2.0)]
	public void TabStrip_GivesEveryTabItsLabel_OnDevicePixels(double scaling)
	{
		double[] natural = [74.67, 116, 60.67, 66, 78.67, 80, 98.67];
		double target = 632;
		double[] widths = Kopru.App.Controls.ProportionalRowPanel.ComputeWidths(natural, natural.Sum(), target, scaling);
		double edge = 0;
		for (int i = 0; i < widths.Length; i++)
		{
			Assert.True(widths[i] >= natural[i] - 1e-6, $"tab {i}: {widths[i]} for {natural[i]}");
			edge += widths[i];
			double px = edge * scaling;
			Assert.True(Math.Abs(px - Math.Round(px)) < 1e-6 || i == widths.Length - 1, $"edge {i} at {px} px");
		}
		Assert.Equal(target, edge, 6);
	}

	// The texts of the page shown that are trimmed or cut to fewer lines than they need.
	private static HashSet<string> Cut(Window window, MainWindowViewModel vm) =>
	[
		.. MonitorSheet.PageView(window, vm).GetVisualDescendants().OfType<TextBlock>()
			.Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.TextLayout.TextLines.Any(l => l.HasCollapsed))
			.Select(t => $"{t.Name ?? "text"} \"{t.Text}\"")
	];

	// Hairlines: separators (Border.divider and the hairline-coloured top edges) and the outline of a card (Border.panel), up to
	// 2 DIP (the hairline width). Controls' own outlines (buttons, switches, chips) are not hairlines.
	// One is faint when, in device pixels, it covers no pixel row (or column) whole.
	private static (List<string> Faint, int All) FaintHairlines(Window window, MainWindowViewModel vm, double scaling)
	{
		List<string> faint = [];
		int all = 0;
		object? hairlineBrush = Avalonia.Application.Current!.FindResource("HairlineBrush");
		foreach (Border b in MonitorSheet.PageView(window, vm).GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0
			&& (b.Classes.Contains("divider") || b.Classes.Contains("panel") || ReferenceEquals(b.BorderBrush, hairlineBrush) && b.TemplatedParent == null)))
		{
			Rect r = MonitorSheet.InWindow(b, window);
			double factor = b.Bounds.Height > 0 ? r.Height / b.Bounds.Height : 1;
			List<(double From, double To)> lines = [];
			if (b.Background != null && b.Bounds.Height <= 2.01)
			{
				lines.Add((r.Top, r.Bottom));
			}
			else if (b.Background != null && b.Bounds.Width <= 2.01)
			{
				lines.Add((r.Left, r.Right));
			}
			else if (b.BorderBrush != null && b.BorderThickness is { Top: > 0 and <= 2.01 } t)
			{
				lines.Add((r.Top, r.Top + t.Top * factor));
				if (t.Left > 0)
				{
					lines.Add((r.Left, r.Left + t.Left * factor));
				}
			}
			foreach ((double from, double to) in lines)
			{
				all++;
				if (Math.Floor(to * scaling + 1e-6) - Math.Ceiling(from * scaling - 1e-6) < 1)
				{
					faint.Add(FormattableString.Invariant($"{b.Name ?? string.Join(".", b.Classes)} ({from * scaling:0.##}..{to * scaling:0.##} px)"));
				}
			}
		}
		return (faint, all);
	}
}
