// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using Kopru.Core.Bluetooth;
using Kopru.Core.Bridge;
using Kopru.Core.Hid;
using Kopru.Core.Protocol;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;
using Xunit.Abstractions;

namespace Kopru.Core.Tests;

// The last input report again while the controller's next one is late over Bluetooth (InputPolls, discussion #44): both
// pads, on a clock the test moves; the thread and its timer in InputRepeatRealTimeTests.
public class InputRepeatTests(ITestOutputHelper output)
{
	private sealed class Clock : TimeProvider
	{
		public double Ms;

		public override long TimestampFrequency => 1_000_000;

		public override long GetTimestamp() => (long)Math.Round(Ms * 1000);
	}

	private const byte Released = 0x08, Cross = 0x28;

	// A pad with its clock, the reports the host got and when.
	private sealed class Rig : IDisposable
	{
		private readonly bool ds4;

		private uint sequence;

		public readonly Clock Clock = new();

		public readonly List<(double Ms, byte[] Report)> Got = [];

		public readonly List<string> Lines = [];

		public Rig(VirtualPadType type)
		{
			ds4 = type == VirtualPadType.DualShock4;
			Pad = ds4 ? new VirtualDualShock4(VirtualDualShock4.BusId, null, Clock) { Log = Lines.Add }
				: new VirtualDualSense(Identity(), VirtualDualSense.BusId, Clock) { Log = Lines.Add };
		}

		public IVirtualPad Pad { get; }

		public InputPolls Polls => Pad is VirtualDualShock4 d ? d.Polls : ((VirtualDualSense)Pad).Polls;

		public uint Poll()
		{
			uint s = ++sequence;
			Pad.Submit(new SubmitCommand(s, 0, UsbIpCodes.DirIn, 4, 0, 64, 0, -1, 1, new byte[8], [], []), r => Got.Add((Clock.Ms, r.Data)));
			return s;
		}

		public void Push(byte buttons, byte count, uint ticks = 0, short gyro = 0) => Pad.PushInput(Input(buttons, count, ticks, gyro));

		// Runs the clock to a time, as the pad's thread would: a look when one is due.
		public void Run(double untilMs)
		{
			while (true)
			{
				double due = Polls.Step();
				if (due > untilMs)
				{
					Clock.Ms = untilMs;
					return;
				}
				Clock.Ms = Math.Max(Clock.Ms, due);
			}
		}

		public byte Buttons(int i) => ds4 ? Got[i].Report[DualShock4Reports.Buttons0] : Got[i].Report[8];

		public int Count(int i) => ds4 ? Got[i].Report[DualShock4Reports.Buttons2] >> 2 : Got[i].Report[7];

		// A report without its counter.
		public byte[] Rest(int i)
		{
			byte[] r = [.. Got[i].Report];
			int at = ds4 ? DualShock4Reports.Buttons2 : 7;
			r[at] = (byte)(ds4 ? r[at] & 3 : 0);
			return r;
		}

		public void Dispose() => Pad.Dispose();
	}

	private static DeviceIdentity Identity() => DeviceIdentity.Create(BridgeTests.Device, BridgeTests.Configuration,
		[0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0xC0, 0x00], new Dictionary<int, string> { [1] = "Test" }, new Dictionary<byte, byte[]>());

	private static byte[] Input(byte buttons, byte count, uint ticks = 0, short gyro = 0)
	{
		byte[] r = new byte[UsbReports.InputSize];
		r[0] = UsbReports.InputId;
		r[1] = r[2] = r[3] = r[4] = 0x80;
		r[7] = count;
		r[8] = buttons;
		BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(16), gyro);
		BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(28), ticks);
		return r;
	}

	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void SteadyInput_GoesOutUnchanged_AndNothingIsRepeated(VirtualPadType type)
	{
		using Rig rig = new(type);
		VirtualDualShock4? ds4 = rig.Pad as VirtualDualShock4;
		rig.Poll();
		rig.Poll();
		for (int i = 0; i < 1000; i++)
		{
			byte[] sent = Input(i % 100 < 50 ? Cross : Released, (byte)i, (uint)(i * 4500), (short)i);
			rig.Pad.PushInput(sent);
			Assert.Equal(i + 1, rig.Got.Count);
			Assert.Equal(ds4 == null ? sent : DualShock4Reports.FromDualSense(sent, i, 0), rig.Got[i].Report);
			rig.Poll();
			// 1.5 ms apart, now and then 3.4.
			rig.Run(rig.Clock.Ms + (i % 20 == 0 ? 3.4 : 1.5));
		}
		Assert.Equal(1000, rig.Got.Count);
	}

	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void AGap_IsFilledAtASteadyRate_AndTheNextReportGoesOutAtOnce(VirtualPadType type)
	{
		using Rig rig = new(type);
		for (int i = 0; i < 20; i++)
		{
			rig.Poll();
		}
		rig.Push(Cross, 250, 3000, 77);
		rig.Run(50);
		Assert.Equal(Enumerable.Range(0, 15).Select(i => i * InputPolls.RepeatMs), rig.Got.Select(g => g.Ms));
		for (int i = 1; i < rig.Got.Count; i++)
		{
			// Buttons, sensor samples and their timestamp stay; only the counter moves on.
			Assert.Equal(rig.Rest(0), rig.Rest(i));
			Assert.Equal((rig.Count(0) + i) & (type == VirtualPadType.DualShock4 ? 0x3F : 0xFF), rig.Count(i));
		}

		rig.Clock.Ms = 50.3;
		rig.Push(Released, 251, 153000, 78);
		Assert.Equal(16, rig.Got.Count);
		Assert.Equal((50.3, Released), (rig.Got[15].Ms, rig.Buttons(15)));
		// The counter goes on from the repeats, and the next repeat is due a full wait after this report.
		Assert.Equal((rig.Count(14) + 1) & (type == VirtualPadType.DualShock4 ? 0x3F : 0xFF), rig.Count(15));
		rig.Run(53.7);
		Assert.Equal(16, rig.Got.Count);
		rig.Run(53.9);
		Assert.Equal((17, Released), (rig.Got.Count, rig.Buttons(16)));

		rig.Pad.Released();
		PadRequestLog.Flush(TimeSpan.FromSeconds(5));
		Assert.Contains("IN polls 20 ", rig.Lines[^1]);
		Assert.Contains("input reports 2 (+15 repeated), output", rig.Lines[^1]);
	}

	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void NoRepeats_BeforeTheFirstReport_WithoutAWaitingTransfer_OrPastTheLimit(VirtualPadType type)
	{
		using Rig rig = new(type);
		for (int i = 0; i < 100; i++)
		{
			rig.Poll();
		}
		rig.Run(500);
		Assert.Empty(rig.Got);

		rig.Push(Cross, 1);
		rig.Run(5000);
		Assert.InRange(rig.Got[^1].Ms, 500 + InputPolls.RepeatLimitMs - InputPolls.RepeatMs, 500 + InputPolls.RepeatLimitMs);
		Assert.Equal(1 + (int)(InputPolls.RepeatLimitMs / InputPolls.RepeatMs), rig.Got.Count);

		using Rig none = new(type);
		none.Poll();
		none.Push(Cross, 1);
		none.Run(20);
		Assert.Single(none.Got);
		Assert.Equal(double.PositiveInfinity, none.Polls.Step());
		// A poll that comes late in the gap is answered without another wait.
		none.Poll();
		none.Run(20);
		Assert.Equal((2, 20.0), (none.Got.Count, none.Got[^1].Ms));
	}

	[Theory]
	[InlineData(VirtualPadType.DualSense, "lost")]
	[InlineData(VirtualPadType.DualSense, "released")]
	[InlineData(VirtualPadType.DualSense, "disposed")]
	[InlineData(VirtualPadType.DualShock4, "lost")]
	[InlineData(VirtualPadType.DualShock4, "released")]
	[InlineData(VirtualPadType.DualShock4, "disposed")]
	public void NoRepeats_OnceTheControllerOrTheHostIsGone(VirtualPadType type, string how)
	{
		using Rig rig = new(type);
		for (int i = 0; i < 10; i++)
		{
			rig.Poll();
		}
		rig.Push(Cross, 1);
		rig.Run(9);
		Assert.Equal(3, rig.Got.Count);
		switch (how)
		{
			case "lost":
				((IInputRepeater)rig.Pad).InputLost();
				break;
			case "released":
				rig.Pad.Released();
				break;
			default:
				rig.Pad.Dispose();
				break;
		}
		rig.Poll();
		rig.Run(100);
		Assert.Equal(3, rig.Got.Count);
		rig.Push(Released, 2);
		rig.Run(105);
		// A controller or host that is back starts it again.
		Assert.Equal(how == "disposed" ? 3 : how == "lost" ? 5 : 4, rig.Got.Count);
	}

	// On the cable a report comes every 4 ms: none is repeated in between, only when one is really late. Back on
	// Bluetooth it is as before.
	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void OnTheCable_AReportEvery4Ms_IsNotRepeated_ALateOneIs(VirtualPadType type)
	{
		using Rig rig = new(type);
		Assert.InRange(Play(false), 700, 1000);
		Assert.Equal(0, Play(true));

		// 20 ms without a report, on the cable and then on Bluetooth.
		Assert.Equal([6.0, 12.0, 18.0], Gap(true));
		Assert.Equal([3.5, 7.0, 10.5, 14.0, 17.5], Gap(false));
		Assert.Equal(0, Play(true));

		// Repeats among 1000 reports 4 ms apart, up to 0.75 ms early or late.
		int Play(bool cable)
		{
			Random random = new(4);
			((IInputRepeater)rig.Pad).InputOverCable(cable);
			int before = rig.Got.Count;
			double start = rig.Clock.Ms;
			for (int i = 0; i < 1000; i++)
			{
				rig.Poll();
				rig.Poll();
				rig.Push(Cross, (byte)i);
				rig.Run(start + (i + 1) * 4 + (i == 999 ? 0 : 0.25 * random.Next(-3, 4)));
			}
			return rig.Got.Count - before - 1000;
		}

		double[] Gap(bool cable)
		{
			((IInputRepeater)rig.Pad).InputOverCable(cable);
			for (int i = 0; i < 10; i++)
			{
				rig.Poll();
			}
			int before = rig.Got.Count;
			double start = rig.Clock.Ms;
			rig.Push(Cross, 1);
			rig.Run(start + 20);
			return [.. rig.Got.Skip(before + 1).Select(g => Math.Round(g.Ms - start, 3))];
		}
	}

	// Between two polls: the state as it is now, at once; a press and its release are both seen, in order.
	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void ReportsBetweenTwoPolls_AnswerTheNextPollsAtOnce_AndAShortPressSurvives(VirtualPadType type)
	{
		using Rig rig = new(type);
		rig.Poll();
		rig.Push(Released, 1);
		rig.Push(Released, 2);
		rig.Push(Cross, 3);
		rig.Push(Cross, 4);
		rig.Push(Released, 5);
		rig.Push(Released, 6);
		Assert.Single(rig.Got);
		rig.Poll();
		rig.Poll();
		Assert.Equal([Released, Cross, Released], Enumerable.Range(0, rig.Got.Count).Select(rig.Buttons));
		Assert.Equal(type == VirtualPadType.DualShock4 ? [0, 3, 5] : [1, 4, 6], Enumerable.Range(0, 3).Select(rig.Count));
		rig.Poll();
		Assert.Equal(3, rig.Got.Count);

		// Nobody polled for a while: the state now, not the presses meanwhile.
		rig.Pad.Released();
		rig.Clock.Ms += 1000;
		rig.Push(Released, 7);
		rig.Push(Cross, 8);
		rig.Push(Released, 9);
		rig.Poll();
		rig.Poll();
		Assert.Equal((4, Released), (rig.Got.Count, rig.Buttons(3)));
	}

	// A transfer that waited long for its report: the host was there all the time, so a press right after is not dropped.
	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void AHostWhoseTransferWaitedLong_WasNotAway(VirtualPadType type)
	{
		using Rig rig = new(type);
		rig.Poll();
		rig.Clock.Ms = 1000;
		rig.Push(Released, 1);
		Press();
		Assert.Equal([Released, Cross, Released], Enumerable.Range(0, rig.Got.Count).Select(rig.Buttons));

		// The same when the transfer that waited was answered by a repeat.
		for (int i = 0; i < 3; i++)
		{
			rig.Poll();
		}
		rig.Clock.Ms = 2000;
		rig.Push(Released, 4);
		rig.Clock.Ms = 2150;
		rig.Polls.Step();
		rig.Clock.Ms = 2160;
		rig.Polls.Step();
		Assert.Equal(6, rig.Got.Count);
		rig.Clock.Ms = 2300;
		Press();
		Assert.Equal([Cross, Released], Enumerable.Range(6, rig.Got.Count - 6).Select(rig.Buttons));

		// Away for real since the last answer: the state now only.
		rig.Clock.Ms += InputPolls.RepeatLimitMs + 1;
		Press();
		Assert.Equal((9, Released), (rig.Got.Count, rig.Buttons(8)));

		// A press between two polls.
		void Press()
		{
			rig.Push(Cross, 2);
			rig.Push(Released, 3);
			rig.Clock.Ms += 1;
			rig.Poll();
			rig.Poll();
		}
	}

	[Fact]
	public void Unlink_TakesAWaitingTransferAway_AndItIsNeverRepeatedTo()
	{
		using Rig rig = new(VirtualPadType.DualSense);
		rig.Poll();
		uint second = rig.Poll();
		rig.Push(Cross, 1);
		Assert.True(rig.Pad.Unlink(second));
		Assert.False(rig.Pad.Unlink(second));
		rig.Run(100);
		Assert.Single(rig.Got);
	}

	// Through the bridge: it counts the controller's reports only, and tells the pad when the controller or itself is gone.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Bridge_CountsNoRepeats_AndEndsThemWithTheControllerOrItself(bool lost)
	{
		using Rig rig = new(VirtualPadType.DualSense);
		RemovableLink link = new(new ConcurrentQueue<string>(), "a");
		using BluetoothSession session = new(link);
		using ControllerBridge bridge = new(session, rig.Pad);
		session.Start();
		for (int i = 0; i < 10; i++)
		{
			rig.Poll();
		}
		link.Feed(RemovableLink.Input(0x05, buttons: Cross));
		Assert.True(SpinWait.SpinUntil(() => bridge.Inputs == 1, 5000));
		rig.Run(8);
		Assert.Equal(3, rig.Got.Count);
		Assert.Equal(1, bridge.Inputs);
		if (lost)
		{
			link.Remove();
			Assert.True(SpinWait.SpinUntil(() => double.IsPositiveInfinity(rig.Polls.Step()), 5000));
		}
		else
		{
			bridge.Dispose();
		}
		rig.Run(100);
		Assert.Equal(3, rig.Got.Count);
	}

	// The bridge tells the pad which link each report came over, also when it changes during a session.
	[Fact]
	public void Bridge_FollowsTheLinkBetweenCableAndBluetooth()
	{
		using Rig rig = new(VirtualPadType.DualSense);
		FakeLink bluetooth = new(), usb = new(Transport.Usb, UsbReports.OutputSize);
		using BluetoothSession session = new(bluetooth);
		using ControllerBridge bridge = new(session, rig.Pad);
		session.Start();
		for (int i = 0; i < 100; i++)
		{
			rig.Poll();
		}
		Assert.Equal(InputPolls.RepeatMs, FirstRepeat(bluetooth, FakeLink.Input(0, 1)));
		session.AttachWired(usb);
		Assert.Equal(InputPolls.CableRepeatMs, FirstRepeat(usb, Input(Released, 2)));
		Assert.True(session.DetachWired("test"));
		Assert.Equal(InputPolls.RepeatMs, FirstRepeat(bluetooth, FakeLink.Input(0, 3)));

		// How long after a report from that link it is repeated.
		double FirstRepeat(FakeLink link, byte[] report)
		{
			long inputs = bridge.Inputs;
			int before = rig.Got.Count;
			double start = rig.Clock.Ms;
			link.Feed(report);
			Assert.True(SpinWait.SpinUntil(() => bridge.Inputs == inputs + 1, 5000));
			rig.Run(start + 10);
			return rig.Got[before + 1].Ms - start;
		}
	}

	// Games integrate the gyro over the sensor timestamp: the turn is the same with and without repeats.
	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void Repeats_AddNoTurnToTheGyro(VirtualPadType type)
	{
		(double without, _) = Turn(false);
		(double with, int repeats) = Turn(true);
		Assert.True(repeats > 50, $"{repeats} repeats");
		Assert.NotEqual(0, without);
		Assert.Equal(without, with);

		(double, int) Turn(bool repeat)
		{
			using Rig rig = new(type);
			uint ticks = uint.MaxValue - 40_000;
			for (int i = 0; i < 400; i++)
			{
				for (int p = 0; p < 6; p++)
				{
					rig.Poll();
				}
				rig.Push(Released, (byte)i, ticks, (short)(1000 + 700 * Math.Sin(i / 9.0)));
				double gap = i % 10 == 9 ? 18 : 1.5;
				ticks += (uint)(gap * 3000);
				if (repeat)
				{
					rig.Run(rig.Clock.Ms + gap);
				}
				else
				{
					rig.Clock.Ms += gap;
				}
			}
			bool ds4 = type == VirtualPadType.DualShock4;
			double turn = 0;
			for (int i = 1; i < rig.Got.Count; i++)
			{
				byte[] a = rig.Got[i - 1].Report, b = rig.Got[i].Report;
				double dt = ds4 ? (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(10)) - BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(10)))
					: BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(28)) - BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(28));
				turn += dt * BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(ds4 ? 13 : 16));
			}
			return (turn, rig.Got.Count - 400);
		}
	}

	// A game that reads once a frame and takes "no new report" for "released", with gaps like the log in #44 (1 % of the
	// reports 13-18 ms late, two over 50 ms in the minute). Cross is held for 400 ms, released for 200 ms, 100 times.
	[Theory]
	[InlineData(VirtualPadType.DualSense, 120)]
	[InlineData(VirtualPadType.DualSense, 240)]
	[InlineData(VirtualPadType.DualShock4, 120)]
	[InlineData(VirtualPadType.DualShock4, 240)]
	public void AGameReadingOncePerFrame_SeesEachPressOnce(VirtualPadType type, int fps)
	{
		(int before, int emptyBefore, _) = Play(false);
		(int after, int emptyAfter, int repeats) = Play(true);
		output.WriteLine($"{type} {fps} fps: false presses {before} -> {after}, frames without a report {emptyBefore} -> {emptyAfter}, repeats {repeats}");
		Assert.True(before > 50, $"{before} false presses without repeats");
		Assert.InRange(after, 0, before / 50);

		(int False, int Empty, int Repeats) Play(bool repeat)
		{
			using Rig rig = new(type);
			Random random = new(44);
			const double Tick = 0.05;
			double nextReport = 0, nextFrame = 7, nextLook = 0;
			int reports = 0, read = 0, answered = 0, presses = 0, empty = 0;
			bool down = false;
			Queue<double> polls = new([0.0, 0.0]);
			for (int t = 0; t < 60_000 / Tick; t++)
			{
				double now = t * Tick;
				rig.Clock.Ms = now;
				// The host queues a transfer again in the next 1 ms frame after it was answered.
				while (polls.Count > 0 && polls.Peek() <= now)
				{
					polls.Dequeue();
					rig.Poll();
				}
				if (now >= nextReport)
				{
					rig.Push(now % 600 < 400 ? Cross : Released, (byte)reports++, (uint)(now * 3000));
					nextReport = now + (reports is 9000 or 21000 ? 55 : random.NextDouble() < 0.01 ? 13 + 5 * random.NextDouble() : 1 + random.NextDouble());
				}
				if (repeat && now >= nextLook)
				{
					// The timer is up to 0.6 ms late.
					double due = rig.Polls.Step();
					nextLook = (double.IsPositiveInfinity(due) ? now : due) + 0.6 * random.NextDouble();
				}
				for (; answered < rig.Got.Count; answered++)
				{
					polls.Enqueue(Math.Floor(now) + 1);
				}
				if (now >= nextFrame)
				{
					nextFrame += 1000.0 / fps;
					bool pressed = rig.Got.Count > read && rig.Buttons(rig.Got.Count - 1) == Cross;
					empty += rig.Got.Count == read ? 1 : 0;
					read = rig.Got.Count;
					presses += pressed && !down ? 1 : 0;
					down = pressed;
				}
			}
			return (presses - 100, empty, rig.Got.Count - reports);
		}
	}
}

// The same with the pad's own thread and timer.
[Trait("Category", "RealTime")]
[Collection("RealTime")]
public class InputRepeatRealTimeTests(ITestOutputHelper output)
{
	[Theory]
	[InlineData(VirtualPadType.DualSense)]
	[InlineData(VirtualPadType.DualShock4)]
	public void AGap_IsFilledByThePadsThread_AndItStopsWithDispose(VirtualPadType type)
	{
		// Two pads at once: each repeats its own report.
		using IVirtualPad pad = Make(type), other = Make(type);
		ConcurrentQueue<(long At, byte[] Report)> got = new(), otherGot = new();
		Poll(pad, got, 200);
		Poll(other, otherGot, 200);
		byte[] report = new byte[UsbReports.InputSize];
		report[0] = UsbReports.InputId;
		report[8] = 0x28;
		long start = Stopwatch.GetTimestamp();
		pad.PushInput(report);
		report[8] = 0x48;
		other.PushInput(report);
		Thread.Sleep(100);
		pad.Dispose();
		double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
		int count = got.Count;
		Thread.Sleep(50);
		Assert.Equal(count, got.Count);
		int buttons = type == VirtualPadType.DualShock4 ? DualShock4Reports.Buttons0 : 8;
		Assert.All(got, g => Assert.Equal(0x28, g.Report[buttons]));
		Assert.All(otherGot, g => Assert.Equal(0x48, g.Report[buttons]));
		double[] gaps = [.. got.Zip(got.Skip(1), (a, b) => (b.At - a.At) * 1000.0 / Stopwatch.Frequency).Order()];
		output.WriteLine($"{count} reports, gaps {gaps[0]:F2} / {gaps[gaps.Length / 2]:F2} / {gaps[^1]:F2} ms");
		// Never faster than the rate, however long the sleep really took on a busy PC (no burst after a stall).
		Assert.InRange(count, 10, 2 + ms / InputPolls.RepeatMs);
		Assert.InRange(gaps[gaps.Length / 2], 3, 6);
	}

	private static IVirtualPad Make(VirtualPadType type) => type == VirtualPadType.DualShock4 ? new VirtualDualShock4()
		: new VirtualDualSense(DeviceIdentity.Create(BridgeTests.Device, BridgeTests.Configuration, [0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0xC0, 0x00],
			new Dictionary<int, string> { [1] = "Test" }, new Dictionary<byte, byte[]>()));

	private static void Poll(IVirtualPad pad, ConcurrentQueue<(long, byte[])> got, int count)
	{
		for (uint i = 1; i <= count; i++)
		{
			pad.Submit(new SubmitCommand(i, 0, UsbIpCodes.DirIn, 4, 0, 64, 0, -1, 1, new byte[8], [], []), r => got.Enqueue((Stopwatch.GetTimestamp(), r.Data)));
		}
	}
}
