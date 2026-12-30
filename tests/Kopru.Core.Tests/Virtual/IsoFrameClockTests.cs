// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using Kopru.Core.Bluetooth;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;
using Xunit;

namespace Kopru.Core.Tests;

// The virtual bus's frames when the host is late (issue #37: game audio lost on a busy PC), in simulated time.
public sealed class IsoFrameClockTests : IDisposable
{
	private const uint Speaker = 1, Mic = 2;

	// Milliseconds that only move when the test says so.
	private sealed class ManualMs : TimeProvider
	{
		private long now = 5000;

		public AutoResetEvent Moved { get; } = new(false);

		public override long TimestampFrequency => 1000;

		public override long GetTimestamp() => Interlocked.Read(ref now);

		public void Advance(int ms)
		{
			Interlocked.Add(ref now, ms);
			Moved.Set();
		}
	}

	// Waits until the time was moved (the clock then looks what is due).
	private sealed class ManualWait(ManualMs time) : IPreciseWait
	{
		public bool HighResolution => true;

		public bool WaitUntil(long timestamp, bool spinFinal, WaitHandle? wake = null) => WaitHandle.WaitAny([wake!, time.Moved]) == 1;

		public void Idle()
		{
		}

		public void Dispose()
		{
		}
	}

	private readonly ManualMs time = new();

	private readonly IsoFrameClock clock;

	private readonly ConcurrentQueue<(uint Sequence, int Start)> done = new();

	private uint sequence;

	public IsoFrameClockTests()
	{
		clock = new IsoFrameClock("Test frames", () => () => new ManualWait(time), time);
	}

	public void Dispose() => clock.Dispose();

	private uint Submit(uint endpoint = Speaker, int frames = 10)
	{
		uint seq = ++sequence;
		IsoPacket[] packets = Enumerable.Range(0, frames).Select(i => new IsoPacket(i * 4, 4, 0, 0)).ToArray();
		bool isIn = endpoint == Mic;
		SubmitCommand command = new(seq, 0, isIn ? UsbIpCodes.DirIn : UsbIpCodes.DirOut, endpoint, 0, frames * 4, 0, frames, 1, new byte[8], isIn ? [] : new byte[frames * 4], packets);
		if (isIn)
		{
			clock.ScheduleIn(command, r => done.Enqueue((seq, r.StartFrame)), 4, null);
		}
		else
		{
			clock.ScheduleOut(command, r => done.Enqueue((seq, r.StartFrame)));
		}
		return seq;
	}

	// The start frame of a transfer, once it completed.
	private int Completed(uint seq)
	{
		Assert.True(SpinWait.SpinUntil(() => done.Any(d => d.Sequence == seq), 5000), $"transfer {seq} did not complete");
		return done.First(d => d.Sequence == seq).Start;
	}

	private void AssertPending(uint seq)
	{
		Thread.Sleep(30);
		Assert.DoesNotContain(done, d => d.Sequence == seq);
	}

	[Theory]
	[InlineData(60)]
	[InlineData(IsoFrameClock.MaxCatchUpFrames)]
	public void LateHost_KeepsItsFrames_AndCatchesUpAtOnce(int late)
	{
		uint first = Submit();
		time.Advance(10);
		Assert.Equal(0, Completed(first));

		// The host sends nothing for a while, then goes on: every late transfer completes without the clock moving.
		time.Advance(late);
		for (int frame = 10; frame + 10 <= 10 + late; frame += 10)
		{
			Assert.Equal(frame, Completed(Submit()));
		}
		// Caught up: the next one is due when its last frame is.
		uint next = Submit();
		AssertPending(next);
		time.Advance(10);
		Assert.Equal(10 + late, Completed(next));

		IsoTiming timing = clock.ReadTiming();
		Assert.Equal((1L, (long)late, (long)late, 0L), (timing.HostLate, timing.HostWorstMs, timing.CaughtUpMs, timing.LostMs));
		Assert.Equal(default, clock.ReadTiming());
	}

	[Fact]
	public void HostLaterThanTheBound_StartsAgainFromNow()
	{
		Completed(FirstTransfer());
		time.Advance(IsoFrameClock.MaxCatchUpFrames + 1);

		uint next = Submit();
		AssertPending(next); // not a burst
		time.Advance(10);

		Assert.Equal(10 + IsoFrameClock.MaxCatchUpFrames + 1, Completed(next));
		IsoTiming timing = clock.ReadTiming();
		Assert.Equal((1L, 0L, IsoFrameClock.MaxCatchUpFrames + 1L), (timing.HostLate, timing.CaughtUpMs, timing.LostMs));
	}

	[Fact]
	public void PausedStream_StartsFromNow()
	{
		Completed(FirstTransfer());
		clock.Pause(Speaker, UsbIpCodes.DirOut);
		time.Advance(60);

		uint next = Submit();
		AssertPending(next);
		time.Advance(10);

		Assert.Equal(70, Completed(next));
		Assert.Equal(0, clock.ReadTiming().HostLate);
		// Running again: the stream after it catches up as before.
		time.Advance(30);
		Assert.Equal(80, Completed(Submit()));
	}

	[Fact]
	public void CancelledTransfers_AreAPause()
	{
		uint first = Submit(), second = Submit();
		time.Advance(5);
		Assert.True(clock.Unlink(second));
		Assert.True(clock.Unlink(first));
		Assert.False(clock.Unlink(first));
		time.Advance(60);

		uint next = Submit();
		time.Advance(10);

		Assert.Equal(65, Completed(next));
		Assert.Single(done);
	}

	[Fact]
	public void LateMicrophoneTransfer_StartsFromNow()
	{
		uint first = Submit(Mic);
		time.Advance(10);
		Completed(first);
		time.Advance(60);

		uint next = Submit(Mic);
		AssertPending(next);
		time.Advance(10);

		Assert.Equal(70, Completed(next));
		Assert.Equal(default, clock.ReadTiming()); // counts the game's audio only
	}

	[Fact]
	public void OwnLateCompletions_AreCountedApart()
	{
		uint first = Submit();
		time.Advance(10 + 7); // the clock's own thread gets to run 7 ms late
		Completed(first);

		IsoTiming timing = clock.ReadTiming();
		Assert.Equal((1L, 1L, 7.0, 0L), (timing.Completions, timing.SlowCompletions, timing.CompletionWorstMs, timing.HostLate));
	}

	[Fact]
	public void Completions_RunAtTheHighestPriority()
	{
		ThreadPriority? priority = null;
		SubmitCommand command = new(1, 0, UsbIpCodes.DirOut, Speaker, 0, 4, 0, 1, 1, new byte[8], new byte[4], [new IsoPacket(0, 4, 0, 0)]);
		clock.ScheduleOut(command, _ => priority = Thread.CurrentThread.Priority);
		time.Advance(1);
		Assert.True(SpinWait.SpinUntil(() => priority != null, 5000));
		Assert.Equal(ThreadPriority.Highest, priority);
	}

	private uint FirstTransfer()
	{
		uint first = Submit();
		time.Advance(10);
		return first;
	}
}
