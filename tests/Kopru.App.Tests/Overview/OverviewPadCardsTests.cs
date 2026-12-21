// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The Overview's controller row: with one controller a placeholder beside the selected one's card; with more, a card per other
// controller laid out like the selected one's (the type games see while its virtual controller runs, its link line, its
// profile with a pill while it is its own, the button that selects it), as high as the selected one's card and whole at
// every size in every language.
public sealed class OverviewPadCardsTests
{
	[AvaloniaFact]
	public void OtherController_GetsACard_WithItsState_Link_AndProfile()
	{
		(MainWindowViewModel vm, MainWindow window, FakeControllerService fake) = UiShotsRenderTests.OpenOverview("bt", 1366, 768, "en");
		ControllerPickerViewModel picker = vm.Overview.Picker;
		Assert.True(picker.ShowsPlaceholder);
		Assert.Empty(picker.Others);

		fake.ControllerList.Add(new ControllerEntry("pad-b", 2, "DualSense Edge", true, true, 45, false, BridgeState.Running));
		fake.RaiseStateChanged();
		Settle();
		Assert.False(picker.ShowsPlaceholder);
		PadCardViewModel card = Assert.Single(picker.Others);
		Assert.Equal("pad-b", card.Id);
		Assert.True(card.IsEdge && card.IsRunning);
		Assert.Equal(vm.Settings.GameSeesText, card.GameSeesText);
		Assert.Equal(Text.HeroLinkBluetooth(), card.LinkText);
		Assert.Equal(LinkUse.InUse, card.BluetoothUse);
		Assert.Equal(Text.ControllerSlotName(2), card.SlotText);
		Assert.False(card.HasOwnProfile);
		Assert.Null(card.Profile!.Id);

		// Its own profile: the pill on its card, the quick rows' notes name its slot.
		var own = vm.Settings.Profiles.Create("Profile 2", vm.Settings.CaptureValues())!;
		card.Profile = card.ProfileOptions.Single(o => o.Id == own.Id);
		card = Assert.Single(picker.Others);
		Assert.True(card.HasOwnProfile);
		Assert.Equal(own.Id, vm.Settings.ControllerProfileId("pad-b"));
		Assert.Equal(Text.QuickOwnProfileShort(Text.ControllerSlotName(2)), vm.Overview.Quick.OwnProfileNote);

		// Its virtual controller waiting for the real controller, then stopped: no type line, the link line says so in grey, and
		// the compact row's muted Bluetooth mark says why in its tooltip.
		foreach ((BridgeState state, string text, string tip) in new[] { (BridgeState.WaitingForController, Text.OverviewWaitingController(), Text.HealthBridgeWaiting()),
			(BridgeState.Stopped, Text.BridgeStateStopped(), Text.BridgeStateStopped()) })
		{
			fake.ControllerList[^1] = fake.ControllerList[^1] with { State = state };
			fake.RaiseStateChanged();
			Settle();
			card = Assert.Single(picker.Others);
			Assert.False(card.IsRunning);
			Assert.Equal(text, card.LinkText);
			Assert.Equal(tip, card.LinkTip);
			Assert.Equal(LinkUse.Standby, card.BluetoothUse);
		}

		// Show: it becomes the selected one, the first controller takes the card.
		card.SelectCommand.Execute(null);
		fake.RaiseStateChanged();
		Settle();
		Assert.Equal("pad-b", fake.SelectedController!.Id);
		Assert.Equal("pad-1", Assert.Single(picker.Others).Id);
		Assert.True(picker.SelectedHasOwnProfile);
		window.Close();
	}

	// The selected controller's own profile set from the hero's picker: its pill shows at once.
	[AvaloniaFact]
	public void HeroPicker_OwnProfile_ShowsThePill()
	{
		(MainWindowViewModel vm, MainWindow window, FakeControllerService fake) = UiShotsRenderTests.OpenOverview("bt", 1366, 768, "en");
		fake.ControllerList.Add(new ControllerEntry("pad-b", 2, "DualSense Edge", true, true, 45, false, BridgeState.Running));
		fake.RaiseStateChanged();
		Settle();
		ControllerPickerViewModel picker = vm.Overview.Picker;
		var own = vm.Settings.Profiles.Create("Profile 2", vm.Settings.CaptureValues())!;
		var changed = new List<string?>();
		picker.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		picker.SelectedProfile = picker.ProfileOptions.Single(o => o.Id == own.Id);
		Assert.True(picker.SelectedHasOwnProfile);
		Assert.Contains(changed, p => string.IsNullOrEmpty(p) || p == nameof(ControllerPickerViewModel.SelectedHasOwnProfile));
		Settle();
		Border pill = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HeroCard").GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("ownProfile"));
		Assert.True(pill.IsEffectivelyVisible);
		window.Close();
	}

	// Every size, every shipped language and the pseudo-locale, the virtual controller running and stopped, on its own profile:
	// each other card is exactly as high as the selected one's, and everything in it is whole and inside it.
	[AvaloniaFact]
	public void OtherCards_Fit_AtEverySize_InEveryLanguage()
	{
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in FitCheck.ShippedLanguages().Append((Language.Pseudo, Language.Pseudo.Code)))
			{
				Localizer.Chosen = language;
				foreach ((double w, double h) in OverviewFitTests.Sizes)
				{
					(MainWindowViewModel vm, MainWindow window, FakeControllerService fake) = UiShotsRenderTests.OpenOverview("bt", w, h, code);
					fake.ControllerList.Add(new ControllerEntry("pad-b", 2, "DualSense Edge", true, true, 45, true, BridgeState.Running));
					fake.RaiseStateChanged();
					var own = vm.Settings.Profiles.Create("Profile 2", vm.Settings.CaptureValues())!;
					vm.Settings.AssignControllerProfile("pad-b", own.Id);
					vm.Overview.Picker.Refresh();
					foreach (BridgeState state in new[] { BridgeState.Running, BridgeState.Stopped })
					{
						fake.ControllerList[^1] = fake.ControllerList[^1] with { State = state };
						fake.RaiseStateChanged();
						Settle();
						string at = $"{code} {w}x{h} {state}";
						OverviewView view = window.GetVisualDescendants().OfType<OverviewView>().Single();
						Border hero = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HeroCard");
						Border card = Assert.Single(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("padCard"));
						Assert.True(Math.Abs(card.Bounds.Height - hero.Bounds.Height) < 0.5, $"{at}: the card is {card.Bounds.Height:0.#} high, the selected one's {hero.Bounds.Height:0.#}");
						Assert.Equal(hero.TranslatePoint(default, view)!.Value.Y, card.TranslatePoint(default, view)!.Value.Y, 0.5);
						Thickness pad = card.Padding + card.BorderThickness;
						foreach (Control c in card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Button or ComboBox or LinkLine))
						{
							Rect r = new(c.TranslatePoint(default, card)!.Value, c.Bounds.Size);
							Assert.True(r.Left >= pad.Left - 0.5 && r.Top >= pad.Top - 0.5 && r.Right <= card.Bounds.Width - pad.Right + 0.5
								&& r.Bottom <= card.Bounds.Height - pad.Bottom + 0.5, $"{at}: {c.GetType().Name} \"{(c as TextBlock)?.Text}\" leaves the card ({r})");
							// (The name and the type games see may trim with their tooltip whole, like the selected one's.)
							if (c is TextBlock t && !t.Classes.Contains("hero") && ToolTip.GetTip(t) == null)
							{
								Assert.False(t.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{t.Text}\" is cut");
							}
						}
						// The texts never run into each other.
						Control[] rows = [.. card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is ComboBox or LinkLine or Button)];
						for (int i = 0; i < rows.Length; i++)
						{
							for (int j = i + 1; j < rows.Length; j++)
							{
								Rect a = new(rows[i].TranslatePoint(default, card)!.Value, rows[i].Bounds.Size), b = new(rows[j].TranslatePoint(default, card)!.Value, rows[j].Bounds.Size);
								Assert.False(a.Intersects(b) && a.Intersect(b).Width > 0.5 && a.Intersect(b).Height > 0.5, $"{at}: {rows[i].GetType().Name} overlaps {rows[j].GetType().Name}");
							}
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

	private static void Settle()
	{
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
	}
}
