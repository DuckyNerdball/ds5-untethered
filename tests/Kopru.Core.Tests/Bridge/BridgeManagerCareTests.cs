// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.IO.Compression;
using Kopru.Core.Diagnostics;
using Kopru.Core.Bridge;
using Kopru.Core.Hid;
using Kopru.Core.Virtual;

namespace Kopru.Core.Tests;

// Read-only links by controller id (the battery probe of each slot); records which ids were opened.
internal sealed class IdProbeSource : IReadOnlyControllerSource
{
	public ConcurrentDictionary<string, ConcurrentQueue<ProbeLink>> Links { get; } = new();

	public ConcurrentQueue<string?> Opened { get; } = new();

	public void Add(string id, byte status)
	{
		ProbeLink link = new() { Status = status };
		link.FeedFull();
		Links.GetOrAdd(id, _ => new ConcurrentQueue<ProbeLink>()).Enqueue(link);
	}

	public IHidLink? TryOpenReadOnly()
	{
		Opened.Enqueue(null);
		return Links.Values.SelectMany(q => q).FirstOrDefault();
	}

	public IHidLink? TryOpenReadOnly(string id)
	{
		Opened.Enqueue(id);
		return Links.TryGetValue(id, out ConcurrentQueue<ProbeLink>? q) && q.TryDequeue(out ProbeLink? link) ? link : null;
	}
}

// Controllers 2-4 get the same care as the first: a fifth one is reported, slots are kept across runs, every slot reads
// its own battery while stopped and every slot sleeps and wakes with the bridge.
public class BridgeManagerCareTests
{
	private readonly ConcurrentQueue<string> log = new();
	private readonly MultiControllers controllers;
	private readonly RecordingAttacher attacher = new();
	private readonly IdProbeSource probes = new();

	public BridgeManagerCareTests()
	{
		controllers = new MultiControllers(log);
	}

	private static void WaitUntil(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, 5000), "timed out");

	private static DeviceIdentity Identity() => DeviceIdentity.Create(
		BridgeTests.Device, BridgeTests.Configuration,
		[0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0xC0, 0x00],
		new Dictionary<int, string> { [1] = "Sony Interactive Entertainment", [2] = "DualSense Wireless Controller" },
		new Dictionary<byte, byte[]> { [0x05] = [0x05, 1, 2, 3], [DeviceIdentity.PairingFeature] = new byte[20] });

	private BridgeHost Host() => new(controllers, new FakeIdentity(Identity()), attacher)
	{
		PollInterval = TimeSpan.FromMilliseconds(10),
		MonitorInterval = TimeSpan.FromMilliseconds(10),
		NoInputTimeout = Timeout.InfiniteTimeSpan,
		BatteryProbe = new BatteryProbe(probes) { ReadTime = TimeSpan.FromSeconds(1) }
	};

	private BridgeManager Manager() => new(controllers, Host(), _ => Host());

	[Fact]
	public async Task FifthController_IsReportedOnce_AndAgainAfterItCameBack()
	{
		await using BridgeManager manager = Manager();
		List<string> ignored = [];
		manager.ControllerIgnored += ignored.Add;
		foreach (string id in new[] { "a", "b", "c", "d", "e" })
		{
			controllers.Add(id);
		}

		await manager.RefreshAsync();
		await manager.RefreshAsync();
		Assert.Equal(["e"], ignored);
		Assert.Equal(["e"], manager.Ignored);

		controllers.Remove("e");
		await manager.RefreshAsync();
		Assert.Empty(manager.Ignored);
		controllers.Add("e");
		await manager.RefreshAsync();
		Assert.Equal(["e", "e"], ignored);

		// A free slot: it is no longer left out.
		controllers.Remove("a");
		await manager.RefreshAsync();
		Assert.Equal(1, manager.SlotOf("e"));
		Assert.Empty(manager.Ignored);
	}

	[Fact]
	public async Task SavedSlots_PutTwoControllersBackInTheirOldOrder()
	{
		await using BridgeManager manager = Manager();
		manager.Remember([new("a", 2), new("b", 1)]);
		controllers.Add("a");
		controllers.Add("b");

		await manager.RefreshAsync();

		Assert.Equal([(1, "b"), (2, "a")], manager.Controllers.Select(c => (c.Slot, c.Id)));
	}

	[Fact]
	public async Task SavedSlot_ALoneControllerIsStillPlayerOne_TheOtherGetsItsOldSlotBack()
	{
		await using BridgeManager manager = Manager();
		manager.Remember([new("a", 1), new("b", 2)]);
		controllers.Add("b");
		await manager.RefreshAsync();
		Assert.Equal(1, manager.SlotOf("b"));

		// Saved as what this run did, plus the earlier run's slot for one not seen yet.
		Assert.Equal(1, manager.SlotMemory["b"]);
		Assert.Equal(1, manager.SlotMemory["a"]);

		controllers.Add("c");
		manager.Remember([new("c", 3)]);
		await manager.RefreshAsync();
		// Slot 2 is free below its old slot 3: it does not leave a gap.
		Assert.Equal(2, manager.SlotOf("c"));
	}

	[Fact]
	public async Task SavedSlots_ReadAfterTheFirstLook_PlaceTheControllersAgain_ButNotOnceBridged()
	{
		await using BridgeManager manager = Manager();
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		int changes = 0;
		manager.ControllersChanged += () => changes++;

		manager.Remember([new("a", 2), new("b", 1)]);
		Assert.Equal([(1, "b"), (2, "a")], manager.Controllers.Select(c => (c.Slot, c.Id)));
		Assert.Equal(1, changes);

		await manager.StartAsync();
		manager.Remember([new("a", 1), new("b", 2)]);
		Assert.Equal([(1, "b"), (2, "a")], manager.Controllers.Select(c => (c.Slot, c.Id)));
	}

	[Fact]
	public void SavedSlots_OutOfRange_AreSkipped()
	{
		BridgeManager manager = Manager();
		manager.Remember([new("a", 0), new("b", 5), new("", 2), new("c", 4)]);
		Assert.Equal(["c"], manager.SlotMemory.Keys);
	}

	[Fact]
	public async Task WhileStopped_EachSlotReadsItsOwnControllersBattery()
	{
		await using BridgeManager manager = Manager();
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		probes.Add("a", 0x07);
		probes.Add("b", 0x03);

		BatteryStatus? second = await manager.Host(2).ProbeBatteryAsync();
		BatteryStatus? first = await manager.Host(1).ProbeBatteryAsync();
		BatteryStatus? third = await manager.Host(3).ProbeBatteryAsync();

		Assert.Equal(new BatteryStatus(30, ChargeState.Discharging), second);
		Assert.Equal(new BatteryStatus(70, ChargeState.Discharging), first);
		Assert.Null(third);
		Assert.Equal(["b", "a"], probes.Opened);
	}

	[Fact]
	public async Task Sleep_StopsEverySlot_ResumeBridgesThemAllAgain()
	{
		await using BridgeManager manager = Manager();
		controllers.Add("a");
		controllers.Add("b");
		await manager.StartAsync();
		WaitUntil(() => manager.Host(1).State == BridgeState.Running && manager.Host(2).State == BridgeState.Running);
		FakePowerEvents power = new();
		using BridgeSleepGuard guard = new(power, manager) { ResumeDelay = TimeSpan.Zero };

		power.Suspend();
		Assert.All(manager.Hosts, h => Assert.Equal(BridgeState.Stopped, h.State));
		Assert.False(manager.IsActive);
		Assert.Equal(2, attacher.Detached.Count);

		// The controllers reconnect after the wake (the fake opens each id once).
		controllers.Open.Clear();
		power.Resume();
		await guard.LastResume;
		Assert.True(manager.IsActive);
		WaitUntil(() => manager.Host(1).State == BridgeState.Running && manager.Host(2).State == BridgeState.Running);
		Assert.Equal(4, attacher.Attached.Count);
	}

	[Fact]
	public async Task Sleep_WithTheBridgeStopped_StartsNothing()
	{
		await using BridgeManager manager = Manager();
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		FakePowerEvents power = new();
		using BridgeSleepGuard guard = new(power, manager) { ResumeDelay = TimeSpan.Zero };

		power.Suspend();
		power.Resume();
		await guard.LastResume;

		Assert.False(manager.IsActive);
		Assert.Empty(attacher.Attached);
	}

	[Fact]
	public async Task DiagnosticsZip_ListsEveryController()
	{
		string dir = Path.Combine(Path.GetTempPath(), "kopru-care-" + Guid.NewGuid().ToString("N"));
		try
		{
			HidDevice a = new(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_a", 0x054C, 0x0CE6, 78, 547, 64);
			HidDevice b = new(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_b", 0x054C, 0x0DF2, 78, 547, 64);
			string zipPath = Path.Combine(dir, "diag.zip");

			await DiagnosticsExport.CreateZipAsync(zipPath, new DiagnosticsSources
			{
				Controller = ControllerInfo.From(a),
				Controllers =
				[
					ControllerInfo.From(a) with { Slot = 1, State = "Running", Battery = "70%" },
					ControllerInfo.From(b) with { Slot = 2, Selected = true, State = "Running", Battery = "30% charging" }
				]
			});

			using ZipArchive zip = ZipFile.OpenRead(zipPath);
			using StreamReader r = new(zip.GetEntry("controller.txt")!.Open());
			string text = r.ReadToEnd();
			Assert.Contains("Controller 1" + Environment.NewLine, text, StringComparison.Ordinal);
			Assert.Contains("Controller 2 (selected)", text, StringComparison.Ordinal);
			Assert.Contains("PID 0CE6", text, StringComparison.Ordinal);
			Assert.Contains("PID 0DF2", text, StringComparison.Ordinal);
			Assert.Contains("Battery: 30% charging", text, StringComparison.Ordinal);
		}
		finally
		{
			if (Directory.Exists(dir))
			{
				Directory.Delete(dir, true);
			}
		}
	}
}
