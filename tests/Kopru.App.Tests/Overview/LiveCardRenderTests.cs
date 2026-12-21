// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Diagnostics;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The Overview's live card with realistic data: a minute of a good link with a short borderline stretch and a few seconds
// that lost reports; and a weak link with spikes over the "you can feel it" limit. Turkish and English, at 1100x700 and
// 1152x700. With KOPRU_LIVE_RENDER_DIR set each is saved as live-link-{w}x{h}-{lang}.png (the weak link as
// live-link-weak-...), Russian and Chinese too.
public sealed class LiveCardRenderTests
{
	public static readonly string[] States = ["good-rest", "good-active", "weak"];

	[AvaloniaFact]
	public void Render_LiveCard()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_LIVE_RENDER_DIR") is { Length: > 0 } d ? d : null;
		Language? before = Localizer.Chosen;
		try
		{
			// Russian and Chinese (the longest and the CJK labels) only when the files are wanted.
			(Language, string)[] languages = dir == null
				? [(Language.English, "en"), (Language.Turkish, "tr")]
				: [(Language.English, "en"), (Language.Turkish, "tr"), (new Language("ru"), "ru"), (new Language("zh-Hans"), "zh")];
			foreach ((Language language, string code) in languages)
			{
				Localizer.Chosen = language;
				foreach (string state in new[] { "good-active", "weak" })
				{
					(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Show(state);
					foreach ((double w, double h) in new[] { (1100.0, 700.0), (1152.0, 700.0) })
					{
						window.Width = w;
						window.Height = h;
						Settle();
						using var frame = window.CaptureRenderedFrame();
						Assert.NotNull(frame);
						if (dir != null)
						{
							Directory.CreateDirectory(dir);
							string name = state == "weak" ? "link-weak" : "link";
							frame!.Save(Path.Combine(dir, $"live-{name}-{w}x{h}-{code}.png"));
						}
					}
					window.Close();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// One frame in the middle of the motion (files only, with KOPRU_LIVE_RENDER_DIR): a spike just arrived, so the scale
	// is half way up, the new second half slid in, the headline counting and the gauge and colours crossfading to fair.
	[AvaloniaFact]
	public void Render_LiveCard_MidMotion()
	{
		if (Environment.GetEnvironmentVariable("KOPRU_LIVE_RENDER_DIR") is not { Length: > 0 } dir)
		{
			return;
		}
		Language? before = Localizer.Chosen;
		try
		{
			Localizer.Chosen = Language.Turkish;
			(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Show("good-active");
			vm.SetWindowActive(true);
			TimeSpan now = TimeSpan.FromSeconds(100);
			Func<TimeSpan> clock = () => now;
			foreach (Avalonia.Visual v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window))
			{
				switch (v)
				{
					case Kopru.App.Controls.Sparkline c: c.Clock = clock; break;
					case Kopru.App.Controls.QualityGauge g: g.Clock = clock; break;
					case Kopru.App.Controls.TweenNumber t: t.Clock = clock; break;
				}
			}
			Settle();
			fake.AddSecond(2.6, 41, 640);
			fake.InputRateHz = 640;
			fake.LinkQuality = new LinkQualityReading(LinkQuality.Borderline, 41, 0.2, 1, 640);
			vm.Overview.Live.Sample();
			fake.RaiseStateChanged();
			Settle();
			now += TimeSpan.FromMilliseconds(120);
			foreach (Avalonia.Visual v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window))
			{
				if (v is Kopru.App.Controls.Sparkline or Kopru.App.Controls.QualityGauge or Kopru.App.Controls.TweenNumber)
				{
					((Avalonia.Controls.Control)v).InvalidateVisual();
				}
			}
			Settle();
			using var frame = window.CaptureRenderedFrame();
			Directory.CreateDirectory(dir);
			frame!.Save(Path.Combine(dir, "live-link-midmotion-1100x700-tr.png"));
			window.Close();
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// The Overview with the bridge running and a minute of history shaped like the state.
	internal static (MainWindowViewModel Vm, FakeControllerService Fake, MainWindow Window) Show(string state)
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake);
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.SelectedNav = vm.NavItems[0];
		vm.Overview.ToggleBridgeCommand.Execute(null);
		fake.Tick();
		Apply(vm, fake, state);
		Settle();
		return (vm, fake, window);
	}

	internal static void Apply(MainWindowViewModel vm, FakeControllerService fake, string state)
	{
		bool weak = state == "weak";
		for (int s = 0; s < LivePanelViewModel.HistoryLength; s++)
		{
			double wave = Math.Sin(s / 2.3);
			if (weak)
			{
				fake.AddSecond(6 + 2 * wave, s % 6 == 2 ? 48 + 6 * wave : 14 + 5 * wave, 560 + 30 * wave, lost: s % 7 == 3 ? 9 : 0, longGaps: s % 11 == 5 ? 2 : 0);
			}
			else
			{
				// A good link with a borderline stretch around 20-28 s ago and three seconds that lost a few reports.
				bool borderline = s is >= 32 and <= 40;
				double worst = borderline ? 15 + 5 * Math.Sin((s - 32) / 8.0 * Math.PI) + 2 * wave : 4.4 + 0.8 * wave;
				fake.AddSecond(borderline ? 2.4 + 0.6 * wave : 1.0 + 0.2 * wave, worst, borderline ? 640 + 20 * wave : 718 + 6 * wave,
					lost: s is 12 or 35 or 38 ? 3 : 0, longGaps: s == 36 ? 1 : 0);
			}
		}
		vm.Overview.Live.Sample();
		fake.LinkQuality = weak ? new LinkQualityReading(LinkQuality.Poor, 48, 1.4, 6, 560) : new LinkQualityReading(LinkQuality.Good, 4.6, 0, 0, 718);
		if (state == "good-active")
		{
			vm.Settings.MicEnabled = true;
			fake.MicLevel = 0.4;
			fake.RawInput = [168, 96, 131, 125, 178, 64, 0, 0, 0];
			fake.SetHapticsLevels(0.62, 0.35);
		}
		else
		{
			fake.RawInput = [128, 128, 128, 128, 0, 0, 0, 0, 0];
			fake.SetHapticsLevels(0, 0);
		}
		fake.RaiseStateChanged();
	}

	internal static void Settle()
	{
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
	}
}
