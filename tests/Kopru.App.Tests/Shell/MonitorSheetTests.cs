// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Every main page on common monitors (1280x720 to 3840x2160 and an ultra-wide), in English and Turkish: each frame passes
// MonitorSheet's checks (nothing outside its card, button contents inside their button, nothing into the window's right or
// bottom edge). The share of the page's width the content spans is reported, not checked: at 4K the scale is capped (UiScale.Max), so
// the design is centred with room around it by choice.
//
// With KOPRU_MONITOR_SHEET_DIR set (tools\monitor-sheet.ps1) it writes every frame as {page}-{w}x{h}-{lang}.png, one
// contact sheet per page ({page}-sheet.png) and report.md (per size: problems and the width share of every page).
public sealed class MonitorSheetTests
{
	public static readonly (double Width, double Height)[] Monitors = [(1280, 720), (1366, 768), (1920, 1080), (2560, 1440), (2560, 1080), (3840, 2160)];

	[AvaloniaFact]
	public void EveryPage_OnEveryMonitor_PassesTheChecks()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_MONITOR_SHEET_DIR") is { Length: > 0 } d ? d : null;
		if (dir != null)
		{
			Directory.CreateDirectory(dir);
		}
		List<string> problems = [];
		// page -> (label, file); size -> page -> width share
		Dictionary<string, List<(string, string)>> shots = [];
		Dictionary<string, SortedDictionary<string, (double Width, double Height)>> widthUse = [];
		Dictionary<string, List<string>> sizeProblems = [];
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in new[] { (Language.English, "en"), (Language.Turkish, "tr") })
			{
				Localizer.Chosen = language;
				foreach ((double w, double h) in Monitors)
				{
					string size = $"{w}x{h}";
					(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene(code);
					Localizer.Chosen = language;
					var window = new MainWindow { DataContext = vm, Width = w, Height = h };
					window.Show();
					try
					{
						foreach (string page in MonitorSheet.Pages(vm, fake))
						{
							MonitorSheet.Settle(window);
							string at = $"{page} {size} {code}";
							(List<string> found, double use, double tall) = MonitorSheet.Check(window, vm);
							using var frame = window.CaptureRenderedFrame()!;
							double pageLeft = MonitorSheet.InWindow(MonitorSheet.PageView(window, vm), window).Left / window.Bounds.Width;
							int edge = MonitorSheet.EdgePixels(frame, pageLeft);
							if (edge > 0)
							{
								found.Add($"{edge} pixels run into the window's right or bottom edge");
							}
							problems.AddRange(found.Select(f => $"{at}: {f}"));
							(sizeProblems.TryGetValue(size, out List<string>? list) ? list : sizeProblems[size] = []).AddRange(found.Select(f => $"{page} {code}: {f}"));
							if (code == "en")
							{
								(widthUse.TryGetValue(size, out var row) ? row : widthUse[size] = [])[page] = (use, tall);
							}
							if (dir != null)
							{
								string file = Path.Combine(dir, $"{page}-{size}-{code}.png");
								frame.Save(file);
								(shots.TryGetValue(page, out var l) ? l : shots[page] = []).Add(($"{size} {code}", file));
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
		finally
		{
			Localizer.Chosen = before;
		}
		if (dir != null)
		{
			foreach ((string page, List<(string, string)> list) in shots)
			{
				MonitorSheet.ContactSheet(Path.Combine(dir, $"{page}-sheet.png"), list, Monitors.Length);
			}
			File.WriteAllText(Path.Combine(dir, "report.md"), Report(sizeProblems, widthUse));
		}
		Assert.True(problems.Count == 0, string.Join("\n", problems.Take(40)));
	}

	private static string Report(Dictionary<string, List<string>> problems, Dictionary<string, SortedDictionary<string, (double Width, double Height)>> widthUse)
	{
		var sb = new StringBuilder("# Monitor sheet\n\nPer window size: the checks' findings (English and Turkish) and the share of the page's width its content spans and of its height it reaches down to (English).\n");
		foreach ((double w, double h) in Monitors)
		{
			string size = $"{w}x{h}";
			sb.Append(FormattableString.Invariant($"\n## {size} (UiScale {UiScale.Factor(w, h):0.00}, layout {w / UiScale.Factor(w, h):0}x{h / UiScale.Factor(w, h):0})\n\n"));
			List<string> found = problems.GetValueOrDefault(size) ?? [];
			sb.Append(found.Count == 0 ? "No problems.\n" : string.Join("\n", found.Select(f => "- " + f)) + "\n");
			sb.Append("\n| page | width used | height used |\n|---|---|---|\n");
			foreach ((string page, (double use, double tall)) in widthUse.GetValueOrDefault(size) ?? [])
			{
				sb.Append(FormattableString.Invariant($"| {page} | {use * 100:0} %{(use < 0.6 ? " (under 60 %)" : "")} | {tall * 100:0} %{(tall < 0.6 ? " (under 60 %)" : "")} |\n"));
			}
		}
		return sb.ToString();
	}
}
