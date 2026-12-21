// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Audio;
using Kopru.Core.Bridge;
using Kopru.Core.Games;
using Kopru.Core.Input;
using Kopru.Core.Profiles;

namespace Kopru.App.Tests;

// With several controllers, what a controller does (a shortcut, the mic button, mouse mode) lands on that controller:
// power off, its own microphone and mute LED, its own profile, the mouse. One controller alone works as before.
public class MultiControllerInputRoutingTests
{
	private static ControllerEntry Pad(string id, int slot) => new(id, slot, "DualSense", false, true, 80, false, BridgeState.Running);

	private static (SettingsState Settings, FakeControllerService Fake) TwoPads()
	{
		var fake = new FakeControllerService(animate: false);
		fake.ControllerList.Add(Pad("a", 1));
		fake.ControllerList.Add(Pad("b", 2));
		return (new SettingsState(fake), fake);
	}

	private static void Settle() => Dispatcher.UIThread.RunJobs();

	// 1. Power off ----------------------------------------------------------------------------------------------------

	[AvaloniaFact]
	public void PowerOff_TurnsOffTheControllerThatPressedIt()
	{
		(SettingsState _, FakeControllerService fake) = TwoPads();
		fake.SelectedId = "a";

		fake.RaiseShortcut(ShortcutAction.PowerOff, slot: 2);
		Settle();

		Assert.Equal([2], fake.PowerOffSlots);
	}

	[AvaloniaFact]
	public void PowerOff_SingleController_IsSlotOne()
	{
		var fake = new FakeControllerService(animate: false);
		_ = new SettingsState(fake);

		fake.RaiseShortcut(ShortcutAction.PowerOff);
		Settle();

		Assert.Equal([1], fake.PowerOffSlots);
		Assert.Equal(1, fake.PowerOffs);
	}

	// 2. Mic button ---------------------------------------------------------------------------------------------------

	[AvaloniaFact]
	public void MicButton_Mute_MutesOnlyThatController_AndGlobalStaysLive()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		s.MicButtonMode = MicButtonMode.Mute;
		s.MicEnabled = true;
		List<string> toasts = [];
		s.ShortcutFeedback += (title, _) => toasts.Add(title);

		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();
		Assert.Equal(ControllerMic.Muted, fake.ControllerMics["b"]);
		Assert.False(fake.ControllerMics.ContainsKey("a"));
		Assert.True(s.MicEnabled);
		Assert.False(s.MicMuted);
		Assert.True(fake.Settings.Mic.IsLive);
		Assert.Equal([Text(MicPress.ControllerMuted, MicButtonMode.Mute)], toasts);

		// The first controller's own press mutes it alone; a second press on the second one unmutes only that one.
		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 1);
		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();
		Assert.Equal(ControllerMic.Muted, fake.ControllerMics["a"]);
		Assert.False(fake.ControllerMics.ContainsKey("b"));
		Assert.Equal(ControllerMic.Muted, s.ControllerMicOf("a"));
		Assert.Null(s.ControllerMicOf("b"));

		// The global switch stays global: off ends every controller's own state.
		s.MicEnabled = false;
		Assert.Empty(fake.ControllerMics);
	}

	[AvaloniaFact]
	public void MicButton_WhileMutedForEveryController_TheFirstPressTurnsTheMicOn()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		s.MicButtonMode = MicButtonMode.Mute;
		s.MicEnabled = true;
		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();
		s.PressMicButton(fromButton: false);
		Assert.True(s.MicMuted);
		List<string> toasts = [];
		s.ShortcutFeedback += (title, _) => toasts.Add(title);

		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();

		Assert.False(s.MicMuted);
		Assert.Empty(fake.ControllerMics);
		Assert.True(fake.Settings.Mic.IsLive);
		Assert.Equal([Text(MicPress.ControllerOn, MicButtonMode.Mute)], toasts);
	}

	[AvaloniaFact]
	public void MicButton_TurnOff_TurnsOffOnlyThatController()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		Assert.Equal(MicButtonMode.TurnOff, s.MicButtonMode);
		s.MicEnabled = true;

		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 1);
		Settle();
		Assert.Equal(ControllerMic.Off, fake.ControllerMics["a"]);
		Assert.True(s.MicEnabled);

		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 1);
		Settle();
		Assert.Empty(fake.ControllerMics);
		Assert.True(s.MicEnabled);
	}

	[AvaloniaFact]
	public void MicButton_GlobalOff_PressTurnsTheGlobalMicOn()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		Assert.False(s.MicEnabled);

		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();

		Assert.True(s.MicEnabled);
		Assert.Empty(fake.ControllerMics);
	}

	[AvaloniaFact]
	public void MicButton_SingleController_FlipsTheGlobalSwitchAsBefore()
	{
		var fake = new FakeControllerService(animate: false);
		fake.ControllerList.Add(Pad("a", 1));
		SettingsState s = new(fake);
		s.MicEnabled = true;

		fake.RaiseShortcut(ShortcutAction.MicButton);
		Settle();

		Assert.False(s.MicEnabled);
		Assert.Empty(fake.ControllerMics);
	}

	[AvaloniaFact]
	public void MicButton_ControllerLeftAlone_GetsTheGlobalMicBack()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		s.MicButtonMode = MicButtonMode.Mute;
		s.MicEnabled = true;
		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();
		Assert.Equal(ControllerMic.Muted, fake.ControllerMics["b"]);

		fake.ControllerList.RemoveAt(0);
		fake.RaiseShortcut(ShortcutAction.MicButton, slot: 2);
		Settle();

		Assert.Empty(fake.ControllerMics);
		Assert.False(s.MicMuted);
		Assert.True(s.MicEnabled);
	}

	private static string Text(MicPress press, MicButtonMode mode) => Kopru.Core.Localization.Text.MicToastTitle(press, mode);

	// 3. Shortcuts and profiles ---------------------------------------------------------------------------------------

	[AvaloniaFact]
	public void Haptics_FromAControllerWithItsOwnProfile_ChangesThatProfileOnly()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		ControllerProfile solo = s.Profiles.Create("Solo", new ProfileValues { GameHapticsLevel = 100 })!;
		s.AssignControllerProfile("b", solo.Id);
		double global = s.GameHapticsLevel;

		fake.RaiseShortcut(ShortcutAction.HapticsUp, slot: 2);
		Settle();

		Assert.Equal(110, s.Profiles.Find(solo.Id)!.Values.GameHapticsLevel);
		Assert.Equal(global, s.GameHapticsLevel);
		Assert.Equal(110, fake.ControllerProfiles["b"]!.GameHapticsLevel);

		// A controller on the global settings changes the global level, as before.
		fake.RaiseShortcut(ShortcutAction.HapticsUp, slot: 1);
		Settle();
		Assert.Equal(global + SettingsState.HapticsStep, s.GameHapticsLevel);
		Assert.Equal(110, s.Profiles.Find(solo.Id)!.Values.GameHapticsLevel);
	}

	[AvaloniaFact]
	public void ProfileStep_FromAControllerWithItsOwnProfile_StepsThatControllersProfile()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();
		ControllerProfile one = s.Profiles.Create("One", new ProfileValues())!;
		ControllerProfile two = s.Profiles.Create("Two", new ProfileValues { RumbleLevel = 30 })!;
		s.AssignControllerProfile("b", one.Id);
		string active = s.Profiles.ActiveId;

		fake.RaiseShortcut(ShortcutAction.NextProfile, slot: 2);
		Settle();

		Assert.Equal(two.Id, s.ControllerProfileId("b"));
		Assert.Equal(active, s.Profiles.ActiveId);
		Assert.Equal((s.Profiles.IndexOf(two.Id), 2), fake.SlotProfileIndicators.Last());

		fake.RaiseShortcut(ShortcutAction.NextProfile, slot: 1);
		Settle();
		Assert.NotEqual(active, s.Profiles.ActiveId);
		Assert.Equal(two.Id, s.ControllerProfileId("b"));
	}

	[AvaloniaFact]
	public void ProfileStep_SingleController_ChangesTheActiveProfile()
	{
		var fake = new FakeControllerService(animate: false);
		SettingsState s = new(fake);
		ControllerProfile one = s.Profiles.Create("One", new ProfileValues())!;

		fake.RaiseShortcut(ShortcutAction.NextProfile);
		Settle();

		Assert.Equal(one.Id, s.Profiles.ActiveId);
		Assert.Empty(fake.SlotProfileIndicators);
	}

	// 4. Mouse mode ---------------------------------------------------------------------------------------------------

	[AvaloniaFact]
	public void MouseMode_IsDrivenByTheControllerThatTurnedItOn()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();

		fake.RaiseShortcut(ShortcutAction.ToggleDesktopMode, slot: 2);
		Settle();
		Assert.True(s.DesktopModeOn);
		Assert.Equal(2, fake.Settings.DesktopSlot);
		Assert.True(fake.Settings.DesktopModeOn);

		// Another controller's PS + Options takes the mouse over; the driving one's turns it off.
		fake.RaiseShortcut(ShortcutAction.ToggleDesktopMode, slot: 1);
		Settle();
		Assert.True(s.DesktopModeOn);
		Assert.Equal(1, fake.Settings.DesktopSlot);
		fake.RaiseShortcut(ShortcutAction.ToggleDesktopMode, slot: 1);
		Settle();
		Assert.False(s.DesktopModeOn);

		// Turned on in the app: slot 1.
		fake.RaiseShortcut(ShortcutAction.ToggleDesktopMode, slot: 2);
		fake.RaiseShortcut(ShortcutAction.ToggleDesktopMode, slot: 2);
		s.SetDesktopMode(true, "settings switch");
		Assert.Equal(1, fake.Settings.DesktopSlot);
	}

	[AvaloniaFact]
	public void MouseMode_PsTapOpeningTheApp_GoesToThatController()
	{
		(SettingsState s, FakeControllerService fake) = TwoPads();

		fake.RaiseShortcut(ShortcutAction.OpenApp, slot: 2);
		Settle();
		s.OpenWithPs(() => { }, () => true);

		Assert.True(s.DesktopModeOn);
		Assert.Equal(2, s.DesktopSlot);
	}

	// The real service: only the mouse slot's host is in desktop mode, a controller's own mic state reaches its host only
	// (its mute LED follows), and a host's shortcut carries its slot.
	[AvaloniaFact]
	public async Task RealService_RoutesMouseMicAndShortcutsBySlot()
	{
		var controllers = new NamedControllers();
		BridgeHost Host() => new(controllers, new TestIdentity(true), new TestAttacher())
		{
			PollInterval = TimeSpan.FromMilliseconds(10),
			MonitorInterval = TimeSpan.FromMilliseconds(10),
			NoInputTimeout = Timeout.InfiniteTimeSpan
		};
		BridgeHost primary = Host();
		BridgeManager manager = new(controllers, primary, _ => Host());
		GameModeController games = new(FakeControllerService.SampleCatalog, new FakeGameWatcher(null), manager);
		using RealControllerService service = new(primary, new TestHiding(), controllers, a => a(), d => d.Path, timers: false, games: games);
		service.UseManager(manager, watch: false);
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();

		ControllerSettings on = new() { DesktopModeOn = true, DesktopSlot = 2, Mic = new MicSettings(Enabled: true) };
		service.ApplySettings(on);
		Assert.False(manager.Host(1).Desktop.Active);
		Assert.True(manager.Host(2).Desktop.Active);

		// No controller in the mouse slot: the lowest slot with one drives it.
		service.ApplySettings(on with { DesktopSlot = 3 });
		Assert.True(manager.Host(1).Desktop.Active);
		Assert.False(manager.Host(2).Desktop.Active);

		// The light test keeps the controller's own brightness, not the global one.
		service.SelectController("b");
		service.SetControllerProfile("b", on with { Brightness = 40 });
		service.TestLight(0x112233);
		await service.SettleAppliesAsync();
		Assert.Equal((0x11, 0.4), (manager.Host(2).Light.Red, manager.Host(2).Light.Brightness));
		service.SetControllerProfile("b", null);

		service.SetControllerMic("b", ControllerMic.Muted);
		await service.SettleAppliesAsync();
		Assert.True(manager.Host(2).Mic.Muted);
		Assert.False(manager.Host(2).Mic.MuteLedLit);
		Assert.False(manager.Host(1).Mic.Muted);
		Assert.True(manager.Host(1).Mic.MuteLedLit);

		service.SetControllerMic("a", ControllerMic.Off);
		service.SetControllerMic("b", null);
		await service.SettleAppliesAsync();
		Assert.False(manager.Host(1).Mic.Enabled);
		Assert.True(manager.Host(2).Mic.IsLive);

		List<SlotShortcut> seen = [];
		service.ShortcutFromSlot += (_, e) => seen.Add(e);
		byte[] body = new byte[63];
		body[ShortcutProcessor.Buttons0] = ShortcutProcessor.HatNone;
		body[ShortcutProcessor.Buttons2] = ShortcutProcessor.PsBit;
		manager.Host(2).Shortcuts.Apply(body);
		body[ShortcutProcessor.Buttons1] = ShortcutProcessor.OptionsBit;
		manager.Host(2).Shortcuts.Apply(body);
		Assert.Equal([new SlotShortcut(2, ShortcutAction.ToggleDesktopMode)], seen);
	}

	// The slot stays bound to a controller that left: the mouse goes to the one still here, and back when it returns.
	[AvaloniaFact]
	public async Task RealService_MouseMode_GoesToTheControllerStillHere()
	{
		var controllers = new NamedControllers();
		BridgeHost Host() => new(controllers, new TestIdentity(true), new TestAttacher())
		{
			PollInterval = TimeSpan.FromMilliseconds(10),
			MonitorInterval = TimeSpan.FromMilliseconds(10),
			NoInputTimeout = Timeout.InfiniteTimeSpan
		};
		BridgeHost primary = Host();
		BridgeManager manager = new(controllers, primary, _ => Host());
		GameModeController games = new(FakeControllerService.SampleCatalog, new FakeGameWatcher(null), manager);
		using RealControllerService service = new(primary, new TestHiding(), controllers, a => a(), d => d.Path, timers: false, games: games);
		service.UseManager(manager, watch: false);
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		service.ApplySettings(new ControllerSettings { DesktopModeOn = true, DesktopSlot = 1 });
		Assert.True(manager.Host(1).Desktop.Active);

		controllers.Remove("a");
		await manager.RefreshAsync();
		Assert.False(manager.Host(1).Desktop.Active);
		Assert.True(manager.Host(2).Desktop.Active);

		controllers.Add("a");
		await manager.RefreshAsync();
		Assert.True(manager.Host(1).Desktop.Active);
		Assert.False(manager.Host(2).Desktop.Active);
	}
}
