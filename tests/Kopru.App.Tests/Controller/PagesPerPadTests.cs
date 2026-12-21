// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Bridge;
using Kopru.Core.Input;
using Kopru.Core.Lighting;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;

namespace Kopru.App.Tests;

// The Light and Controller pages edit what the selected controller runs: its own profile when it has one (only that
// controller gets the change), the global settings otherwise (as with one controller). The line under the selector says
// which, and the pages still fit with it.
public sealed class PagesPerPadTests
{
	private const string Solo = "Solo";

	private static ControllerEntry Entry(string id, int slot, bool edge = false) =>
		new(id, slot, edge ? "DualSense Edge" : "DualSense", edge, true, 70, false, BridgeState.Running);

	// Two to four controllers; "b" (slot 2, an Edge) runs a profile of its own and is selected.
	private static (MainWindowViewModel Vm, FakeControllerService Fake, string SoloId) TwoPads(AppEnvironment? env = null, int pads = 2)
	{
		FakeControllerService fake = new(animate: false);
		fake.ControllerList.Add(Entry("a", 1));
		fake.ControllerList.Add(Entry("b", 2, edge: true));
		foreach (int slot in Enumerable.Range(3, pads - 2))
		{
			fake.ControllerList.Add(Entry(((char)('a' + slot - 1)).ToString(), slot));
		}
		MainWindowViewModel vm = env == null ? new(fake) : new(fake, env);
		vm.Sticks.StopPreview();
		ControllerProfile solo = vm.Settings.Profiles.Create(Solo, new ProfileValues { LightbarColour = 0x2F6BFF, Brightness = 80 })!;
		vm.Settings.AssignControllerProfile("b", solo.Id);
		fake.SelectController("b");
		Dispatcher.UIThread.RunJobs();
		return (vm, fake, solo.Id);
	}

	private static ProfileValues ValuesOf(MainWindowViewModel vm, string id) => vm.Settings.Profiles.Find(id)!.Values;

	[AvaloniaFact]
	public void LightPage_EditsTheSelectedControllersOwnProfile_AndTheGlobalOneForTheOther()
	{
		(MainWindowViewModel vm, FakeControllerService fake, string soloId) = TwoPads();
		LightViewModel light = vm.Light;
		double globalBrightness = vm.Settings.Brightness;
		uint globalColour = vm.Settings.LightbarColour;

		Assert.True(light.Target.IsOwnProfile);
		Assert.True(light.Target.ShowsEditing);
		Assert.Equal(Solo, light.Target.EditingName);
		Assert.Equal(Text.ControllerEditingOwnScope("DualSense Edge"), light.Target.EditingScope);
		Assert.Equal($"{Text.ControllerEditingLabel()} {Solo} {Text.ControllerEditingOwnScope("DualSense Edge")}", light.Target.EditingText);
		// The sidebar card names the selected controller's profile, as the line does.
		Assert.Equal(Text.ProfileLabel() + " · " + Solo, vm.Target.ProfileLine);
		// Player 2 shows pattern 2 while pattern 1 is chosen: the hint says why.
		Assert.True(light.ShowsPlayerSlotHint);
		Assert.Equal(Text.LightPlayerSlotHint(2), light.PlayerSlotHint);

		light.SelectedMode = light.Modes.Single(m => m.Value == LightMode.Rainbow);
		light.Target.Brightness = 30;
		light.PatternIndex = light.Patterns.ToList().FindIndex(p => p.Value == PlayerLedPattern.All);
		light.SelectedPreset = light.Presets[1];
		light.Target.LightFromGame = false;

		ProfileValues solo = ValuesOf(vm, soloId);
		Assert.Equal(LightMode.Rainbow, solo.LightMode);
		Assert.Equal(30, solo.Brightness);
		Assert.Equal(PlayerLedPattern.All, solo.PlayerLedPattern);
		Assert.True(solo.PlayerLeds);
		Assert.Equal(light.Presets[1].Rgb, solo.LightbarColour);
		Assert.False(solo.LightFromGame);
		// The page shows the profile, and only that controller got it.
		Assert.True(light.ShowsRainbow);
		Assert.Equal(Text.PercentValue(30), light.Target.BrightnessText);
		Assert.Equal(0.3, fake.ControllerProfiles["b"]!.Brightness / 100, 3);
		Assert.Equal(LightMode.Rainbow, fake.ControllerProfiles["b"]!.LightOptions.Mode);
		// The global settings did not move.
		Assert.Equal(LightMode.Static, vm.Settings.LightMode);
		Assert.Equal(globalBrightness, vm.Settings.Brightness);
		Assert.Equal(globalColour, vm.Settings.LightbarColour);
		Assert.True(vm.Settings.LightFromGame);
		Assert.Equal(PlayerLedPattern.One, vm.Settings.PlayerLedPattern);
		// Controller 2 shows its number whatever the pattern.
		Assert.Equal(LightAnimator.PatternMask(PlayerLedPattern.Two), light.PreviewPlayerMask);

		Assert.True(light.ShowsPlayerSlotHint);
		// The player LED switch off turns the pattern off in the profile too; nothing differs, no hint.
		light.Target.PlayerLeds = false;
		Assert.Equal(PlayerLedPattern.Off, ValuesOf(vm, soloId).PlayerLedPattern);
		Assert.Equal(0, light.PreviewPlayerMask);
		Assert.False(light.ShowsPlayerSlotHint);
		light.PatternIndex = light.Patterns.ToList().FindIndex(p => p.Value == PlayerLedPattern.Two);
		Assert.False(light.ShowsPlayerSlotHint);

		// Controller 1 runs the global settings: the page shows and edits them.
		fake.SelectController("a");
		Dispatcher.UIThread.RunJobs();
		Assert.False(light.Target.IsOwnProfile);
		Assert.Equal(Text.ControllerGlobalProfile(), light.Target.EditingName);
		Assert.Equal(Text.ControllerEditingGlobalScope(), light.Target.EditingScope);
		Assert.Equal(vm.Settings.ActiveProfileLine, vm.Target.ProfileLine);
		Assert.False(light.ShowsPlayerSlotHint);
		Assert.True(light.ShowsColour);
		Assert.Same(light.Presets.Single(p => p.Rgb == globalColour), light.SelectedPreset);
		Assert.Equal(LightAnimator.PatternMask(PlayerLedPattern.One), light.PreviewPlayerMask);
		light.Target.Brightness = 55;
		light.SelectedMode = light.Modes.Single(m => m.Value == LightMode.Breathing);
		Assert.Equal(55, vm.Settings.Brightness);
		Assert.Equal(LightMode.Breathing, vm.Settings.LightMode);
		Assert.Equal(30, ValuesOf(vm, soloId).Brightness);
		Assert.Equal(LightMode.Rainbow, ValuesOf(vm, soloId).LightMode);
	}

	[AvaloniaFact]
	public void ControllerPage_EditsTheSelectedControllersOwnProfile_AndTheGlobalOneForTheOther()
	{
		(MainWindowViewModel vm, FakeControllerService fake, string soloId) = TwoPads();
		RemapViewModel remap = vm.Sticks.Remap;
		RemapRow cross = remap.Rows.Single(r => r.Physical == DsButton.Cross);

		Assert.True(vm.Controller.Target.IsOwnProfile);
		cross.Selected = cross.Targets.Single(o => o.Button == DsButton.Circle);
		remap.SwapSticks = true;
		remap.SelectedMode = remap.Modes.Single(m => m.Mode == GyroMode.Always);
		remap.SensitivityX = 2.5;
		vm.Sticks.LeftStick.Inner = 20;
		vm.Sticks.R2.Start = 15;
		remap.Edge.PresentAsEdge = !remap.Edge.PresentAsEdge;

		ProfileValues solo = ValuesOf(vm, soloId);
		Assert.Equal(DsButton.Circle, solo.Remap.TargetOf(DsButton.Cross));
		Assert.True(solo.Remap.SwapSticks);
		Assert.Equal(GyroMode.Always, solo.Gyro.Mode);
		Assert.Equal(2.5, solo.Gyro.SensitivityX);
		Assert.Equal(20, solo.Tuning.LeftStick.InnerDeadzone);
		Assert.Equal(15, solo.Tuning.R2.Start);
		Assert.Equal(!RemapSettings.Default.PresentAsEdge, solo.Remap.PresentAsEdge);
		Assert.True(fake.ControllerProfiles["b"]!.Remap.SwapSticks);
		// The page reads the profile back.
		Assert.True(cross.IsChanged);
		Assert.True(remap.IsGyroOn);
		Assert.Equal(20, vm.Sticks.LeftStick.Inner);
		// The global settings did not move.
		Assert.Equal(RemapSettings.Default, vm.Settings.Remap);
		Assert.Equal(GyroMode.Off, vm.Settings.Gyro.Mode);
		Assert.Equal(InputTuning.Default, vm.Settings.Tuning);

		// Reset puts the profile's tuning back, not the global one.
		vm.Settings.Tuning = InputTuning.Default with { LeftStick = InputTuning.Default.LeftStick with { InnerDeadzone = 12 } };
		Assert.Equal(20, vm.Sticks.LeftStick.Inner);
		vm.Sticks.ResetCommand.Execute(null);
		Assert.Equal(InputTuning.Default, ValuesOf(vm, soloId).Tuning);
		Assert.Equal(12, vm.Settings.Tuning.LeftStick.InnerDeadzone);

		// Controller 1 runs the global settings: the page shows and edits them.
		fake.SelectController("a");
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Controller.Target.IsOwnProfile);
		Assert.False(cross.IsChanged);
		Assert.False(remap.SwapSticks);
		Assert.False(remap.IsGyroOn);
		Assert.Equal(12, vm.Sticks.LeftStick.Inner);
		remap.InvertLeftY = true;
		Assert.True(vm.Settings.Remap.InvertLeftY);
		Assert.False(ValuesOf(vm, soloId).Remap.InvertLeftY);
	}

	// A change of the profile somewhere else (another page, the profile list) shows on the page at once.
	[AvaloniaFact]
	public void ProfileChangedElsewhere_ShowsOnThePage()
	{
		(MainWindowViewModel vm, FakeControllerService _, string soloId) = TwoPads();
		vm.Settings.Profiles.Update(soloId, ValuesOf(vm, soloId) with { RainbowSpeed = 9, LightMode = LightMode.Rainbow, Remap = RemapSettings.Default with { SwapSticks = true } });
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Light.ShowsRainbow);
		Assert.Equal(Text.SpeedValue(9), vm.Light.RainbowSpeedText);
		Assert.True(vm.Sticks.Remap.SwapSticks);
	}

	// One controller on the global settings: nothing new shows. Its own profile, or several controllers: the line shows.
	[AvaloniaFact]
	public void EditingLine_HiddenWithOneControllerOnTheGlobalSettings()
	{
		FakeControllerService fake = new(animate: false);
		fake.ControllerList.Add(Entry("a", 1));
		MainWindowViewModel vm = new(fake);
		Assert.False(vm.Light.Target.ShowsEditing);
		Assert.False(vm.Controller.Target.ShowsEditing);
		Assert.False(vm.Light.Target.IsOwnProfile);

		ControllerProfile solo = vm.Settings.Profiles.Create(Solo, new ProfileValues())!;
		vm.Settings.AssignControllerProfile("a", solo.Id);
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Light.Target.ShowsEditing);
		Assert.True(vm.Light.Target.IsOwnProfile);

		vm.Settings.AssignControllerProfile("a", null);
		fake.ControllerList.Add(Entry("b", 2));
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Controller.Target.ShowsEditing);
		Assert.Equal(Text.ControllerEditingGlobalScope(), vm.Controller.Target.EditingScope);
	}

	// A controller whose own profile is also the active global one edits through the global settings (they are the same
	// values), and the line says so.
	[AvaloniaFact]
	public void OwnProfileThatIsAlsoTheActiveOne_EditsThroughTheGlobalSettings()
	{
		(MainWindowViewModel vm, FakeControllerService fake, string soloId) = TwoPads();
		vm.Settings.ActivateProfile(soloId);
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Light.Target.IsOwnProfile);
		Assert.Equal(Solo, vm.Light.Target.EditingName);
		Assert.Equal(Text.ControllerEditingSharedScope(), vm.Light.Target.EditingScope);
		vm.Light.Target.Brightness = 25;
		Assert.Equal(25, vm.Settings.Brightness);
		Assert.Equal(25, ValuesOf(vm, soloId).Brightness);
		Assert.Equal(0.25, fake.ControllerProfiles["b"]!.Brightness / 100, 3);
	}

	// The two pages fit with two, three and four controllers at every size in the matrix, in Turkish, English and the
	// pseudo-locale, without the Controller page's Test tab scrolling: the chips sit on the title's row and the editing line
	// takes the intro's place. With KOPRU_PAGES_PER_PAD_RENDER set, the review shots are saved there (Turkish).
	[AvaloniaFact]
	public void Pages_WithSeveralControllers_Fit()
	{
		string? renderDir = Environment.GetEnvironmentVariable("KOPRU_PAGES_PER_PAD_RENDER") is { Length: > 0 } d ? d : null;
		List<string> problems = [];
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in new[] { (Language.Turkish, "tr"), (Language.English, "en"), (Language.Pseudo, "qps") })
			{
				Localizer.Chosen = language;
				foreach (int pads in new[] { 2, 3, 4 })
				{
					(MainWindowViewModel vm, FakeControllerService fake, string _) = TwoPads(
						new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })), pads);
					vm.Overview.ToggleBridgeCommand.Execute(null);
					fake.Tick();
					vm.Settings.LightMode = LightMode.Breathing;
					string expected = vm.Light.Target.EditingText;
					foreach ((double width, double height) in FitCheck.Matrix)
					{
						string at = $"{code} {pads} pads {width}x{height}";
						var window = new MainWindow { DataContext = vm, Width = width, Height = height };
						window.Show();

						vm.Navigate(vm.Light);
						FitCheck.Settle(window);
						LightView lightView = window.GetVisualDescendants().OfType<LightView>().Single(v => v.IsEffectivelyVisible);
						problems.AddRange(HeaderProblems(lightView, expected).Select(p => $"{at} light: {p}"));
						problems.AddRange(LightFitTests.Check(window, null).Select(p => $"{at} light: {p}"));
						if (pads == 2) { Save(window, renderDir, code, pads, width, height, "light", 1366, 768); }

						vm.OpenController(ControllerPageViewModel.TestTab);
						fake.LiveHandler!(TesterTests.Sample);
						vm.Tester.Tick();
						FitCheck.Settle(window);
						ControllerView controllerView = window.GetVisualDescendants().OfType<ControllerView>().Single(v => v.IsEffectivelyVisible);
						problems.AddRange(HeaderProblems(controllerView, expected).Select(p => $"{at} controller: {p}"));
						problems.AddRange(ControllerTestFitTests.Check(window).Select(p => $"{at} controller: {p}"));
						if (pads == 2)
						{
							Save(window, renderDir, code, pads, width, height, "controller-test", 1366, 768);
						}
						if (pads is 2 or 4)
						{
							Save(window, renderDir, code, pads, width, height, "controller-test", 1100, 700);
						}

						if (pads == 2 && width == 1366 && height == 768 && renderDir != null)
						{
							vm.OpenController(ControllerPageViewModel.ButtonsTab);
							FitCheck.Settle(window);
							Save(window, renderDir, code, pads, width, height, "controller-buttons", 1366, 768);
						}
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

	private static string LineText(TextBlock line) => line.Inlines is { Count: > 0 } inlines
		? string.Concat(inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text))
		: line.Text ?? string.Empty;

	// The editing line shows in the intro's place, whole; the chips sit on the title's row, centred on it.
	private static IEnumerable<string> HeaderProblems(Control page, string expected)
	{
		TextBlock line = page.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "EditingLine");
		if (!line.IsEffectivelyVisible || LineText(line) != expected)
		{
			yield return $"editing line \"{LineText(line)}\" visible {line.IsEffectivelyVisible}";
		}
		if (page.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Classes.Contains("body") && t.Name != "EditingLine"
			&& t.GetVisualAncestors().OfType<StackPanel>().FirstOrDefault()?.Children.Contains(line) == true))
		{
			yield return "the intro still shows beside the editing line";
		}
		foreach (string p in FitCheck.CutText(line))
		{
			yield return p;
		}
		TextBlock title = page.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("h1"));
		ControllerSelector chips = page.GetVisualDescendants().OfType<ControllerSelector>().Single(s => s.IsEffectivelyVisible);
		Avalonia.Rect titleRect = FitCheck.Bounds(title, page), chipsRect = FitCheck.Bounds(chips, page);
		if (Math.Abs(titleRect.Center.Y - chipsRect.Center.Y) > 1 || chipsRect.Left < titleRect.Right + 15.5 || chipsRect.Height > 28.5)
		{
			yield return $"chips {chipsRect} not on the title's row {titleRect}";
		}
		foreach (string p in FitCheck.CutText(chips))
		{
			yield return p;
		}
	}

	private static void Save(Window window, string? dir, string code, int pads, double width, double height, string page, double atWidth, double atHeight)
	{
		if (dir == null || code != "tr" || width != atWidth || height != atHeight)
		{
			return;
		}
		Thread.Sleep(320);
		FitCheck.Settle(window);
		Directory.CreateDirectory(dir);
		using var frame = window.CaptureRenderedFrame();
		frame!.Save(Path.Combine(dir, $"{page}-{pads}-pads-own-profile-{width}x{height}-{code}.png"));
	}
}
