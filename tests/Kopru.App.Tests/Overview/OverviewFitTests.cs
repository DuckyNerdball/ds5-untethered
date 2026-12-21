// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The Overview fits the window at every common size and shape, in both languages, through the real scale path (the window's
// own UiScale factor): nothing scrolls or is cut off, every Quick Settings row is inside its card, consecutive controls keep
// a clear gap (more with spare height, never less than the minimum), no label or tile name is trimmed, nothing overlaps, the
// Sound part of the live card (the output's name, the volume and microphone rows and the Mixer button) is whole, and the two columns end on one line. The minimum window (960x640) is scaled down (UiScale.MinFactor), so it lays out on at
// least the design size like every other window.
public sealed class OverviewFitTests
{
	// Window sizes (screen pixels); the window turns them into a layout size by its UiScale factor.
	public static readonly (double Width, double Height)[] Sizes =
	[
		(UiScale.MinWindowWidth, UiScale.MinWindowHeight), (1100, 700), (1280, 720), (1366, 768), (1536, 864), (1600, 900), (1920, 1080), (2560, 1440), (2560, 1080), (3840, 2160), (1100, 1000), (1400, 1050),
	];

	// Clear space between consecutive control rows of the card, between the tile rows, and between the tiles and the rows.
	private const double MinRowGap = 10;
	private const double MinTileGap = 8;
	private const double MinGroupGap = 16;
	// The gaps grow with spare height up to a cap (a little over the rows' 30 / the group's 40 for rounding): with five rows
	// the card, as high as the live card, spreads them wider than it did with seven.
	private const double MaxRowGap = 32;
	private const double MaxGroupGap = 42;

	[AvaloniaFact]
	public void Overview_Fits_AtEveryWindowSize_InBothLanguages()
	{
		ForEachLanguage((window, code) =>
		{
			foreach ((double w, double h) in Sizes)
			{
				string at = $"{code} {w}x{h}";
				Layout layout = Show(window, w, h);
				Assert.Equal(UiScale.Factor(w, h), window.ContentScale, 3);
				CheckRhythm(layout, at);

				// Nothing scrolls and nothing is cut off at the bottom: the footer (the health line) is the page's last
				// row and ends inside the page area.
				Assert.DoesNotContain(layout.View.GetVisualAncestors().OfType<ScrollViewer>(), s => s.Extent.Height > s.Viewport.Height + 0.5);
				double viewHeight = layout.View.Bounds.Height;
				Assert.True(layout.FooterBottom <= viewHeight + 0.5, $"{at}: the page ends at {layout.FooterBottom:0.#}, below the visible {viewHeight:0.#}");
				Assert.True(layout.CardBottom <= viewHeight + 0.5, $"{at}: the quick settings end below the page");

				// Labels and tile names are never trimmed (device names may be: they have the full name as tooltip).
				foreach (TextBlock label in layout.Card.GetVisualDescendants().Concat(layout.Sound.GetVisualDescendants()).OfType<TextBlock>()
					.Where(t => t.IsEffectivelyVisible && (t.Classes.Contains("label") || t.Classes.Contains("tileLabel"))))
				{
					Assert.False(label.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{label.Text}\" is trimmed");
				}
				if ((w, h) is (960, 640) or (1100, 700) or (1920, 1080) or (1100, 1000))
				{
					Save(window, $"overview-fit-{w}x{h}-{code}.png");
				}
			}
		});
	}

	// Three and four controllers: the other ones get a compact row each (its slot badge first), stacked exactly as high as the selected one's card
	// (the first row starts on its top, the last ends on its bottom, so the cards below stay where they were); everything in a
	// row is whole and inside it (the name and the link state may trim, with their tooltip whole), nothing runs into anything,
	// and the page does not scroll. Every size, every shipped language and the pseudo-locale.
	[AvaloniaFact]
	public void Overview_Fits_WithThreeAndFourControllers()
	{
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in FitCheck.ShippedLanguages().Append((Language.Pseudo, Language.Pseudo.Code)))
			{
				Localizer.Chosen = language;
				foreach ((double w, double h) in Sizes)
				{
					(MainWindowViewModel vm, MainWindow window, FakeControllerService fake) = UiShotsRenderTests.OpenOverview("bt", w, h, code);
					fake.ControllerList.Add(new ControllerEntry("pad-b", 2, "DualSense Edge", true, true, 45, true, Kopru.Core.Bridge.BridgeState.Running));
					fake.ControllerList.Add(new ControllerEntry("pad-c", 3, "DualSense", false, true, 12, false, Kopru.Core.Bridge.BridgeState.Running));
					foreach (int pads in new[] { 3, 4 })
					{
						if (pads == 4)
						{
							fake.ControllerList.Add(new ControllerEntry("pad-d", 4, "DualSense Edge", true, true, 96, true, Kopru.Core.Bridge.BridgeState.WaitingForController));
						}
						fake.RaiseStateChanged();
						vm.Overview.Picker.Refresh();
						Settle(window);
						string at = $"{code} {w}x{h} {pads} controllers";
						OverviewView view = window.GetVisualDescendants().OfType<OverviewView>().Single();
						Border hero = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HeroCard");
						Rect heroBox = new(hero.TranslatePoint(default, view)!.Value, hero.Bounds.Size);
						Assert.DoesNotContain(view.GetVisualDescendants().OfType<Border>(), b => b.IsEffectivelyVisible && b.Classes.Contains("padCard"));
						List<Border> rows = [.. view.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("padRow"))
							.OrderBy(b => b.TranslatePoint(default, view)!.Value.Y)];
						Assert.True(rows.Count == pads - 1, $"{at}: {rows.Count} rows");
						Rect first = new(rows[0].TranslatePoint(default, view)!.Value, rows[0].Bounds.Size), last = new(rows[^1].TranslatePoint(default, view)!.Value, rows[^1].Bounds.Size);
						Assert.True(Math.Abs(first.Top - heroBox.Top) <= 0.5 && Math.Abs(last.Bottom - heroBox.Bottom) <= 0.5,
							$"{at}: the rows span {first.Top:0.#}..{last.Bottom:0.#}, the selected card {heroBox.Top:0.#}..{heroBox.Bottom:0.#}");
						foreach (Border row in rows)
						{
							// The drawing shows in a row of 460 and more (hidden below: the slot badge tells them apart).
							Viewbox art = row.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Classes.Contains("padRowArt"));
							Assert.True(art.IsVisible == (row.Bounds.Width > 460), $"{at}: the drawing {(art.IsVisible ? "shows" : "is hidden")} in a row {row.Bounds.Width:0.#} wide");
							Thickness pad = row.Padding + row.BorderThickness;
							List<Rect> boxes = [];
							foreach (Control c in row.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Button or ComboBox or Viewbox && c.Bounds.Width > 0
								&& !c.GetVisualAncestors().TakeWhile(x => x != row).Any(x => x is Button or ComboBox)))
							{
								Rect r = new(c.TranslatePoint(default, row)!.Value, c.Bounds.Size);
								Assert.True(r.Left >= pad.Left - 0.5 && r.Top >= pad.Top - 0.5 && r.Right <= row.Bounds.Width - pad.Right + 0.5
									&& r.Bottom <= row.Bounds.Height - pad.Bottom + 0.5, $"{at}: {c.GetType().Name} \"{(c as TextBlock)?.Text}\" leaves its row ({r} in {row.Bounds.Size})");
								if (c is TextBlock t)
								{
									Assert.True(ToolTip.GetTip(t) != null || !t.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{t.Text}\" is cut");
									Assert.True(t.Bounds.Width >= 48 || !t.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{t.Text}\" is trimmed to {t.Bounds.Width:0.#}");
									boxes.Add(r);
								}
								else if (c is Button or ComboBox or Viewbox)
								{
									boxes.Add(r);
								}
							}
							// The picker shows its profile's name whole.
							foreach (TextBlock t in row.GetVisualDescendants().OfType<ComboBox>().SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).Where(t => t.IsEffectivelyVisible))
							{
								Assert.False(t.TextLayout.TextLines.Any(l => l.HasCollapsed) || t.DesiredSize.Width > t.Bounds.Width + 0.5, $"{at}: the picker cuts \"{t.Text}\"");
							}
							for (int i = 0; i < boxes.Count; i++)
							{
								for (int j = i + 1; j < boxes.Count; j++)
								{
									Rect o = boxes[i].Intersect(boxes[j]);
									Assert.False(o.Width > 0.5 && o.Height > 0.5, $"{at}: {boxes[i]} runs into {boxes[j]}");
								}
							}
						}
						Assert.DoesNotContain(view.GetVisualAncestors().OfType<ScrollViewer>(), s => s.Extent.Height > s.Viewport.Height + 0.5);
					}
					window.Close();
					fake.Dispose();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	private static void Settle(Window window)
	{
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			window.UpdateLayout();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
	}

	// The controller type states: what the game sees (DualSense), DualShock 4 with a change held back for the running game
	// ("Şimdi Uygula" in the hero and the sidebar), Low Power (its note under the card's title, the Speaker tile off with
	// the reason), and headphones in the controller (the sound output picker shows beside the microphone's).
	// Every size and both languages fit like the default state; the hero's and the sidebar's pad lines are whole
	// and inside their cards. With KOPRU_FIT_RENDER_DIR set: overview-{state}-{w}x{h}-{lang}.png at 1100x700 and 1920x1080.
	[AvaloniaFact]
	public void Overview_Fits_InEveryControllerTypeState()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_FIT_RENDER_DIR") is { Length: > 0 } d ? d : null;
		foreach (string state in new[] { "dualsense", "ds4-pending", "lowpower", "headphones" })
		{
			ForEachLanguage((window, code, fake) =>
			{
				var vm = (MainWindowViewModel)window.DataContext!;
				Apply(vm, fake, state);
				foreach ((double w, double h) in Sizes)
				{
					string at = $"{state} {code} {w}x{h}";
					Layout layout = Show(window, w, h);
					CheckRhythm(layout, at);
					double viewHeight = layout.View.Bounds.Height;
					Assert.True(layout.FooterBottom <= viewHeight + 0.5, $"{at}: the page ends at {layout.FooterBottom:0.#}, below the visible {viewHeight:0.#}");
					foreach (TextBlock label in layout.Card.GetVisualDescendants().Concat(layout.Sound.GetVisualDescendants()).OfType<TextBlock>()
						.Where(t => t.IsEffectivelyVisible && (t.Classes.Contains("label") || t.Classes.Contains("tileLabel") || t.Classes.Contains("tileState"))))
					{
						Assert.False(label.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{label.Text}\" is trimmed");
					}
					CheckPadLines(window, layout, state, at);
					if (dir != null && (w, h) is (1100, 700) or (1920, 1080))
					{
						Directory.CreateDirectory(dir);
						using var frame = window.CaptureRenderedFrame();
						frame!.Save(Path.Combine(dir, $"overview-{state}-{w}x{h}-{code}.png"));
					}
				}
			});
		}
	}

	private static void Apply(MainWindowViewModel vm, FakeControllerService fake, string state)
	{
		switch (state)
		{
			case "ds4-pending":
				// DualShock 4 as the default type (swapped with no game running), then the game back and its own Xbox 360
				// choice held back while it runs.
				fake.Watcher.Exit("Cyberpunk2077.exe");
				fake.Games.Tick();
				fake.Games.SetForcedPadType(Kopru.Core.Virtual.VirtualPadType.DualShock4);
				// A listed game: Automatic would give it DualSense; DualShock 4 as its choice when it starts.
				fake.Games.SetPadType("Cyberpunk 2077", Kopru.Core.Virtual.VirtualPadType.DualShock4);
				fake.Watcher.Exe = "Cyberpunk2077.exe";
				fake.Games.Tick();
				fake.Games.SetPadType(fake.Games.ActiveGame!.Key, Kopru.Core.Virtual.VirtualPadType.Xbox360);
				Assert.True(vm.Settings.HasPendingPadType);
				Assert.Equal(Kopru.Core.Virtual.VirtualPadType.DualShock4, vm.Settings.CurrentPadType);
				break;
			case "lowpower":
				vm.Settings.LowPowerOn = true;
				break;
			case "headphones":
				fake.HeadphonesPlugged = true;
				break;
		}
		fake.RaiseStateChanged();
		Settle();
	}

	private static void CheckPadLines(MainWindow window, Layout layout, string state, string at)
	{
		// The hero: "Oyun Şunu Görüyor: ..." whole, inside its card; with a held-back type the apply button too.
		TextBlock hero = layout.View.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "HeroPadStatus");
		Assert.True(hero.IsEffectivelyVisible, $"{at}: no pad status in the hero");
		Assert.False(hero.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{hero.Text}\" is trimmed");
		Border heroCard = hero.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("panel"));
		Button apply = layout.View.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "HeroApplyPadType");
		Assert.Equal(state == "ds4-pending", apply.IsEffectivelyVisible);
		// Every line of the hero is whole (the game name, the pad lines, the held-back type).
		foreach (TextBlock line in heroCard.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible && !string.IsNullOrEmpty(b.Text)))
		{
			Assert.False(line.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{line.Text}\" is cut in the hero");
		}
		foreach (Control c in new Control[] { hero, apply }.Where(c => c.IsEffectivelyVisible))
		{
			Rect r = Rect(c, heroCard);
			Assert.True(r.Top >= -0.5 && r.Bottom <= heroCard.Bounds.Height + 0.5 && r.Right <= heroCard.Bounds.Width + 0.5, $"{at}: {c.Name} leaves the hero ({r})");
		}
		// The controller drawing is large (a fixed 160 px column, about 1.35 times its old share) and the game's name above
		// the pad line stays readable: at most two lines, never cut in the hero. In a short window the drawing is 76 high, in
		// its aspect, centred in its column; the pad lines may then take the texts' full width (fewer lines keep the
		// controllers' row low), so the column is at least the drawing's width rather than the full 160.
		Viewbox art = layout.View.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Name == "HeroArt");
		if (layout.View.Bounds.Height < OverviewView.ShortHeight)
		{
			Assert.Equal(76, art.Bounds.Height, 0.5);
			Assert.Equal(76 * 204.0 / 136, art.Bounds.Width, 0.5);
			Control texts = art.GetVisualParent()!.GetVisualChildren().OfType<Control>().First(c => c != art && c.IsEffectivelyVisible);
			double column = texts.Bounds.Left - 12;
			Assert.True(column >= art.Bounds.Width - 0.5, $"{at}: the drawing's column is {column:0.#} wide");
			Assert.InRange(art.Bounds.Left + art.Bounds.Width / 2, column / 2 - 0.5, column / 2 + 0.5);
		}
		else
		{
			Assert.True(art.Bounds.Width >= 155, $"{at}: the drawing is {art.Bounds.Width:0.#} wide");
		}
		Assert.True(Rect(art, heroCard).Bottom <= heroCard.Bounds.Height + 0.5, $"{at}: the drawing leaves the hero");
		// The sidebar card: the same line, whole.
		TextBlock side = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PadStatus");
		Assert.True(side.IsEffectivelyVisible);
		Assert.False(side.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: sidebar \"{side.Text}\" is trimmed");
		Border sideCard = side.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("panel"));
		// (In window pixels: the content is scaled by UiScale.)
		double sideBottom = sideCard.TranslatePoint(new Point(0, sideCard.Bounds.Height), window)!.Value.Y;
		Assert.True(sideBottom <= window.Bounds.Height + 0.5, $"{at}: the sidebar card ends at {sideBottom:0.#}, below the window ({window.Bounds.Height:0.#})");
		// Its last line stays inside the card.
		Assert.True(Rect(side, sideCard).Bottom <= sideCard.Bounds.Height + 0.5, $"{at}: the sidebar pad line leaves its card");
		// The quick "Kumanda Türü" picker shows its choice whole ("Otomatik (Oyuna Göre)" is the longest).
		ComboBox picker = layout.Card.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "QuickPadTypePicker");
		foreach (TextBlock t in picker.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
		{
			Assert.False(t.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: the controller type picker cuts \"{t.Text}\" ({t.Bounds.Width:0.#} for {t.DesiredSize.Width:0.#}, picker {picker.Bounds.Width:0.#}, font {t.FontSize})");
		}
		// Sound: the level rows, the Mixer button and the device pickers in the live card's Sound part in every state (CheckRhythm
		// checks the part itself), never in the quick settings card.
		foreach (string name in new[] { "QuickVolumeRow", "QuickControllerRow", "QuickMicRow", "MixerButton", "QuickOutputPicker", "QuickInputPicker" })
		{
			Assert.True(layout.Sound.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name).IsEffectivelyVisible, $"{at}: {name} is hidden");
		}
		Assert.DoesNotContain(layout.Card.GetVisualDescendants().OfType<ComboBox>(), c => c.Name is "QuickOutputPicker" or "QuickInputPicker");
		// Low Power: its note under the card's title, whole.
		TextBlock note = layout.Card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "LowPowerOffNote");
		Assert.Equal(state == "lowpower", note.IsEffectivelyVisible);
		if (note.IsEffectivelyVisible)
		{
			Assert.False(note.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{note.Text}\" is trimmed");
		}
	}

	// The live card in its three looks (a good link at rest, triggers, haptics and the microphone moving, a weak link with
	// spikes and the advice line): every size and both languages fit like the default state, the card (its Sound part at the
	// bottom) ends on the quick settings' line, and its texts, gauge and chart are whole and inside the card.
	[AvaloniaFact]
	public void LiveCard_Fits_InEveryState()
	{
		foreach (string state in LiveCardRenderTests.States)
		{
			ForEachLanguage((window, code, fake) =>
			{
				var vm = (MainWindowViewModel)window.DataContext!;
				LiveCardRenderTests.Apply(vm, fake, state);
				Settle();
				foreach ((double w, double h) in Sizes)
				{
					string at = $"live {state} {code} {w}x{h}";
					Layout layout = Show(window, w, h);
					CheckRhythm(layout, at);
					Assert.True(layout.FooterBottom <= layout.View.Bounds.Height + 0.5, $"{at}: the page ends at {layout.FooterBottom:0.#}, below the window ({layout.View.Bounds.Height:0.#})");
					Border live = layout.View.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("panel") && b.Classes.Contains("fill") && !b.Classes.Contains("quickCard"));
					Thickness pad = live.Padding;
					foreach (TextBlock text in live.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible && !string.IsNullOrEmpty(b.Text)))
					{
						// (A sound device name may be trimmed in its closed picker, the input rate after the delay's caption too: their
						// tooltips have them whole.)
						bool deviceName = text.GetVisualAncestors().OfType<ComboBox>().Any(c => c.Classes.Contains("quickDevice"));
						Assert.False(!deviceName && text.Name != "LiveRate" && text.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{text.Text}\" is cut");
						Rect r = Rect(text, live);
						Assert.True(r.Bottom <= live.Bounds.Height - pad.Bottom + 0.5 && r.Right <= live.Bounds.Width - pad.Right + 0.5, $"{at}: \"{text.Text}\" leaves the live card");
					}
					foreach (Control drawing in live.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is Kopru.App.Controls.Sparkline
						or Kopru.App.Controls.QualityGauge))
					{
						Rect r = Rect(drawing, live);
						Assert.True(r.Height >= 30 && r.Bottom <= live.Bounds.Height - pad.Bottom + 0.5 && r.Right <= live.Bounds.Width - pad.Right + 0.5,
							$"{at}: {drawing.GetType().Name} {drawing.Name} at {r}");
					}
					// The footer line ("Last 60 s") ends on the live part's bottom (right over the Sound part); in a short window there
					// is none (the chart's tooltip says it) and the chart ends there. The input rate is on the delay's caption line in
					// every window, the plot at least 40 px high (screen pixels).
					bool shortWindow = layout.View.Bounds.Height < OverviewView.ShortHeight;
					TextBlock? footerNote = live.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(b => b.IsEffectivelyVisible && b.Name == "ChartNote");
					Assert.Equal(!shortWindow, footerNote != null);
					Control last = (Control?)footerNote ?? live.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "ChartPanel");
					Control rate = live.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LiveRate");
					Assert.True(rate.GetVisualAncestors().Any(a => a.Name == "DelayLine"), $"{at}: the input rate is not on the delay's line");
					double factor = Math.Min(1, UiScale.Factor(TopLevel.GetTopLevel(layout.View)!.ClientSize.Width, TopLevel.GetTopLevel(layout.View)!.ClientSize.Height));
					Control plot = live.GetVisualDescendants().OfType<Kopru.App.Controls.Sparkline>().Single();
					Assert.True(plot.Bounds.Height * factor >= 40 - 0.5, $"{at}: the plot is {plot.Bounds.Height * factor:0.#} px high");
					Border soundPart = live.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SoundSection");
					double noteBottom = Rect(last, live).Bottom, contentBottom = Rect(soundPart, live).Top - soundPart.Margin.Top;
					Assert.True(noteBottom >= contentBottom - 1 && noteBottom <= contentBottom + 0.5, $"{at}: {last.Name} ends at {noteBottom:0.#}, the content at {contentBottom:0.#}");
					// The card starts with the delay headline, no title over it. A weak link: the notice on top of the card, whole,
					// above the headline.
					Assert.DoesNotContain(live.GetVisualDescendants().OfType<TextBlock>(), b => b.IsEffectivelyVisible && b.Classes.Contains("h2"));
					Control headline = live.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LiveHeadline");
					TextBlock advice = live.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "LinkAdvice");
					Assert.Equal(state == "weak", advice.IsEffectivelyVisible);
					if (advice.IsEffectivelyVisible)
					{
						Assert.False(advice.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: the link notice is cut");
						Rect r = Rect(advice, live);
						Assert.True(r.Top >= pad.Top - 0.5 && r.Right <= live.Bounds.Width - pad.Right + 0.5, $"{at}: the link notice leaves the card ({r})");
						Assert.True(r.Bottom < Rect(headline, live).Top, $"{at}: the link notice runs into the delay headline");
					}
					else
					{
						Assert.InRange(Rect(headline, live).Top, pad.Top + live.BorderThickness.Top + 2.5, pad.Top + live.BorderThickness.Top + 12.5);
					}
				}
			});
		}
	}

	// The haptics, trigger strength and light sliders take the segmented controls' place: as wide as the controller type and
	// profile pickers (and the mic button's steps) and ending on the same right edge, the value text whole beside the slider with a fixed width (the slider
	// does not move when the value changes), in every shipped language and the pseudo-locale, at every window size.
	[AvaloniaFact]
	public void QuickSliders_LineUpWithTheOtherControls_InEveryLanguage()
	{
		Language? before = Localizer.Chosen;
		try
		{
			foreach (Language language in Localizer.Available.Append(Language.Pseudo))
			{
				Localizer.Chosen = language;
				var fake = new FakeControllerService(animate: false);
				var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })));
				var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
				window.Show();
				vm.SelectedNav = vm.NavItems[0];
				try
				{
					foreach ((double w, double h) in Sizes)
					{
						string at = $"{language.Code} {w}x{h}";
						Layout layout = Show(window, w, h);
						Grid[] sliders = layout.Card.GetVisualDescendants().OfType<Grid>().Where(IsQuickSlider).ToArray();
						Assert.Equal(["QuickHapticsSlider", "QuickTriggerSlider", "QuickLightSlider"], sliders.Select(s => s.Name));
						// The System Volume slider is the live card's Sound part's, whole in every language (its own column, not this one).
						CheckSoundCard(layout, at);
						ComboBox profile = layout.Card.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource == vm.Overview.Profiles);
						ComboBox padType = layout.Card.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "QuickPadTypePicker");
						Rect profileBox = Rect(profile, layout.Card);
						Assert.InRange(Rect(padType, layout.Card).Right, profileBox.Right - 0.5, profileBox.Right + 0.5);
						Assert.InRange(Rect(padType, layout.Card).Left, profileBox.Left - 0.5, profileBox.Left + 0.5);
						foreach (Grid box in sliders)
						{
							Rect r = Rect(box, layout.Card);
							Assert.InRange(r.Right, profileBox.Right - 0.5, profileBox.Right + 0.5);
							Assert.InRange(r.Left, profileBox.Left - 0.5, profileBox.Left + 0.5);
							Slider slider = box.Children.OfType<Slider>().Single();
							TextBlock value = box.Children.OfType<TextBlock>().Single();
							Assert.True(slider.Bounds.Width >= 120, $"{at}: {box.Name} slider is {slider.Bounds.Width:0.#} wide");
							Assert.False(value.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{value.Text}\" is cut");
							Assert.True(value.DesiredSize.Width <= value.Bounds.Width + 0.5, $"{at}: \"{value.Text}\" needs {value.DesiredSize.Width:0.#}");
						}
						// The widest value: the slider keeps its width.
						double sliderWidth = sliders[0].Children.OfType<Slider>().Single().Bounds.Width;
						// The three look alike: the same track width and value column.
						Assert.All(sliders, b => Assert.Equal(sliderWidth, b.Children.OfType<Slider>().Single().Bounds.Width, 1));
						vm.Settings.GameHapticsLevel = 300;
						Settle();
						TextBlock widest = sliders[0].Children.OfType<TextBlock>().Single();
						Assert.False(widest.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{widest.Text}\" is cut");
						vm.Settings.GameHapticsLevel = 0;
						Settle();
						Assert.Equal(sliderWidth, sliders[0].Children.OfType<Slider>().Single().Bounds.Width, 1);
						vm.Settings.GameHapticsLevel = 150;
						Settle();
					}
				}
				finally
				{
					window.Close();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// Spare height goes into the gaps, up to the cap. The left column (the hero and the live card with its Sound part) is the
	// taller one even at the design size, so the quick settings already have spare height there: their rows spread well over
	// the minimum, a tall window never packs them closer, and neither goes over the cap.
	[AvaloniaFact]
	public void SpareHeight_WidensTheGaps_UpToTheCap()
	{
		ForEachLanguage((window, code) =>
		{
			double design = Show(window, 1100, 700).RowGaps.Min();
			double tall = Show(window, 1100, 1000).RowGaps.Min();
			Assert.True(design > MinRowGap + 2, $"{code}: {design:0.#} at 1100x700");
			Assert.True(tall >= design - 0.5, $"{code}: {design:0.#} at 1100x700, {tall:0.#} at 1100x1000");
			Assert.True(design <= MaxRowGap && tall <= MaxRowGap, $"{code}: {design:0.#}, {tall:0.#}");
		});
	}

	// With KOPRU_RENDER_SCREENS=1: the frame to docs/screens.
	private static void Save(MainWindow window, string name)
	{
		using var frame = window.CaptureRenderedFrame();
		Assert.NotNull(frame);
		if (Environment.GetEnvironmentVariable("KOPRU_RENDER_SCREENS") != "1")
		{
			return;
		}
		DirectoryInfo? dir = new(AppContext.BaseDirectory);
		while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "screens")))
		{
			dir = dir.Parent;
		}
		if (dir != null)
		{
			frame!.Save(Path.Combine(dir.FullName, "docs", "screens", name));
		}
	}

	private static void CheckRhythm(Layout layout, string at)
	{
		// Every control of the card is inside the card's content area.
		Thickness pad = layout.Card.Padding;
		foreach (Control c in layout.Controls.Concat(layout.Tiles))
		{
			Rect r = Rect(c, layout.Card);
			Assert.True(r.Top >= pad.Top - 0.5 && r.Bottom <= layout.Card.Bounds.Height - pad.Bottom + 0.5, $"{at}: {c.GetType().Name} {c.Name} is outside the card ({r})");
			Assert.True(r.Left >= pad.Left - 0.5 && r.Right <= layout.Card.Bounds.Width - pad.Right + 0.5, $"{at}: {c.GetType().Name} {c.Name} is outside the card ({r})");
		}
		// Tile rows: a steady small gap.
		foreach (double gap in Gaps(layout.Tiles, layout.Card))
		{
			Assert.InRange(gap, MinTileGap, MinTileGap + 0.5);
		}
		// Control rows (controller type, haptics, trigger strength, light, profile): never closer than the minimum, never sparse.
		Assert.Equal(5, layout.RowGaps.Length + 1);
		string all = string.Join(", ", layout.RowGaps.Select(x => x.ToString("0.#")));
		foreach (double gap in layout.RowGaps)
		{
			Assert.True(gap >= MinRowGap - 0.5 && gap <= MaxRowGap, $"{at}: gaps {all}");
		}
		// The group: the tiles to the controller type, at least as large as the rows' gaps.
		double tilesToRows = Rect(layout.Controls[0], layout.Card).Top - layout.Tiles.Max(t => Rect(t, layout.Card).Bottom);
		Assert.True(tilesToRows >= MinGroupGap - 0.5 && tilesToRows <= MaxGroupGap, $"{at}: group gap {tilesToRows:0.#}");
		Assert.True(tilesToRows >= layout.RowGaps.Max() - 0.5, $"{at}: group gap {tilesToRows:0.#} vs row gaps {all}");
		// Label (with its note under it, if any) and control of a row never overlap.
		foreach (Grid row in layout.Card.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("quickRow") && g.IsEffectivelyVisible))
		{
			TextBlock label = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("label"));
			Control control = row.Children.OfType<Control>().Single(c => c is ComboBox or ListBox || IsQuickSlider(c));
			Assert.True(Rect(label, row).Right <= Rect(control, row).Left, $"{at}: \"{label.Text}\" runs into its control");
		}
		CheckSoundCard(layout, at);
		// Both columns end on one line (the live card with its Sound part, and the quick settings), and the footer starts under the cards.
		Assert.InRange(layout.LeftBottom, layout.CardBottom - 1, layout.CardBottom + 1);
		Assert.True(layout.FooterTop >= layout.CardBottom, $"{at}: the footer overlaps the cards");
	}

	// The Sound part at the live card's bottom, under a hairline, edge to edge with the live content: the volume, controller
	// speaker and microphone rows 34 px apart (28 px mute icons, three different ones; 24 px - / + steps; all in screen pixels
	// in a window scaled below 1, the rows then at least 32 apart; the sliders on one x
	// and width, whole values), the Mixer button 36 wide over the rows' height on the right edge, then the output and microphone pickers side by side across the part (the
	// two 1:1, each with its device's icon and name). The same visible space around the hairline (a Latin footer's baseline
	// above, the rows' top below), the mic line under the pickers (the mic button's mode and the mic light), the card's bottom padding under it; every part inside.
	private static void CheckSoundCard(Layout layout, string at)
	{
		Border live = layout.Live, sound = layout.Sound;
		Thickness livePad = live.Padding + live.BorderThickness;
		Rect section = Rect(sound, live);
		Assert.InRange(section.Left, livePad.Left - 0.5, livePad.Left + 0.5);
		Assert.InRange(section.Right, live.Bounds.Width - livePad.Right - 0.5, live.Bounds.Width - livePad.Right + 0.5);
		Assert.InRange(section.Bottom + sound.Margin.Bottom, live.Bounds.Height - livePad.Bottom - 0.5, live.Bounds.Height - livePad.Bottom + 0.5);
		// Its top hairline: one DIP, or two device pixels where one DIP would be faint (MainWindow.HairlineWidth).
		var window = (MainWindow)TopLevel.GetTopLevel(live)!;
		Assert.Equal(MainWindow.HairlineWidth(window.ContentScale, window.RenderScaling), sound.BorderThickness.Top, 6);
		Assert.True(sound.Margin.Top >= 8, $"{at}: the hairline is {sound.Margin.Top:0.#} under the live numbers");
		Thickness pad = sound.Padding + sound.BorderThickness;
		double left = pad.Left, right = sound.Bounds.Width - pad.Right, bottom = sound.Bounds.Height - pad.Bottom;
		T Named<T>(string name) where T : Control => sound.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
		Grid row = Named<Grid>("QuickVolumeRow"), padRow = Named<Grid>("QuickControllerRow"), micRow = Named<Grid>("QuickMicRow");
		Button mixer = Named<Button>("MixerButton");
		ComboBox output = Named<ComboBox>("QuickOutputPicker"), input = Named<ComboBox>("QuickInputPicker");
		Rect rowBox = Rect(row, sound), micBox = Rect(micRow, sound), mixerBox = Rect(mixer, sound), outputBox = Rect(output, sound), inputBox = Rect(input, sound);
		foreach (Control c in new Control[] { row, padRow, micRow, mixer, output, input })
		{
			Rect r = Rect(c, sound);
			// (The right picker may end a pixel off by rounding the two star columns.)
			double slack = c == input ? 1 : 0.5;
			Assert.True(r.Top >= pad.Top - 0.5 && r.Bottom <= bottom + 0.5 && r.Left >= left - 0.5 && r.Right <= right + slack, $"{at}: {c.Name} is outside the Sound part ({r})");
		}
		Assert.DoesNotContain(sound.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "SoundDevice");
		// The rows: 28 tall, 34 apart, both left on the part's edge and ending at the Mixer button's gap.
		// (In screen pixels: a window scaled below 1 keeps the icons 28 and the rows at least 32 apart, 34 at full size.)
		double scale = Math.Min(1, UiScale.Factor(TopLevel.GetTopLevel(layout.View)!.ClientSize.Width, TopLevel.GetTopLevel(layout.View)!.ClientSize.Height));
		double icon = Math.Ceiling(28 / scale), pitch = Math.Max(34, Math.Ceiling(32 / scale)), step = Math.Ceiling(24 / scale);
		Assert.True(icon * scale >= 28 - 0.01 && pitch * scale >= 32 - 0.01 && step * scale >= 24 - 0.01);
		Assert.Equal(icon, rowBox.Height, 0.5);
		Assert.Equal(icon, micBox.Height, 0.5);
		Rect padBox = Rect(padRow, sound);
		Assert.Equal(icon, padBox.Height, 0.5);
		Assert.Equal(pitch, padBox.Top - rowBox.Top, 0.5);
		Assert.Equal(pitch, micBox.Top - padBox.Top, 0.5);
		Assert.Equal(rowBox.Right, padBox.Right, 0.5);
		Assert.InRange(padBox.Left, left - 0.5, left + 0.5);
		Assert.InRange(rowBox.Left, left - 0.5, left + 0.5);
		Assert.Equal(rowBox.Right, micBox.Right, 0.5);
		Assert.Equal(36, mixerBox.Width, 0.5);
		Assert.InRange(mixerBox.Right, right - 0.5, right + 0.5);
		Assert.Equal(rowBox.Top, mixerBox.Top, 0.5);
		Assert.Equal(micBox.Bottom, mixerBox.Bottom, 0.5);
		Assert.True(mixerBox.Left - rowBox.Right >= 8 - 0.5, $"{at}: the rows run into the Mixer button");
		Slider[] sliders = [.. new[] { row, padRow, micRow }.Select(g => g.Children.OfType<Slider>().Single())];
		foreach (Slider other in sliders.Skip(1))
		{
			Assert.Equal(Rect(sliders[0], sound).Left, Rect(other, sound).Left, 0.5);
			Assert.Equal(sliders[0].Bounds.Width, other.Bounds.Width, 0.5);
		}
		Assert.True(sliders[0].Bounds.Width >= MinLevelSlider, $"{at}: the level sliders are {sliders[0].Bounds.Width:0.#} wide");
		// Three different icons, so the two speakers can't be confused: the speaker (Windows' output), the gamepad (the
		// controller's own speaker), the microphone.
		Geometry[] icons = [.. new[] { row, padRow, micRow }.Select(g => g.Children.OfType<Button>().Single(b => b is not RepeatButton)
			.GetVisualDescendants().OfType<Kopru.App.Controls.IconSlot>().Single(i => i.IsEffectivelyVisible).Data!)];
		Assert.Equal(3, icons.Distinct(ReferenceEqualityComparer.Instance).Count());
		foreach (Grid g in new[] { row, padRow, micRow })
		{
			Button mute = g.Children.OfType<Button>().Single(b => b is not RepeatButton);
			Assert.Equal(new Size(icon, icon), mute.Bounds.Size);
			RepeatButton[] steps = [.. g.Children.OfType<RepeatButton>()];
			Assert.Equal(2, steps.Length);
			Assert.All(steps, b => Assert.Equal(new Size(step, step), b.Bounds.Size));
			// - left of the slider, + right of it, the value last (the microphone's: its level or Off); nothing overlaps.
			TextBlock value = g.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("value") && t.IsEffectivelyVisible);
			Control[] order = [mute, steps[0], g.Children.OfType<Slider>().Single(), steps[1], value];
			for (int k = 1; k < order.Length; k++)
			{
				Assert.True(Rect(order[k - 1], sound).Right <= Rect(order[k], sound).Left + 0.5, $"{at}: {g.Name} item {k} overlaps the one before");
			}
			Assert.False(value.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{value.Text}\" is cut");
			Assert.True(value.DesiredSize.Width <= value.Bounds.Width + 0.5, $"{at}: \"{value.Text}\" needs {value.DesiredSize.Width:0.#}");
		}
		// The pickers under the rows, side by side across the whole part (under the Mixer button too), control height, 8 (screen px) under
		// the rows, 1:1 at every width, each with its device's icon and name (trimmed, never hidden).
		double control = (double)Application.Current!.FindResource("ControlHeight")!;
		Assert.Equal(control, outputBox.Height, 0.5);
		Assert.Equal(control, inputBox.Height, 0.5);
		Assert.Equal(outputBox.Top, inputBox.Top, 0.5);
		Assert.Equal(Math.Ceiling(8 / scale), outputBox.Top - micBox.Bottom, 0.5);
		Assert.True(outputBox.Top - Math.Max(micBox.Bottom, mixerBox.Bottom) >= 8 / scale - 0.5, $"{at}: the pickers are {outputBox.Top - mixerBox.Bottom:0.#} under the Mixer button");
		Assert.InRange(outputBox.Left, left - 0.5, left + 0.5);
		Assert.InRange(inputBox.Right, right - 1, right + 1);
		// The mic line: under the pickers, flush with their outer edges (the mode switch takes the width, the mic light a square
		// toggle on the right); everything in it whole and inside the Sound part.
		Grid micLine = Named<Grid>("SoundMicLine");
		Rect lineBox = Rect(micLine, sound), lightBox = Rect(Named<ToggleButton>("QuickMicLedSwitch"), sound);
		Assert.True(micLine.IsEffectivelyVisible, $"{at}: no mic line");
		Assert.InRange(lineBox.Left, outputBox.Left - 0.5, outputBox.Left + 0.5);
		Assert.InRange(lineBox.Right, inputBox.Right - 1, inputBox.Right + 1);
		Assert.InRange(lightBox.Right, inputBox.Right - 1, inputBox.Right + 1);
		Assert.True(lineBox.Top >= inputBox.Bottom + 4, $"{at}: the mic line touches the pickers");
		foreach (Control c in micLine.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0))
		{
			Rect r = Rect(c, sound);
			Assert.True(r.Left >= left - 0.5 && r.Right <= right + 1 && r.Bottom <= bottom + 0.5, $"{at}: {c.GetType().Name} {c.Name} of the mic line is outside the Sound part ({r})");
			if (c is TextBlock t)
			{
				Assert.False(t.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{t.Text}\" in the mic line is cut");
			}
		}
		Assert.True(outputBox.Right < inputBox.Left, $"{at}: the sound pickers overlap");
		Assert.True(output.IsEnabled == input.IsEnabled);
		Assert.InRange(output.Bounds.Width - input.Bounds.Width, -1, 1);
		foreach ((ComboBox picker, Geometry glyph) in new[] { (output, Kopru.App.Controls.IconPaths.Speaker), (input, Kopru.App.Controls.IconPaths.Microphone) })
		{
			Grid box = picker.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("deviceBox"));
			Kopru.App.Controls.IconSlot slot = box.Children.OfType<Kopru.App.Controls.IconSlot>().Single();
			TextBlock name = box.Children.OfType<TextBlock>().Single();
			Assert.True(slot.IsEffectivelyVisible && ReferenceEquals(slot.Data, glyph), $"{at}: {picker.Name} lacks its device icon");
			// 8 in from the picker's edge, 6 from the icon to the name; the controller's own device just "Controller".
			Assert.Equal(8, Rect(slot, picker).Left, 0.5);
			Assert.Equal(6, Rect(name, picker).Left - Rect(slot, picker).Right, 0.5);
			Assert.Equal(((ViewModels.AudioDeviceItem)picker.SelectedItem!).QuickName, name.Text);
			Assert.True(name.IsEffectivelyVisible && !string.IsNullOrEmpty(name.Text) && (name.Bounds.Width >= MinPickerName || !name.TextLayout.TextLines.Any(l => l.HasCollapsed)), $"{at}: {picker.Name} shows {name.Bounds.Width:0.#} of its name");
		}
		// The same visible space around the hairline: from a Latin footer's baseline to the line, from the line to the first
		// row's top; a CJK footer only keeps clear of it.
		TextBlock? footer = live.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(b => b.IsEffectivelyVisible && b.Name == "ChartNote");
		double below = rowBox.Top - sound.BorderThickness.Top;
		Assert.True(below >= 12 - 0.5, $"{at}: the level rows are {below:0.#} under the hairline");
		if (footer != null && footer.Text!.Any(c => c >= '\u2E80'))
		{
			Assert.True(section.Top - Rect(footer, live).Bottom >= 8, $"{at}: the footer runs into the hairline");
		}
		else if (footer != null)
		{
			double above = section.Top - (Rect(footer, live).Top + footer.TextLayout.Baseline);
			Assert.True(Math.Abs(above - below) <= 2, $"{at}: {above:0.#} from the footer's baseline to the hairline, {below:0.#} from it to the rows");
		}
		// The mic line is the part's last line: the card's bottom padding under it.
		double under = live.Bounds.Height - live.BorderThickness.Bottom - Rect(micLine, live).Bottom;
		Assert.Equal(live.Padding.Bottom, under, 0.5);
	}

	// The narrowest level slider (layout units): at 960x640 the part is ~279 wide.
	private const double MinLevelSlider = 88;

	// The least room for a device name in a closed picker that trims it (layout units): about nine characters before the ellipsis.
	private const double MinPickerName = 60;

	// A strength slider row's control: the slider with its value beside it.
	private static bool IsQuickSlider(Control c) => c is Grid g && g.Classes.Contains("quickSlider");

	private sealed record Layout(OverviewView View, Border Card, Border Live, Border Sound, Control[] Tiles, Control[] Controls, double[] RowGaps, double CardBottom,
		double LeftBottom, double FooterTop, double FooterBottom);

	private static Layout Show(MainWindow window, double w, double h)
	{
		window.Width = w;
		window.Height = h;
		Settle();
		OverviewView view = window.GetVisualDescendants().OfType<OverviewView>().Single();
		Border card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("quickCard"));
		Border live = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("panel") && b.Classes.Contains("fill") && !b.Classes.Contains("quickCard"));
		Border sound = live.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SoundSection");
		Grid tileGrid = card.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("tiles"));
		Control[] tiles = tileGrid.GetVisualDescendants().OfType<ToggleButton>().Where(t => t.IsEffectivelyVisible).Cast<Control>().ToArray();
		// The card's controls, top to bottom.
		Control[] controls = card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && (c is ComboBox || (c is ListBox && c.Parent is Grid) || IsQuickSlider(c)))
			.OrderBy(c => Rect(c, card).Top).ToArray();
		Control[][] rows = controls.GroupBy(c => Math.Round(Rect(c, card).Top)).Select(g => g.ToArray()).ToArray();
		double[] gaps = rows.Zip(rows.Skip(1), (a, b) => b.Min(c => Rect(c, card).Top) - a.Max(c => Rect(c, card).Bottom)).ToArray();
		Grid page = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("page"));
		Control[] footer = page.Children.Where(c => Grid.GetRow(c) == 2 && c.IsVisible).ToArray();
		double cardBottom = Rect(card, view).Bottom;
		double leftBottom = Rect(live, view).Bottom;
		double cardsBottom = Math.Max(cardBottom, leftBottom);
		return new Layout(view, card, live, sound, tiles, controls, gaps, cardBottom, leftBottom,
			footer.Length > 0 ? footer.Min(c => Rect(c, view).Top) : cardsBottom,
			footer.Length > 0 ? footer.Max(c => Rect(c, view).Bottom) : cardsBottom);
	}

	private static double[] Gaps(Control[] items, Visual to)
	{
		double[][] rows = items.Select(c => Rect(c, to)).GroupBy(r => Math.Round(r.Top)).OrderBy(g => g.Key).Select(g => new[] { g.Min(r => r.Top), g.Max(r => r.Bottom) }).ToArray();
		return rows.Zip(rows.Skip(1), (a, b) => b[0] - a[1]).ToArray();
	}

	private static Rect Rect(Visual c, Visual to)
	{
		Point p = c.TranslatePoint(new Point(0, 0), to)!.Value;
		return new Rect(p, c.Bounds.Size);
	}

	// The Overview with the bridge on and a game running (the live parts filled), in Turkish and English.
	private static void ForEachLanguage(Action<MainWindow, string> check) => ForEachLanguage((window, code, _) => check(window, code));

	private static void ForEachLanguage(Action<MainWindow, string, FakeControllerService> check)
	{
		Language? before = Localizer.Chosen;
		try
		{
			// (The pseudo-locale too: the longest texts.)
			foreach ((Language language, string code) in FitCheck.ShippedLanguages().Append((Language.Pseudo, Language.Pseudo.Code)))
			{
				Localizer.Chosen = language;
				var fake = new FakeControllerService(animate: false);
				var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now, Language = code })));
				vm.Overview.ToggleBridgeCommand.Execute(null);
				fake.Tick();
				var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
				window.Show();
				vm.SelectedNav = vm.NavItems[0];
				try
				{
					check(window, code, fake);
				}
				finally
				{
					window.Close();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	private static void Settle()
	{
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		Dispatcher.UIThread.RunJobs();
	}
}
