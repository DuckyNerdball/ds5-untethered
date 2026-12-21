// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// For a visual review (English, 1100x700 and 960x640): the Controller page's Outputs tab, the game panel's rumble view
// with each Rumble Feel choice and with Turn Sound Into Haptics waiting for a game, and the Rumble Feel hint as its tooltip shows it. Only with KOPRU_CLASSIC_RENDER_DIR set;
// otherwise it does nothing.
public sealed class ClassicRumbleRenderTests
{
	private static readonly (double Width, double Height)[] Sizes = [(1100, 700), (960, 640)];

	// Every locale file in the repo (shipped or not yet) and the pseudo-locale (about 40 % longer).
	public static IEnumerable<object[]> Locales() =>
		StringCatalog.EmbeddedCodes().Select(c => new object[] { c }).Append([Language.Pseudo.Code]);

	// Rumble Feel's three choices are never cut (beside the label, or under it when too long); Sound Range's never in a
	// real language (it widens to the left first; only the pseudo-locale may shorten them, with the full word as the
	// tooltip); with Turn Sound Into Haptics waiting for its game, every row down to Sound Range stays inside the panel;
	// the source line and state chip never run under the actions.
	[AvaloniaTheory]
	[MemberData(nameof(Locales))]
	public async Task FeelPickerAndWaitingNote_Fit(string code)
	{
		Language? before = Localizer.Chosen;
		List<string> problems = [];
		try
		{
			Localizer.Chosen = code == "qps" ? Language.Pseudo : new Language(code);
			foreach (((double width, double height), string kind) in Sizes.SelectMany(size => new[] { (size, "installed"), (size, "supported") }))
			{
				(MainWindowViewModel vm, MainWindow window) = await GamePanelTests.OpenPanel(kind, code == "qps" ? "en" : code, width, height);
				Localizer.Chosen = code == "qps" ? Language.Pseudo : new Language(code);
				GamePanelViewModel panel = vm.SupportedGames.Panel;
				panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
				panel.ShowVibration(VibrationView.Rumble);
				panel.Feel.FeelIndex = 2;
				panel.AudioHaptics.On = true;
				Settle(window);
				string at = $"{code} {width}x{height} {kind}";
				problems.AddRange(Check(window, code == Language.Pseudo.Code).Select(p => $"{at}: {p}"));
				window.Close();
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
	}

	private static IEnumerable<string> Check(Window window, bool pseudo)
	{
		GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
		Control Named(string name) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
		foreach (string name in pseudo ? new[] { "PanelFeelPicker" } : ["PanelFeelPicker", "PanelBandPicker"])
		{
			foreach (TextBlock text in Named(name).GetVisualDescendants().OfType<TextBlock>())
			{
				var probe = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily, FontWeight = text.FontWeight };
				probe.Measure(Size.Infinity);
				if (probe.DesiredSize.Width > text.Bounds.Width + 0.5)
				{
					yield return $"{name} \"{text.Text}\" cut ({probe.DesiredSize.Width:F1} > {text.Bounds.Width:F1})";
				}
			}
		}
		// The source line and state chip never run under the actions.
		Control source = Named("PanelSourceRow"), actions = Named("PanelActions");
		if (actions.IsEffectivelyVisible && actions.Bounds.Width > 0 && FitCheck.Bounds(source, window).Right > FitCheck.Bounds(actions, window).Left - 8)
		{
			yield return $"the source line reaches {FitCheck.Bounds(source, window).Right:F1}, the actions start at {FitCheck.Bounds(actions, window).Left:F1}";
		}
		Control waiting = Named("PanelAudioWaitingNote");
		if (((GamePanelViewModel)view.DataContext!).AudioHaptics.ShowsWaitingNote && (!waiting.IsEffectivelyVisible || Named("PanelAudioNote").IsEffectivelyVisible))
		{
			yield return "the waiting note does not replace the effects note";
		}
		Control scroll = Named("PanelScroll");
		Rect viewport = FitCheck.Bounds(scroll, window);
		ListBox band = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource == ((GamePanelViewModel)view.DataContext!).AudioHaptics.BandChoices);
		Rect bandBounds = FitCheck.Bounds(band, window);
		if (bandBounds.Bottom > viewport.Bottom + 0.5)
		{
			yield return $"Sound Range ends at {bandBounds.Bottom:F1}, below the panel's {viewport.Bottom:F1}";
		}
		foreach (string problem in FitCheck.CutText(Named("PanelAudioRows")).Concat(FitCheck.CutText(Named("PanelClassicRumbleRows"))))
		{
			yield return problem;
		}
	}

	// For a visual review: the Outputs tab, the rumble view with Classic picked and with Turn Sound Into Haptics waiting
	// (also in the pseudo-locale, about 40 % longer), and the Rumble Feel hint. Only with KOPRU_CLASSIC_RENDER_DIR set.
	[AvaloniaFact]
	public async Task RenderForReview()
	{
		string? outDir = Environment.GetEnvironmentVariable("KOPRU_CLASSIC_RENDER_DIR") is { Length: > 0 } d ? d : null;
		if (outDir == null)
		{
			return;
		}
		Directory.CreateDirectory(outDir);
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((double width, double height) in Sizes)
			{
				string size = $"{width}x{height}";
				Localizer.Chosen = Language.English;
				var service = new FakeControllerService(animate: false);
				var vm = new MainWindowViewModel(service, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now, Language = "en" })));
				vm.Overview.ToggleBridgeCommand.Execute(null);
				service.Tick();
				var window = new MainWindow { DataContext = vm, Width = width, Height = height };
				window.Show();
				vm.OpenController(ControllerPageViewModel.OutputsTab);
				Save(window, outDir, $"02-outputs-{size}-en.png");
				window.Close();

				foreach (string code in new[] { "en", "qps" })
				{
					Localizer.Chosen = code == "qps" ? Language.Pseudo : Language.English;
					(MainWindowViewModel games, MainWindow panelWindow) = await GamePanelTests.OpenPanel("supported", "en", width, height);
					Localizer.Chosen = code == "qps" ? Language.Pseudo : Language.English;
					GamePanelViewModel panel = games.SupportedGames.Panel;
					panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
					panel.ShowVibration(VibrationView.Rumble);
					panel.Feel.FeelIndex = 2;
					Save(panelWindow, outDir, $"04-rumble-feel-classic-{size}-{code}.png");
					panelWindow.Close();

					(MainWindowViewModel idle, MainWindow idleWindow) = await GamePanelTests.OpenPanel("installed", "en", width, height);
					Localizer.Chosen = code == "qps" ? Language.Pseudo : Language.English;
					GamePanelViewModel idlePanel = idle.SupportedGames.Panel;
					idlePanel.SelectedSegment = GamePanelViewModel.VibrationSegment;
					idlePanel.ShowVibration(VibrationView.Rumble);
					idlePanel.AudioHaptics.On = true;
					Save(idleWindow, outDir, $"07-audio-waiting-{size}-{code}.png");
					idleWindow.Close();
				}
			}
			Localizer.Chosen = Language.English;
			SaveHint(outDir);
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// The hint the Rumble Feel row shows as its tooltip, drawn as an open tooltip (headless windows do not show popups).
	private static void SaveHint(string outDir)
	{
		var window = new Window
		{
			Width = 400,
			Height = 200,
			RequestedThemeVariant = ThemeVariant.Dark,
			Background = new SolidColorBrush(Color.Parse("#16181C")),
			Content = new ToolTip { Content = Text.RumbleFeelHint(), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20), Opacity = 1 },
		};
		window.Show();
		Save(window, outDir, "06-rumble-feel-hint-en.png");
		window.Close();
	}

	private static void Settle(Window window)
	{
		FitCheck.Settle(window);
		Thread.Sleep(120);
		FitCheck.Settle(window);
		Dispatcher.UIThread.RunJobs();
	}

	private static void Save(Window window, string outDir, string name)
	{
		Settle(window);
		// Past every transition (a switch just turned on fades its colour in), then draw.
		for (int tick = 0; tick < 30; tick++)
		{
			Thread.Sleep(16);
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		using var frame = window.CaptureRenderedFrame();
		Assert.NotNull(frame);
		frame!.Save(Path.Combine(outDir, name));
	}
}
