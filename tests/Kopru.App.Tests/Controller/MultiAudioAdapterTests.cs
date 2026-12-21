// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Audio;
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;
using Kopru.Core.Games;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Several controllers: "turn sound into haptics" feeds every controller that has it on from one capture, the jack is each
// controller's own, the adapter test measures all of them at once, and the overload notice reaches the toasts.
public class MultiAudioAdapterTests
{
	private readonly NamedControllers controllers = new();

	private sealed class Capture : IAudioCapture
	{
		public volatile bool Disposed;
		public AudioCaptureMode Mode => AudioCaptureMode.ProcessLoopback;
		public void Dispose() => Disposed = true;
	}

	private sealed class CaptureFactory : IAudioCaptureFactory
	{
		private int starts;
		public int Starts => Volatile.Read(ref starts);

		public IAudioCapture? Start(int processId, IAudioCaptureSink sink, Action<string> log)
		{
			Interlocked.Increment(ref starts);
			return new Capture();
		}
	}

	private static void WaitUntil(Func<bool> condition, string what = "timed out") => Assert.True(SpinWait.SpinUntil(condition, 5000), what);

	private BridgeHost Host() => new(controllers, new TestIdentity(true), new TestAttacher())
	{
		PollInterval = TimeSpan.FromMilliseconds(10),
		MonitorInterval = TimeSpan.FromMilliseconds(10),
		NoInputTimeout = Timeout.InfiniteTimeSpan
	};

	private (RealControllerService Service, BridgeManager Manager) Service(IAudioCaptureFactory? capture = null, string? game = null)
	{
		BridgeHost primary = Host();
		BridgeManager manager = new(controllers, primary, _ => Host());
		GameModeController games = new(FakeControllerService.SampleCatalog, new FakeGameWatcher(game), manager);
		RealControllerService service = new(primary, new TestHiding(), controllers, a => a(), d => d.Path, timers: false, games: games,
			audioCapture: capture);
		service.UseManager(manager, watch: false);
		return (service, manager);
	}

	[Fact]
	public async Task SoundToHaptics_ThreePads_OneCapture_EveryPadWithItOn()
	{
		CaptureFactory factory = new();
		(RealControllerService service, BridgeManager manager) = Service(factory, "Cyberpunk2077.exe");
		using RealControllerService _ = service;
		controllers.Add("a");
		controllers.Add("b");
		controllers.Add("c");
		await manager.RefreshAsync();
		service.Games.Tick();
		Assert.NotNull(service.Games.ActiveGame);

		ControllerSettings on = new() { AudioHapticsOn = true };
		service.ApplySettings(on);
		WaitUntil(() => factory.Starts == 1 && service.AudioHapticsTargets.Count == 3, "all three fed");
		Assert.Equal([manager.Host(1), manager.Host(2), manager.Host(3)], service.AudioHapticsTargets.Select(t => t.Output));

		// The second pad's own profile turns it off, the third's halves its strength: still one capture.
		service.SetControllerProfile("b", on with { AudioHapticsOn = false });
		service.SetControllerProfile("c", on with { AudioHapticsStrength = 50 });
		service.GameTick();
		Assert.Equal([manager.Host(1), manager.Host(3)], service.AudioHapticsTargets.Select(t => t.Output));
		Assert.Equal(0.5, service.AudioHapticsTargets[1].Gain, 6);
		Assert.Equal(1, factory.Starts);
		Assert.Equal(AudioHapticsStatusKind.Listening, service.AudioHapticsStatus.Kind);
	}

	// The global switch off but one pad's own profile on: that pad alone gets it, and its settings lead the capture.
	[Fact]
	public async Task SoundToHaptics_TwoPads_OnlyTheOwnProfilePad()
	{
		CaptureFactory factory = new();
		(RealControllerService service, BridgeManager manager) = Service(factory, "Cyberpunk2077.exe");
		using RealControllerService _ = service;
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		service.Games.Tick();
		service.ApplySettings(new ControllerSettings());
		service.SetControllerProfile("b", new ControllerSettings { AudioHapticsOn = true, AudioHapticsStrength = 150 });
		service.GameTick();

		WaitUntil(() => factory.Starts == 1, "started");
		AudioHapticsFanOut.Target only = Assert.Single(service.AudioHapticsTargets);
		Assert.Same(manager.Host(2), only.Output);
		Assert.Equal(1, only.Gain);

		// The pad leaves: nothing is fed and the capture stops.
		controllers.Remove("b");
		await manager.RefreshAsync();
		service.GameTick();
		Assert.Empty(service.AudioHapticsTargets);
		Assert.Equal(AudioHapticsStatus.Off, service.AudioHapticsStatus);
	}

	// Each controller's jack is its own; the single-controller members (the Overview's speaker row) follow the selection.
	[Fact]
	public async Task Jack_IsPerPad_AndTheSelectedPadsShows()
	{
		(RealControllerService service, BridgeManager manager) = Service();
		using RealControllerService _ = service;
		controllers.Add("a");
		controllers.Add("b");
		await service.StartBridgeAsync();
		WaitUntil(() => manager.Host(1).State == BridgeState.Running && manager.Host(2).State == BridgeState.Running);
		controllers.Open["a"].Feed(0x05);
		controllers.Open["b"].Feed(0x05, jack: 0x03);
		WaitUntil(() => service.HeadphonesPluggedAt(2));

		Assert.False(service.HeadphonesPluggedAt(1));
		Assert.True(service.MicrophonePluggedAt(2));
		Assert.False(service.HeadphonesPlugged);
		service.SelectController("b");
		Assert.True(service.HeadphonesPlugged);
		Assert.True(service.MicrophonePlugged);

		await service.StopBridgeAsync();
	}

	// The adapter test opens every connected controller at the same time (two phases each, not one pad after another)
	// and reports each one and the total; without data from them it says so per controller.
	[Fact]
	public async Task AdapterTest_ThreePads_MeasuredTogether()
	{
		(RealControllerService service, BridgeManager manager) = Service();
		using RealControllerService _ = service;
		service.AdapterTestPhase = TimeSpan.FromMilliseconds(600);
		controllers.Add("a");
		controllers.Add("b");
		controllers.Add("c");
		await manager.RefreshAsync();

		System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		AdapterTestResult result = await service.TestAdapterAsync();
		clock.Stop();

		Assert.Equal(["a", "b", "c"], controllers.Open.Keys.Order());
		Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(600 * 2 * 3), $"one after another ({clock.Elapsed})");
		Assert.NotNull(result.Multi);
		Assert.Equal([1, 2, 3], result.Multi!.Pads.Select(p => p.Slot));
		Assert.Null(result.Verdict);
		AdapterExplanation shown = MultiAdapterCheck.Explain(result.Multi);
		Assert.Equal(4, shown.Lines.Count);
		Assert.Contains(Text.AdapterPadNoData(2), result.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public void OverloadNotice_BecomesAWarningToast_UnderTheLinkSwitch()
	{
		var vm = new MainWindowViewModel(new FakeControllerService(animate: false));
		List<AppNotification> raised = [];
		vm.Notifications.Raised += raised.Add;
		vm.Notifications.OnNotice(new ServiceNotice(ServiceNoticeKind.AdapterOverloaded, "3"));
		AppNotification toast = Assert.Single(raised);
		Assert.Equal(NotificationType.AdapterOverloaded, toast.Type);
		Assert.Equal(NotificationKind.Warning, toast.Kind);
		Assert.Equal(Text.NotifyAdapterLoadBody(3), toast.Body);

		vm.Settings.NotifyLinkQuality = false;
		Assert.False(vm.Notifications.IsEnabled(NotificationType.AdapterOverloaded));
	}

	// Nothing to watch while the bridge is stopped.
	[Fact]
	public async Task OverloadSamples_OnlyRunningPads()
	{
		(RealControllerService service, BridgeManager manager) = Service();
		using RealControllerService _ = service;
		controllers.Add("a");
		controllers.Add("b");
		await manager.RefreshAsync();
		Assert.Empty(service.AdapterLoadSamples());
	}
}
