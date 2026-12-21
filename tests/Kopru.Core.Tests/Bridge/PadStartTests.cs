// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;

namespace Kopru.Core.Tests;

// "usbip attach" worked but did Windows start the pad (issue #31)? The tests play the host on the USB/IP connection.
public class PadStartTests
{
	private sealed class PortAttacher(ConcurrentQueue<string> log) : IUsbIpAttacher
	{
		public volatile int TcpPort;

		public Task<int> AttachAsync(int tcpPort, string busId, CancellationToken cancel)
		{
			TcpPort = tcpPort;
			log.Enqueue("attach");
			return Task.FromResult(1);
		}

		public Task DetachAsync(int port)
		{
			log.Enqueue("detach " + port);
			return Task.CompletedTask;
		}
	}

	private static readonly byte[] GetDeviceDescriptor = [0x80, 6, 0, 1, 0, 0, 18, 0];

	private static readonly byte[] SetConfiguration = [0, 9, 1, 0, 0, 0, 0, 0];

	private readonly ConcurrentQueue<string> log = new();

	private readonly QueueControllers controllers = new();

	private readonly PortAttacher attacher;

	private readonly ManualTime time = new();

	public PadStartTests()
	{
		attacher = new PortAttacher(log);
	}

	private static void WaitUntil(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, 5000), "timed out");

	private async Task<BridgeHost> AttachedHost(VirtualPadType type = VirtualPadType.DualSense)
	{
		BridgeHost host = new(controllers, new FakeIdentity(BridgeHostTests.Identity()), attacher, time)
		{
			PollInterval = TimeSpan.FromMilliseconds(10),
			MonitorInterval = TimeSpan.FromMilliseconds(10),
			NoInputTimeout = Timeout.InfiniteTimeSpan,
			OpenWiredAudio = _ => null,
			OpenWiredMic = (_, _) => null,
			Power = new FakePower { Address = null },
			DisconnectBluetoothWhenWired = false,
			PadStart = PadStartLimits.Default
		};
		host.UsePad(type);
		controllers.Links.Enqueue(new RemovableLink(log, "a"));
		await host.StartAsync();
		WaitUntil(() => log.Contains("attach"));
		return host;
	}

	private async Task<NetworkStream> ImportAsync(TcpClient client)
	{
		await client.ConnectAsync("127.0.0.1", attacher.TcpPort);
		NetworkStream s = client.GetStream();
		byte[] busId = new byte[32];
		Encoding.ASCII.GetBytes("1-1", busId);
		await s.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpReqImport, 0), .. busId]);
		await UsbIpWire.ReadExactlyAsync(s, 8 + 312, default);
		return s;
	}

	private static async Task SubmitAsync(NetworkStream s, uint sequence, uint direction, uint endpoint, int length, byte[]? setup = null)
	{
		byte[] h = new byte[48];
		UsbIpWire.W32(h, 0, UsbIpCodes.CmdSubmit);
		UsbIpWire.W32(h, 4, sequence);
		UsbIpWire.W32(h, 8, 0x10001);
		UsbIpWire.W32(h, 12, direction);
		UsbIpWire.W32(h, 16, endpoint);
		UsbIpWire.W32(h, 24, (uint)length);
		UsbIpWire.W32(h, 32, unchecked((uint)-1));
		setup?.CopyTo(h, 40);
		await s.WriteAsync(h);
	}

	private static async Task StaysConnectingAsync(BridgeHost host)
	{
		await Task.Delay(150);
		Assert.Equal(BridgeState.Connecting, host.State);
	}

	// Issue #31: the port is attached, Windows never sends a request.
	[Fact]
	public async Task AttachedButSilent_IsNotRunning_AndEndsWithAClearError()
	{
		await using BridgeHost host = await AttachedHost();
		using TcpClient client = new();
		await ImportAsync(client);

		await StaysConnectingAsync(host);
		time.Advance(PadStartLimits.Default.Silent + TimeSpan.FromSeconds(1));

		WaitUntil(() => host.State == BridgeState.Error);
		Assert.Equal(BridgeError.PadNotStarted, host.Status.LastError);
		Assert.Contains("asked False", host.Status.LastErrorDetail);
		Assert.Contains("detach 1", log);
		Assert.Equal(Text.BridgePadNotStarted(Language.English), host.Status.LastErrorText(Language.English));
		await host.StopAsync();
		Assert.Equal(BridgeState.Stopped, host.State);
	}

	[Fact]
	public async Task PolledByWindows_IsRunning()
	{
		await using BridgeHost host = await AttachedHost();
		using TcpClient client = new();
		NetworkStream s = await ImportAsync(client);
		await SubmitAsync(s, 1, UsbIpCodes.DirIn, 0, 18, GetDeviceDescriptor);
		await SubmitAsync(s, 2, 0, 0, 0, SetConfiguration);
		await StaysConnectingAsync(host);

		await SubmitAsync(s, 3, UsbIpCodes.DirIn, VirtualDualSense.HidInEndpoint, 64);

		WaitUntil(() => host.State == BridgeState.Running);
		time.Advance(TimeSpan.FromMinutes(5));
		await Task.Delay(100);
		Assert.Equal(BridgeState.Running, host.State);
	}

	// The first pad on a PC may wait for its driver: once Windows asked for anything it gets the long limit.
	[Fact]
	public async Task AskedButNotStarted_GetsTheLongLimit()
	{
		await using BridgeHost host = await AttachedHost();
		using TcpClient client = new();
		NetworkStream s = await ImportAsync(client);
		await SubmitAsync(s, 1, UsbIpCodes.DirIn, 0, 18, GetDeviceDescriptor);
		await UsbIpWire.ReadExactlyAsync(s, 48 + 18, default);

		time.Advance(PadStartLimits.Default.Silent + TimeSpan.FromSeconds(1));
		await StaysConnectingAsync(host);
		time.Advance(PadStartLimits.Default.Start);

		WaitUntil(() => host.State == BridgeState.Error);
		Assert.Contains("asked True, configured False", host.Status.LastErrorDetail);
	}

	[Fact]
	public async Task Xbox360_IsRunningOnceConfigured()
	{
		await using BridgeHost host = await AttachedHost(VirtualPadType.Xbox360);
		using TcpClient client = new();
		NetworkStream s = await ImportAsync(client);
		await StaysConnectingAsync(host);

		await SubmitAsync(s, 1, 0, 0, 0, SetConfiguration);

		WaitUntil(() => host.State == BridgeState.Running);
	}

	// Stopping or losing the controller while waiting is neither blocked nor reported as a pad that did not start.
	[Fact]
	public async Task StopWhileWaiting_DetachesAtOnce()
	{
		await using BridgeHost host = await AttachedHost();
		await StaysConnectingAsync(host);

		await host.StopAsync();

		Assert.Equal(BridgeState.Stopped, host.State);
		Assert.Contains("detach 1", log);
		Assert.NotEqual(BridgeError.PadNotStarted, host.Status.LastError);
	}

	[Fact]
	public void TheAppsHosts_CheckThePadStart()
	{
		BridgeHost primary = BridgeHost.CreateDefault();
		BridgeManager manager = BridgeManager.CreateDefault(primary);
		Assert.All(manager.Hosts, h => Assert.Equal(PadStartLimits.Default, h.PadStart));
	}
}
