// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;
using Kopru.Core.Games;
using Kopru.Core.Hid;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Read-only links by name with a battery status (the battery probe of each slot while the bridge is stopped).
internal sealed class NamedProbeSource(byte status) : IReadOnlyControllerSource
{
	public List<string?> Opened { get; } = [];

	public IHidLink? TryOpenReadOnly() => Open(null);

	public IHidLink? TryOpenReadOnly(string id) => Open(id);

	private NamedLink? Open(string? id)
	{
		lock (Opened)
		{
			Opened.Add(id);
		}
		if (id == null)
		{
			return null;
		}
		NamedLink link = new(id);
		link.Feed(status);
		return link;
	}
}

// Controllers 2-4 in the background: battery and weak link notices, auto Low Power, the tray, the fifth controller
// and the saved slots.
public class MultiControllerCareTests
{
	private long now = 1_000_000;

	private static ControllerEntry Entry(string id, int slot, double battery, bool edge = false, bool charging = false,
		LinkQualityReading? link = null) =>
		new(id, slot, edge ? "DualSense Edge" : "DualSense", edge, true, battery, charging, BridgeState.Running, Link: link);

	private (FakeControllerService Fake, MainWindowViewModel Vm, List<AppNotification> Raised) Harness(MemorySettingsStore? store = null)
	{
		FakeControllerService fake = new(animate: false);
		MainWindowViewModel vm = new(fake, new AppEnvironment(store, Clock: () => now));
		vm.Sticks.StopPreview();
		List<AppNotification> raised = [];
		vm.Notifications.Raised += raised.Add;
		return (fake, vm, raised);
	}

	private void Later() => now += (long)NotificationCenter.RepeatCooldown.TotalMilliseconds + 1000;

	private static void Change(FakeControllerService fake, Action<List<ControllerEntry>> change)
	{
		change(fake.ControllerList);
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
	}

	[AvaloniaFact]
	public void BatteryLow_OnTwoControllers_ToastsEach_NamingTheController_OncePerDischarge()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 80, edge: true)]));
		Later();
		raised.Clear();

		Change(fake, l =>
		{
			l[0] = l[0] with { BatteryPercent = 18 };
			l[1] = l[1] with { BatteryPercent = 15 };
		});

		AppNotification[] low = [.. raised.Where(n => n.Type == NotificationType.BatteryLow)];
		Assert.Equal([Text.NotifyPadTitle("DualSense", 1), Text.NotifyPadTitle("DualSense Edge", 2)], low.Select(n => n.Title));
		Assert.Equal(Text.NotifyPadBatteryLowBody(15), low[1].Body);
		Assert.True(low[1].IsEdge);

		// Still low: nothing again; the second drops to critical.
		Later();
		raised.Clear();
		Change(fake, l => l[1] = l[1] with { BatteryPercent = 9 });
		AppNotification critical = Assert.Single(raised);
		Assert.Equal(NotificationType.BatteryCritical, critical.Type);
		Assert.Equal(Text.NotifyPadTitle("DualSense Edge", 2), critical.Title);

		// Charged and drained again: a new discharge warns again.
		Later();
		Change(fake, l => l[0] = l[0] with { BatteryPercent = 60, IsCharging = true });
		Change(fake, l => l[0] = l[0] with { BatteryPercent = 60, IsCharging = false });
		Later();
		raised.Clear();
		Change(fake, l => l[0] = l[0] with { BatteryPercent = 19 });
		Assert.Equal([Text.NotifyPadTitle("DualSense", 1)], raised.Where(n => n.Type == NotificationType.BatteryLow).Select(n => n.Title));
		Assert.Equal("DualSense (Kumanda 2)", Text.NotifyPadTitle("DualSense", 2, Language.Turkish));
	}

	// The 0 % level: one critical notice per controller, only once it reports 0 %.
	[AvaloniaFact]
	public void BatteryAlertAtZero_WarnsOnlyAtZero_OnEachController()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();
		vm.Settings.LowBatteryAlert = 0;
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 80)]));
		Later();
		raised.Clear();
		Change(fake, l => { l[0] = l[0] with { BatteryPercent = 10 }; l[1] = l[1] with { BatteryPercent = 10 }; });
		Assert.Empty(raised);
		Change(fake, l => l[1] = l[1] with { BatteryPercent = 0 });
		AppNotification n = Assert.Single(raised);
		Assert.Equal(NotificationType.BatteryCritical, n.Type);
		Assert.Equal(Text.NotifyPadTitle("DualSense", 2), n.Title);
		Later();
		vm.Settings.LowBatteryAlert = SettingsState.BatteryAlertOff;
		Change(fake, l => l[0] = l[0] with { BatteryPercent = 0 });
		Assert.Single(raised);
	}

	[AvaloniaFact]
	public void BatteryLow_UsesTheUsersNameForTheController()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 80)]));
		Assert.True(vm.Settings.RenameController("b", "Couch Pad"));
		Later();
		raised.Clear();

		Change(fake, l => l[1] = l[1] with { BatteryPercent = 12 });

		Assert.Equal(Text.NotifyPadTitle("Couch Pad", 2), Assert.Single(raised).Title);
		Assert.Equal("Couch Pad (Controller 2)", Text.NotifyPadTitle("Couch Pad", 2, Language.English));
	}

	[AvaloniaFact]
	public void BatteryLow_WithOneControllerInTheList_KeepsTheUsualTexts()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();
		Change(fake, l => l.Add(Entry("a", 1, 80)));
		Later();
		raised.Clear();

		Change(fake, l => l[0] = l[0] with { BatteryPercent = 18 });

		AppNotification n = Assert.Single(raised);
		Assert.Equal(Text.NotifyBatteryLowTitle(), n.Title);
		Assert.Equal(Text.NotifyBatteryLowBody(18), n.Body);
	}

	[AvaloniaFact]
	public void WeakLink_OnTheSecondController_IsShownAndAcknowledgedForIt()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 80)]));
		Later();
		raised.Clear();

		Change(fake, l => l[1] = l[1] with { Link = new LinkQualityReading(LinkQuality.Poor, 80, 5, 2, 200, WarningDue: true) });

		AppNotification n = Assert.Single(raised);
		Assert.Equal(NotificationType.LinkWeak, n.Type);
		Assert.Equal(Text.NotifyPadTitle("DualSense", 2), n.Title);
		Assert.Equal(Text.NotifyPadLinkBody(), n.Body);
		Assert.Equal(["b"], fake.LinkAcknowledgedIds);
	}

	[AvaloniaFact]
	public void FifthController_ShowsUpToFourControllers()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> raised) = Harness();

		fake.RaiseNotice(new ServiceNotice(ServiceNoticeKind.ControllerIgnored));

		AppNotification n = Assert.Single(raised);
		Assert.Equal(NotificationType.TooManyControllers, n.Type);
		Assert.Equal("Up To 4 Controllers", Text.NotifyTooManyTitle(4, Language.English));
		Assert.Equal(Text.NotifyTooManyTitle(BridgeManager.MaxControllers), n.Title);

		// Follows the connection switch.
		vm.Settings.NotifyConnection = false;
		Later();
		raised.Clear();
		fake.RaiseNotice(new ServiceNotice(ServiceNoticeKind.ControllerIgnored));
		Assert.Empty(raised);
	}

	[AvaloniaFact]
	public void AutoLowPower_FollowsTheLowestBattery_OfControllersNotCharging()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> _) = Harness();
		vm.Settings.AutoLowPower = true;
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 60)]));
		Assert.False(vm.Settings.LowPowerOn);

		// The low one is charging: nothing.
		Change(fake, l => l[1] = l[1] with { BatteryPercent = 15, IsCharging = true });
		Assert.False(vm.Settings.LowPowerOn);

		Change(fake, l => l[1] = l[1] with { IsCharging = false });
		Assert.True(vm.Settings.LowPowerOn);
	}

	[AvaloniaFact]
	public void Tray_ListsEachControllersBattery_OrTheLowestWhenTheyDontFit()
	{
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> _) = Harness();
		TrayViewModel tray = new(fake, vm.Settings, new NoShell());
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 35, edge: true)]));

		string[] lines = tray.ToolTip.Split('\n');
		Assert.Equal(3, lines.Length);
		Assert.Equal(Text.TrayPadBattery(1, "DualSense", 80), lines[1]);
		Assert.Equal(Text.TrayPadBattery(2, "DualSense Edge", 35), lines[2]);

		// Four long names don't fit in a tray tooltip: the lowest one.
		Change(fake, l => l.AddRange([Entry("c", 3, 50), Entry("d", 4, 12)]));
		foreach (string id in new[] { "a", "b", "c", "d" })
		{
			vm.Settings.RenameController(id, "Living Room Pad " + id.ToUpperInvariant() + "xxxxx");
		}
		string tip = tray.ToolTip;
		Assert.True(tip.Length <= TrayViewModel.MaxToolTipLength);
		Assert.EndsWith(Text.TrayLowestBattery("Living Room Pad Dxxxxx", 4, 12), tip, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public void Slots_AreSaved_AndHandedToTheServiceOnTheNextStart()
	{
		MemorySettingsStore store = new(new AppSettings());
		(FakeControllerService fake, MainWindowViewModel vm, List<AppNotification> _) = Harness(store);
		Change(fake, l => l.AddRange([Entry("a", 1, 80), Entry("b", 2, 80)]));
		vm.Settings.SaveNow();
		Assert.Equal([1, 2], store.Saved!.KnownControllers!.OrderBy(c => c.Id).Select(c => c.Slot));

		(FakeControllerService again, MainWindowViewModel _, List<AppNotification> _) = Harness(store);
		Assert.Equal([new("a", 1), new("b", 2)], again.RememberedSlots.OrderBy(p => p.Key));
	}

	private sealed class NoShell : IAppShell
	{
		public void ShowMainWindow(AppPage? page = null)
		{
		}

		public void Exit()
		{
		}
	}

	// The real service with four slots: a fifth controller raises the notice; while stopped every slot's battery is read.
	private readonly NamedControllers controllers = new();

	private BridgeHost Host(IReadOnlyControllerSource probes) => new(controllers, new TestIdentity(true), new TestAttacher())
	{
		PollInterval = TimeSpan.FromMilliseconds(10),
		MonitorInterval = TimeSpan.FromMilliseconds(10),
		NoInputTimeout = Timeout.InfiniteTimeSpan,
		BatteryProbe = new BatteryProbe(probes)
	};

	private (RealControllerService Service, BridgeManager Manager) Service(IReadOnlyControllerSource probes)
	{
		BridgeHost primary = Host(probes);
		BridgeManager manager = new(controllers, primary, _ => Host(probes));
		GameModeController games = new(FakeControllerService.SampleCatalog, new FakeGameWatcher(null), manager);
		RealControllerService service = new(primary, new TestHiding(), controllers, a => a(), d => d.Path, timers: false, games: games);
		service.UseManager(manager, watch: false);
		return (service, manager);
	}

	[AvaloniaFact]
	public async Task RealService_FifthController_RaisesTheNotice()
	{
		(RealControllerService service, BridgeManager manager) = Service(new NamedProbeSource(0x07));
		using RealControllerService _ = service;
		List<ServiceNotice> notices = [];
		service.Notice += (_, n) => notices.Add(n);
		foreach (string id in new[] { "a", "b", "c", "d", "e" })
		{
			controllers.Add(id);
		}

		await manager.RefreshAsync();
		await manager.RefreshAsync();

		Assert.Single(notices, n => n.Kind == ServiceNoticeKind.ControllerIgnored);
		Assert.Equal(4, service.Controllers.Count);
	}

	[AvaloniaFact]
	public async Task RealService_WhileStopped_ReadsTheBatteryOfEveryController()
	{
		NamedProbeSource probes = new(0x05);
		(RealControllerService service, BridgeManager manager) = Service(probes);
		using RealControllerService _ = service;
		controllers.Add("a");
		controllers.Add("b");
		controllers.Add("c");
		await manager.RefreshAsync();

		service.RefreshPresence();

		Assert.True(SpinWait.SpinUntil(() => service.Controllers.All(c => c.HasBattery), 5000), "timed out");
		Assert.All(service.Controllers, c => Assert.Equal(50, c.BatteryPercent));
		lock (probes.Opened)
		{
			Assert.Equal(["a", "b", "c"], probes.Opened.Order());
		}
	}
}
