// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Profiles;

namespace Kopru.App.Tests;

// The pop-ups (a game's panel, the profile editor, the combo editor) sit on a scrim of the window's own colour at 88-90 %
// covering the page (the page a faint ghost: no half page title, no button colour reads), top-aligned 48 window DIPs below
// the window's top at every UiScale, ending at least 48 above its bottom, centred across the page, with what does not fit
// scrolling inside, a soft shadow, and its content 16 in from every edge (on the right with the scroll bar's 12 lane).
public sealed class GameDialogBackdropTests
{
	private static readonly (double Width, double Height)[] Sizes = [(960, 640), (1280, 720), (1920, 1080), (2560, 1440)];

	[AvaloniaFact]
	public async Task PopUps_SitOnAScrim_TopAligned_WithinTheWindow()
	{
		foreach ((double w, double h) in Sizes)
		{
			(_, MainWindow games) = await GamePanelTests.OpenPanel("supported", "tr", w, h);
			FitCheck.Settle(games);
			Check(games, "GameDialogBackdrop", "GameDialog", $"game panel {w}x{h}");
			games.Close();

			(MainWindowViewModel vm, FakeControllerService fake) = SettingsFitTests.FullCase("tr");
			var window = new MainWindow { DataContext = vm, Width = w, Height = h };
			window.Show();
			vm.OpenSettingsAt(SettingsViewModel.ControllersTab);
			vm.Settings.ProfilesPanel.EditSettings(ProfileBook.DefaultId);
			FitCheck.Settle(window);
			Check(window, "ProfileEditorBackdrop", "ProfileEditorDialog", $"profile editor {w}x{h}");
			vm.Settings.ProfilesPanel.Editor.CloseCommand.Execute(null);
			vm.OpenSettingsAt(SettingsViewModel.ShortcutsTab);
			vm.Settings.CombosPanel.AddCommand.Execute(null);
			FitCheck.Settle(window);
			Check(window, "ComboEditorBackdrop", "ComboEditorDialog", $"combo editor {w}x{h}");
			window.Close();
			fake.Dispose();
		}
	}

	private static void Check(MainWindow window, string backdropName, string dialogName, string at)
	{
		Dispatcher.UIThread.RunJobs();
		Border backdrop = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == backdropName);
		Border dialog = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == dialogName);
		Assert.True(backdrop.IsEffectivelyVisible && dialog.IsEffectivelyVisible, $"{at}: not shown");
		var page = (Control)backdrop.GetVisualParent()!.GetVisualParent()!;

		// The scrim: the window's colour (BackdropBrush) at 88-90 %, over the whole page.
		Color ground = ((ISolidColorBrush)Avalonia.Application.Current!.FindResource("BackdropBrush")!).Color;
		Assert.True(backdrop.Background is ISolidColorBrush { Color: var c } && c.R == ground.R && c.G == ground.G && c.B == ground.B
			&& c.A / 255.0 is >= 0.88 and <= 0.90 && backdrop.Opacity >= 1, $"{at}: the scrim is {backdrop.Background}");
		Rect cover = MonitorSheet.InWindow(backdrop, window), all = MonitorSheet.InWindow(page, window);
		Assert.True(cover.Contains(all.Deflate(0.5)), $"{at}: the scrim {cover} does not cover the page {all}");

		// 48 below the window's top, at most to 48 above its bottom, centred across the page, with its shadow.
		double unit = window.ContentScale, windowHeight = window.Bounds.Height;
		Rect box = MonitorSheet.InWindow(dialog, window);
		Assert.True(Math.Abs(box.Top - 48) <= 1, $"{at}: the pop-up starts {box.Top:0.#} below the window's top (UiScale {unit}), 48 expected");
		Assert.True(box.Bottom <= windowHeight - 48 + 1, $"{at}: the pop-up ends at {box.Bottom:0.#}, past {windowHeight - 48:0.#}");
		Assert.True(Math.Abs((box.Left - all.Left) - (all.Right - box.Right)) <= 2, $"{at}: the pop-up {box} is not centred on the page {all}");
		Assert.True(dialog.BoxShadow.Count > 0 && dialog.BoxShadow[0].Blur >= 32 && dialog.BoxShadow[0].OffsetY >= 8, $"{at}: no soft shadow");
		Assert.True(dialog.BorderThickness.Top > 0, $"{at}: no border");
		// Even sides: the content 16 in from the outer edge above, below and on the left; on the right 16 with the content's
		// own 12 for the scroll bar's lane.
		Thickness inset = dialog.BorderThickness + dialog.Padding;
		Rect inner = MonitorSheet.InWindow((Visual)dialog.Child!, window);
		double s = unit;
		Assert.True(Math.Abs(inset.Left - 16) < 0.01 && Math.Abs(inset.Top - 16) < 0.01 && Math.Abs(inset.Bottom - 16) < 0.01 && Math.Abs(inset.Right + 12 - 16) < 0.01,
			$"{at}: the pop-up's insets are {inset}");
		Assert.True(Math.Abs(inner.Left - box.Left - 16 * s) <= 1 && Math.Abs(inner.Top - box.Top - 16 * s) <= 1 && Math.Abs(box.Bottom - inner.Bottom - 16 * s) <= 1,
			$"{at}: the content {inner} in the pop-up {box}");
		Control? lane = (dialog.Child as ScrollViewer)?.Content as Control ?? dialog.Child as Control;
		lane = lane is ContentControl or UserControl ? (Control?)lane.GetVisualChildren().OfType<Control>().FirstOrDefault()?.GetVisualChildren().OfType<Control>().FirstOrDefault() ?? lane : lane;
		Assert.True(lane != null && Math.Abs(lane.Margin.Right - 12) < 0.01, $"{at}: the content's scroll bar lane is {lane?.Margin.Right}");
		// What does not fit scrolls inside the pop-up, and nothing in it is drawn past its edge.
		if (dialog.Child is Control content && content.DesiredSize.Height > dialog.Bounds.Height + 0.5)
		{
			Assert.Contains(dialog.GetVisualDescendants().OfType<ScrollViewer>(), s => s.Extent.Height > s.Viewport.Height);
		}
	}
}
