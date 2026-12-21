// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using Kopru.Core.Bridge;
using Kopru.Core.UsbIp;

namespace Kopru.Core.Tests;

// Windows ending the session (issue #33): usbip.exe is never started then (it fails with 0xC0000142 and Windows shows an
// error window), and what is left behind is found by the next start.
public class SessionEndingTests
{
	// A client that refuses like UsbIpExeAttacher while the session ends, and counts what it was asked to start.
	private sealed class EndingAttacher : IUsbIpAttacher
	{
		public volatile bool Ending;

		public ConcurrentQueue<string> Started { get; } = new();

		public List<UsbIpImport> Imported { get; } = [];

		public int TcpPort { get; private set; }

		public bool IsAvailable => !Ending;

		private void Start(string command)
		{
			if (Ending)
			{
				throw new SessionEndingException();
			}
			Started.Enqueue(command);
		}

		public Task<int> AttachAsync(int tcpPort, string busId, CancellationToken cancel)
		{
			Start("attach");
			TcpPort = tcpPort;
			Imported.Add(new UsbIpImport(1, "127.0.0.1", tcpPort, busId));
			return Task.FromResult(1);
		}

		public Task DetachAsync(int port)
		{
			Start("detach " + port);
			Imported.RemoveAll(i => i.Port == port);
			return Task.CompletedTask;
		}

		public Task<IReadOnlyList<UsbIpImport>> ListAsync(CancellationToken cancel)
		{
			Start("port");
			return Task.FromResult<IReadOnlyList<UsbIpImport>>([.. Imported]);
		}
	}

	private readonly ConcurrentQueue<string> log = new();

	private readonly QueueControllers controllers = new();

	private readonly EndingAttacher attacher = new();

	private static void WaitUntil(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, 5000), "timed out");

	private BridgeHost Host(BridgeStateFile? file = null) => new(controllers, new FakeIdentity(BridgeHostTests.Identity()), attacher, new ManualTime())
	{
		PollInterval = TimeSpan.FromMilliseconds(10),
		MonitorInterval = TimeSpan.FromMilliseconds(10),
		NoInputTimeout = Timeout.InfiniteTimeSpan,
		OpenWiredAudio = _ => null,
		OpenWiredMic = (_, _) => null,
		Power = new FakePower { Address = null },
		DisconnectBluetoothWhenWired = false,
		StateFile = file
	};

	// Every command goes through the same guard: the exe path does not exist, so a start attempt would throw something else.
	[Fact]
	public async Task UsbIpExe_IsNotStarted_WhileTheSessionEnds()
	{
		string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "usbip.exe");
		bool ending = true;
		UsbIpExeAttacher exe = new(missing) { IsSessionEnding = () => ending };

		Assert.False(exe.IsAvailable);
		await Assert.ThrowsAsync<SessionEndingException>(() => exe.AttachAsync(1, "1-1", default));
		await Assert.ThrowsAsync<SessionEndingException>(() => exe.DetachAsync(1));
		await Assert.ThrowsAsync<SessionEndingException>(() => exe.ListAsync(default));

		ending = false;
		Assert.True(exe.IsAvailable);
		await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => exe.DetachAsync(1));
	}

	// The exit while the session ends: no detach, the USB/IP connection still closes, and the next start detaches the port.
	[Fact]
	public async Task Stop_WhileTheSessionEnds_ClosesTheConnection_AndTheNextStartCleansUp()
	{
		string folder = Directory.CreateTempSubdirectory("untethered-ending").FullName;
		try
		{
			BridgeStateFile file = new(Path.Combine(folder, "bridge-state.json"));
			await using (BridgeHost host = Host(file))
			{
				controllers.Links.Enqueue(new RemovableLink(log, "a"));
				await host.StartAsync();
				WaitUntil(() => host.State == BridgeState.Running);
				using TcpClient client = new();
				await client.ConnectAsync("127.0.0.1", attacher.TcpPort);
				NetworkStream s = client.GetStream();
				byte[] busId = new byte[32];
				Encoding.ASCII.GetBytes("1-1", busId);
				await s.WriteAsync((byte[])[.. UsbIpWire.OpHeader(UsbIpCodes.OpReqImport, 0), .. busId]);
				await UsbIpWire.ReadExactlyAsync(s, 8 + 312, default);

				attacher.Ending = true;
				await host.StopAsync();

				Assert.Equal(BridgeState.Stopped, host.State);
				Assert.DoesNotContain("detach 1", attacher.Started);
				Assert.NotNull(file.Load());
				using CancellationTokenSource limit = new(5000);
				int read;
				try
				{
					read = await s.ReadAsync(new byte[1], limit.Token);
				}
				catch (IOException)
				{
					read = 0;
				}
				Assert.Equal(0, read);
			}

			attacher.Ending = false;
			await using BridgeHost next = Host(file);
			Assert.Equal([1], await next.CleanupStaleAsync());
			Assert.Contains("detach 1", attacher.Started);
			Assert.Null(file.Load());
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	// A cleanup that runs while the session ends starts nothing and keeps the recorded port.
	[Fact]
	public async Task Cleanup_WhileTheSessionEnds_KeepsTheRecordedPort()
	{
		string folder = Directory.CreateTempSubdirectory("untethered-ending").FullName;
		try
		{
			BridgeStateFile file = new(Path.Combine(folder, "bridge-state.json"));
			file.Save(new BridgeAttachState(1, 5000, "1-1"));
			await using BridgeHost host = Host(file);
			attacher.Ending = true;

			Assert.Empty(await host.CleanupStaleAsync());

			Assert.Empty(attacher.Started);
			Assert.NotNull(file.Load());
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	// Controller lost and found again while the session ends: nothing is started and no error shows; if Windows stays after
	// all, the controller is bridged again.
	[Fact]
	public async Task Reconnect_WhileTheSessionEnds_WaitsWithoutAnError()
	{
		await using BridgeHost host = Host();
		RemovableLink first = new(log, "a");
		controllers.Links.Enqueue(first);
		await host.StartAsync();
		WaitUntil(() => host.State == BridgeState.Running);
		int before = attacher.Started.Count;

		attacher.Ending = true;
		first.Remove();
		WaitUntil(() => host.State == BridgeState.WaitingForController);
		controllers.Links.Enqueue(new RemovableLink(log, "b"));
		await Task.Delay(150);
		Assert.Equal(BridgeState.WaitingForController, host.State);
		Assert.Equal(before, attacher.Started.Count);
		Assert.NotEqual(BridgeError.AttachFailed, host.Status.LastError);

		attacher.Ending = false;
		WaitUntil(() => host.State == BridgeState.Running);
	}
}
