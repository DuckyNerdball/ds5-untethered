// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Audio;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The mixer opened from the Sound part's Mixer button: one row per app with sound under "Apps" (Windows' sounds first,
// then the apps playing now, then the rest), following apps that start or stop playing while it is open; at most six
// rows show, more scroll inside the list while the title stays. The device pickers are the card's own, not here. The Windows page is an accent "›" link.
public class MixerAppTests
{
	private static (MainWindowViewModel Vm, FakeControllerService Fake, MainWindow Window) Open(double w = 960, double h = 640)
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })));
		var window = new MainWindow { DataContext = vm, Width = w, Height = h };
		window.Show();
		vm.SelectedNav = vm.NavItems[0];
		Settle();
		return (vm, fake, window);
	}

	private static Button MixerButton(Window window) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MixerButton");

	private static StackPanel ShowMixer(Window window)
	{
		Button button = MixerButton(window);
		button.Flyout!.ShowAt(button);
		Settle();
		return Panel(window);
	}

	private static StackPanel Panel(Window window) =>
		window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "MixerPanel");

	[AvaloniaFact]
	public void Opens_WithTheApps_InOrder_AndWatchesOnlyWhileOpen()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Open();
		Assert.Equal(0, fake.AppSessions.Watching);
		Button button = MixerButton(window);
		StackPanel panel = ShowMixer(window);
		Assert.Equal(1, fake.AppSessions.Watching);
		Assert.Contains(":flyout-open", button.Classes);
		string[] captions = [.. panel.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("mixerCaption")).Select(t => t.Text ?? "")];
		Assert.Equal([Text.MixerApps()], captions);
		// The sound devices are the card's own pickers under the level rows, not again in the mixer.
		Assert.Empty(panel.GetVisualDescendants().OfType<ComboBox>());
		MixerViewModel mixer = vm.Overview.Quick.Mixer;
		Assert.Equal([Text.MixerSystemSounds(), "Starlight Rally", "Web Browser", "Voice Chat"], mixer.Apps.Select(a => a.Name));
		Assert.Equal(80, mixer.Apps[1].Volume);
		Assert.True(mixer.Apps[3].Muted);
		// The Windows page: an accent link ending in "›".
		Button link = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MixerWindowsLink");
		Assert.Contains("accent", link.Classes);
		Assert.EndsWith("›", link.GetVisualDescendants().OfType<TextBlock>().Single().Text);
		string? opened = null;
		mixer.OpenUri = u => opened = u;
		link.Command!.Execute(null);
		Assert.Equal("ms-settings:apps-volume", opened);
		button.Flyout!.Hide();
		Settle();
		Assert.Equal(0, fake.AppSessions.Watching);
		window.Close();
	}

	[AvaloniaFact]
	public void FollowsAppsThatStartOrStop_AndSetsTheirVolumeAndMute()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Open();
		MixerViewModel mixer = vm.Overview.Quick.Mixer;
		fake.AppSessions.Start(new AppAudioSession(@"C:\Apps\Music\music.exe", "Music Player", null, 0.5f, false, true));
		Settle();
		Assert.Equal([Text.MixerSystemSounds(), "Music Player", "Starlight Rally", "Web Browser", "Voice Chat"], mixer.Apps.Select(a => a.Name));
		fake.AppSessions.Stop(@"C:\Apps\Browser\browser.exe");
		Settle();
		Assert.DoesNotContain(mixer.Apps, a => a.Name == "Web Browser");
		AppAudioItem game = mixer.Apps.Single(a => a.Name == "Starlight Rally");
		game.Volume = 33.4;
		Assert.Equal(0.33f, fake.AppSessions.Sessions.Single(s => s.Name == "Starlight Rally").Volume, 3);
		Assert.Equal(Text.PercentValue(33), game.VolumeText);
		game.ToggleMuteCommand.Execute(null);
		Assert.True(fake.AppSessions.Sessions.Single(s => s.Name == "Starlight Rally").Muted);
		Assert.Equal(Text.SystemVolumeUnmute(), game.MuteTip);
		fake.AppSessions.Clear();
		Settle();
		Assert.True(mixer.ShowsNoApps);
		StackPanel panel = ShowMixer(window);
		Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Text.MixerNoApps() && t.IsEffectivelyVisible);
		window.Close();
	}

	// Eight apps: six rows show, the rest scroll inside the list; the title, the pickers and the list keep one height.
	[AvaloniaFact]
	public void EightApps_ShowSix_AndScrollInsideTheList()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = Open();
		for (int i = 0; i < 4; i++)
		{
			fake.AppSessions.Start(new AppAudioSession($@"C:\Apps\App{i}\app.exe", $"Sample App {i + 1}", null, 0.6f, false, false));
		}
		Settle();
		Assert.Equal(8, vm.Overview.Quick.Mixer.Apps.Count);
		StackPanel panel = ShowMixer(window);
		ScrollViewer scroll = panel.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "MixerAppsScroll");
		Assert.Equal(OverviewView.MixerListHeight, scroll.Bounds.Height, 0.5);
		Assert.True(scroll.Extent.Height > scroll.Viewport.Height + 60, $"extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
		Control[] rows = [.. scroll.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("appRow"))];
		Assert.Equal(30, rows[0].Bounds.Height, 0.5);
		Assert.Equal(34, rows[1].TranslatePoint(default, scroll)!.Value.Y - rows[0].TranslatePoint(default, scroll)!.Value.Y, 0.5);
		// Nothing in the panel is cut off or leaves the window.
		Rect box = Bounds(panel.GetVisualAncestors().OfType<FlyoutPresenter>().First(), window);
		Assert.True(box.Right <= window.ClientSize.Width && box.Bottom <= window.ClientSize.Height && box.Top >= 0, $"the mixer {box} leaves the window");
		window.Close();
	}

	// The mixer covers the quick settings' values to the card's inner right edge, so none shows past it.
	[AvaloniaTheory]
	[InlineData(960, 640)]
	[InlineData(1100, 700)]
	[InlineData(1366, 768)]
	[InlineData(1920, 1080)]
	public void CoversTheQuickSettingsValues(double w, double h)
	{
		(_, _, MainWindow window) = Open(w, h);
		StackPanel panel = ShowMixer(window);
		Rect box = Bounds(panel.GetVisualAncestors().OfType<FlyoutPresenter>().First(), window);
		Border quick = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("quickCard"));
		Rect card = Bounds(quick, window);
		foreach (TextBlock value in quick.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("value") && t.IsEffectivelyVisible))
		{
			Rect v = Bounds(value, window);
			if (v.Bottom > box.Top && v.Top < box.Bottom)
			{
				Assert.True(v.Right <= box.Right + 0.5, $"{w}x{h}: the value {value.Text} at {v} shows past the mixer {box}");
			}
		}
		Assert.True(box.Right <= card.Right, $"{w}x{h}: the mixer {box} passes the card {card}");
		window.Close();
	}

	// In the window's units, through the page's scale.
	private static Rect Bounds(Visual c, Visual to) =>
		new(c.TranslatePoint(default, to)!.Value, c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), to)!.Value);

	private static void Settle()
	{
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		Dispatcher.UIThread.RunJobs();
	}
}
