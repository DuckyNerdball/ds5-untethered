// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// What the monitor sheet (MonitorSheetTests) and the display-scaling checks (DisplayScalingTests) share: one scene with
// public-safe data, every main page in it (the Overview with one and with two controllers, Games, Controller, Light and
// each Settings tab), and the checks a picture of any page must pass: nothing drawn outside its card, the texts and
// icons of a button inside the button, the cards' share of the page's width, and (on a captured frame) nothing running
// into the window's right or bottom edge.
internal static class MonitorSheet
{
	public static readonly string[] SettingsTabs = ["general", "controllers", "audio", "haptics", "shortcuts", "mouse", "notifications"];

	public static (MainWindowViewModel Vm, FakeControllerService Fake) Scene(string code)
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings
		{
			GameListCheckedAt = DateTimeOffset.Now,
			Language = code,
			UserGames = [new Kopru.Core.Games.UserGame("Indie Game", @"C:\Games\Indie\Indie.exe")]
		})));
		vm.Setup = null;
		vm.Sticks.StopPreview();
		vm.Overview.ToggleBridgeCommand.Execute(null);
		fake.Tick();
		return (vm, fake);
	}

	// Every page, by name: opening it (and, for the second controller, setting the scene up and back).
	public static IEnumerable<string> Pages(MainWindowViewModel vm, FakeControllerService fake)
	{
		vm.Navigate(vm.Overview);
		yield return "overview-1pad";
		var second = new ControllerEntry("pad-b", 2, "DualSense Edge", true, true, 45, true, BridgeState.Running);
		fake.ControllerList.Add(ControllerLookTests.Entry("pad-a"));
		fake.ControllerList.Add(second);
		fake.RaiseStateChanged();
		vm.Overview.Picker.Refresh();
		yield return "overview-2pads";
		fake.ControllerList.Add(new ControllerEntry("pad-c", 3, "DualSense", false, true, 12, false, BridgeState.Running));
		fake.RaiseStateChanged();
		vm.Overview.Picker.Refresh();
		yield return "overview-3pads";
		fake.ControllerList.Add(new ControllerEntry("pad-d", 4, "DualSense Edge", true, true, 96, true, BridgeState.WaitingForController));
		fake.RaiseStateChanged();
		vm.Overview.Picker.Refresh();
		yield return "overview-4pads";
		fake.ControllerList.Clear();
		fake.RaiseStateChanged();
		vm.Overview.Picker.Refresh();
		vm.Navigate(vm.SupportedGames);
		yield return "games";
		vm.Navigate(vm.Controller);
		yield return "controller";
		vm.Navigate(vm.Light);
		yield return "light";
		for (int tab = 0; tab < SettingsTabs.Length; tab++)
		{
			vm.OpenSettingsAt(tab);
			yield return "settings-" + SettingsTabs[tab];
		}
	}

	public static void Settle(Window window)
	{
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			window.UpdateLayout();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Dispatcher.UIThread.RunJobs();
	}

	// The window's render scaling (the system's display scaling: 1.25 = 125 %). The headless window has no setter for it,
	// so the test sets the backing field and raises its ScalingChanged, as a real window does when it moves to another
	// screen; the frame is then rendered at the scaled pixel size.
	public static void SetRenderScaling(Window window, double scaling)
	{
		object impl = window.PlatformImpl!;
		System.Reflection.FieldInfo field = impl.GetType().GetField("<RenderScaling>k__BackingField",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
			?? throw new InvalidOperationException("The headless window has no RenderScaling field (Avalonia changed)");
		field.SetValue(impl, scaling);
		((Action<double>?)impl.GetType().GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(scaling);
	}

	// The control's box in window units (DIPs, after the content's UiScale transform).
	public static Rect InWindow(Visual c, Visual window) =>
		c.TransformToVisual(window) is { } m ? new Rect(c.Bounds.Size).TransformToAABB(m) : default;

	public static Control PageView(Window window, MainWindowViewModel vm) =>
		window.GetVisualDescendants().OfType<UserControl>().First(u => u.IsEffectivelyVisible && ReferenceEquals(u.DataContext, vm.CurrentPage));

	// Layout checks on the page shown; returns what fails, the share of the page's width its content spans, and how far down
	// the page it reaches (a share of the page's height).
	public static (List<string> Problems, double WidthUse, double HeightUse) Check(Window window, MainWindowViewModel vm)
	{
		List<string> problems = [];
		Control page = PageView(window, vm);
		Rect pageBox = InWindow(page, window);
		List<Border> cards = page.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("panel")).ToList();
		foreach (Border card in cards)
		{
			Rect cardBox = InWindow(card, window);
			foreach (Control c in card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && FitCheck.IsContent(c) && c.Bounds.Width > 0 && c.Bounds.Height > 0))
			{
				// Inside a scrolled list or another card the nearest frame decides.
				if (c.GetVisualAncestors().TakeWhile(a => a != card).Any(a => a is ScrollViewer or Popup || a is Border b && b.Classes.Contains("panel")))
				{
					continue;
				}
				Rect r = InWindow(c, window);
				if (r.Left < cardBox.Left - 0.5 || r.Top < cardBox.Top - 0.5 || r.Right > cardBox.Right + 0.5 || r.Bottom > cardBox.Bottom + 0.5)
				{
					problems.Add($"{Describe(c)} {Fmt(r)} is drawn outside its card {Fmt(cardBox)}");
				}
			}
		}
		foreach (Button button in page.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0))
		{
			if (button.GetVisualAncestors().Any(a => a is ScrollViewer))
			{
				continue;
			}
			Rect box = InWindow(button, window);
			foreach (Control inner in button.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or PathIcon or Avalonia.Controls.Shapes.Path && c.Bounds.Width > 0))
			{
				Rect r = InWindow(inner, window);
				if (r.Left < box.Left - 0.5 || r.Top < box.Top - 0.5 || r.Right > box.Right + 0.5 || r.Bottom > box.Bottom + 0.5)
				{
					problems.Add($"{Describe(inner)} {Fmt(r)} leaves its button {Fmt(box)}");
				}
			}
		}
		// The width the page's content spans (its cards, and texts, controls and drawings outside them) over the page's width.
		double use = 0, tall = 0;
		List<Rect> drawn = [.. cards.Select(c => InWindow(c, window)), .. page.GetVisualDescendants().OfType<Control>()
			.Where(c => c.IsEffectivelyVisible && (FitCheck.IsContent(c) || c is Viewbox or Image) && c.Bounds.Width > 0)
			.Select(c => InWindow(c, window))];
		if (drawn.Count > 0 && pageBox.Width > 0)
		{
			use = (drawn.Max(r => r.Right) - drawn.Min(r => r.Left)) / pageBox.Width;
			tall = (drawn.Max(r => r.Bottom) - pageBox.Top) / pageBox.Height;
		}
		return (problems, use, tall);
	}

	// Pixels of the window's right column and bottom row (right of the sidebar) that differ from the page's background:
	// something running into the window's edge.
	public static int EdgePixels(WriteableBitmap frame, double pageLeftFraction)
	{
		using ILockedFramebuffer fb = frame.Lock();
		int w = fb.Size.Width, h = fb.Size.Height;
		int[] row = new int[w];
		uint Pixel(int x, int y)
		{
			Marshal.Copy(fb.Address + y * fb.RowBytes, row, 0, w);
			return (uint)row[x];
		}
		uint background = Pixel(w - 3, 2);
		static bool Near(uint a, uint b) =>
			Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= 12 && Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= 12 && Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= 12;
		int count = 0;
		for (int y = 0; y < h; y++)
		{
			Marshal.Copy(fb.Address + y * fb.RowBytes, row, 0, w);
			if (!Near((uint)row[w - 1], background))
			{
				count++;
			}
		}
		Marshal.Copy(fb.Address + (h - 1) * fb.RowBytes, row, 0, w);
		// (From 2 px into the page: the sidebar's own hairline sits on its edge.)
		for (int x = (int)Math.Ceiling(w * pageLeftFraction) + 2; x < w; x++)
		{
			if (!Near((uint)row[x], background))
			{
				count++;
			}
		}
		return count;
	}

	// One picture of every size and language of a page: a row per language, a column per size, each frame scaled to a
	// cell 480 wide, its size and language written over it.
	public static void ContactSheet(string path, IReadOnlyList<(string Label, string File)> rows, int columns)
	{
		const int cellWidth = 480, cellHeight = 290, label = 22, gap = 12;
		int lines = (rows.Count + columns - 1) / columns;
		var size = new PixelSize(gap + columns * (cellWidth + gap), gap + lines * (cellHeight + label + gap));
		using var sheet = new RenderTargetBitmap(size);
		using (DrawingContext ctx = sheet.CreateDrawingContext())
		{
			ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x14)), new Rect(0, 0, size.Width, size.Height));
			var typeface = new Typeface("Inter");
			for (int i = 0; i < rows.Count; i++)
			{
				double x = gap + i % columns * (cellWidth + gap), y = gap + i / columns * (cellHeight + label + gap);
				var text = new FormattedText(rows[i].Label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, Brushes.Gainsboro);
				ctx.DrawText(text, new Point(x, y + 2));
				using var frame = new Bitmap(rows[i].File);
				double scale = Math.Min(cellWidth / frame.Size.Width, cellHeight / frame.Size.Height);
				ctx.DrawImage(frame, new Rect(frame.Size), new Rect(x, y + label, frame.Size.Width * scale, frame.Size.Height * scale));
			}
		}
		sheet.Save(path);
	}

	private static string Describe(Control c) => (c.Name ?? c.GetType().Name) + (c is TextBlock t && !string.IsNullOrEmpty(t.Text) ? $" \"{t.Text}\"" : "");

	private static string Fmt(Rect r) => $"({r.X:0.#},{r.Y:0.#} {r.Width:0.#}x{r.Height:0.#})";
}
