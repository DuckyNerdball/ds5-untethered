// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Kopru.Core.UsbIp;

namespace Kopru.Core.Virtual;

// How well a pad's OUT isochronous streams (game audio) kept up: transfers completed, how often the host's next transfer
// came after its frame (HostLate, worst HostWorstMs), how much of that it caught up and how much was lost (longer than
// IsoFrameClock.MaxCatchUpFrames), and how often our own completions ran later than SlowCompletionMs (worst
// CompletionWorstMs), which makes the host late in turn.
public record struct IsoTiming(long Completions, long HostLate, long HostWorstMs, long CaughtUpMs, long LostMs, long SlowCompletions, double CompletionWorstMs);

// Completes a virtual pad's isochronous transfers on a 1 ms frame clock, as a real bus would: consecutive transfers get
// consecutive frames and each completes when its last frame is due. Shared by the pads with USB audio (DualSense,
// DualShock 4). One background thread per pad, started with the pad: starting it on the first transfer would delay that
// submit by the thread start, and the next transfer would then be late and lose its contiguous start frame. It waits
// without a timer while nothing is scheduled.
//
// A real bus goes on without a late host, and what the host could not send in time is never played. Here nothing forces
// that: an OUT stream (game audio) that is up to MaxCatchUpFrames late keeps its contiguous frames, so its transfers
// complete at once until the host has caught up, and the audio arrives late instead of never (issue #37).
internal sealed class IsoFrameClock : IDisposable
{
	// How late an OUT transfer may be (1 ms frames) and still follow the one before it; later than this, the stream starts
	// again from now. The speaker's buffer has room for a burst of this length on top of its cushion.
	public const int MaxCatchUpFrames = 100;

	// Our own completions later than this are counted (IsoTiming.SlowCompletions).
	public const double SlowCompletionMs = 5;

	// A stream this late was not late but paused: the host simply sent nothing (IsoTiming does not count it).
	private const int PausedFrames = 1000;

	private readonly object gate = new();

	// Scheduled completions, in due order (guarded by gate).
	private readonly List<IsoCompletion> scheduled = [];

	// Completions taken out as due (only touched by the iso thread).
	private readonly List<IsoCompletion> due = [];

	// Set when the iso thread should look again: something scheduled earlier than it waits for, or disposal.
	private readonly AutoResetEvent wake = new(false);

	private readonly TimeProvider time;

	private readonly long started;

	private readonly Thread thread;

	// Read when the first transfer is scheduled; null = Bluetooth.PreciseWait.Create.
	private readonly Func<Func<Bluetooth.IPreciseWait>?> waitFactory;

	// The due time the iso thread waits for (NowMs; +inf while nothing is scheduled). Guarded by gate.
	private double waitingFor = double.PositiveInfinity;

	private long wakeups;

	private long? frameBase;

	// Where each stream's next transfer follows on (guarded by gate). Paused: the host stopped the stream since, so the next
	// transfer is a new start and has nothing to catch up on.
	private readonly Dictionary<(uint Endpoint, uint Direction), (long Next, bool Paused)> streams = [];

	// The OUT streams' timing since ReadTiming, and the frames the host is behind just now (guarded by gate).
	private IsoTiming timing;
	private long behind;

	private volatile bool disposed;

	private sealed record IsoCompletion(uint Sequence, uint Endpoint, uint Direction, double DueMs, Action<SubmitResult> Complete, SubmitResult Result);

	// time: tests replace it (with a wait that follows it).
	public IsoFrameClock(string threadName, Func<Func<Bluetooth.IPreciseWait>?> waitFactory, TimeProvider? time = null)
	{
		this.waitFactory = waitFactory;
		this.time = time ?? TimeProvider.System;
		started = this.time.GetTimestamp();
		thread = new Thread(Loop) { Name = threadName, IsBackground = true, Priority = ThreadPriority.Highest };
		thread.Start();
	}

	private double NowMs => time.GetElapsedTime(started).TotalMilliseconds;

	// Times the iso thread woke up: once per due completion, none while nothing is scheduled.
	public long Wakeups => Interlocked.Read(ref wakeups);

	// An OUT transfer (game audio): every packet done in full; data is the caller's to use.
	public void ScheduleOut(SubmitCommand command, Action<SubmitResult> complete)
	{
		IsoPacket[] done = new IsoPacket[command.Packets.Length];
		for (int i = 0; i < done.Length; i++)
		{
			done[i] = command.Packets[i] with { ActualLength = command.Packets[i].Length, Status = 0 };
		}
		int startFrame = NextFrames(command, true, out double dueMs);
		Schedule(command, dueMs, complete, new SubmitResult(0, command.Length, [], startFrame, done));
	}

	// An IN transfer (microphone): each packet gets up to bytesPerFrame bytes; fill writes the samples (or leaves silence).
	public void ScheduleIn(SubmitCommand command, Action<SubmitResult> complete, int bytesPerFrame, Action<byte[]>? fill)
	{
		IsoPacket[] done = new IsoPacket[command.Packets.Length];
		int offset = 0;
		for (int i = 0; i < done.Length; i++)
		{
			int actual = Math.Min(bytesPerFrame, command.Packets[i].Length);
			done[i] = command.Packets[i] with { ActualLength = actual, Status = 0 };
			offset += actual;
		}
		byte[] data = new byte[offset];
		try
		{
			fill?.Invoke(data);
		}
		catch (Exception)
		{
			Array.Clear(data);
		}
		int startFrame = NextFrames(command, false, out double dueMs);
		Schedule(command, dueMs, complete, new SubmitResult(0, offset, data, startFrame, done));
	}

	public bool Unlink(uint sequence)
	{
		lock (gate)
		{
			int at = scheduled.FindIndex(c => c.Sequence == sequence);
			if (at < 0)
			{
				return false;
			}
			// A host cancels a stream's transfers when it stops the stream.
			Pause(scheduled[at].Endpoint, scheduled[at].Direction);
			scheduled.RemoveAt(at);
			return true;
		}
	}

	// The host stopped or restarted a stream (another alternate setting): its next transfer starts from now.
	public void Pause(uint endpoint, uint direction)
	{
		lock (gate)
		{
			if (streams.TryGetValue((endpoint, direction), out (long Next, bool Paused) stream))
			{
				streams[(endpoint, direction)] = (stream.Next, true);
			}
		}
	}

	// How well the OUT streams kept up since the last call (diagnostics).
	public IsoTiming ReadTiming()
	{
		lock (gate)
		{
			IsoTiming result = timing;
			timing = default;
			return result;
		}
	}

	// The host let go: pending transfers are dropped and the next one starts a new frame count.
	public void Reset()
	{
		lock (gate)
		{
			scheduled.Clear();
			frameBase = null;
			streams.Clear();
			behind = 0;
		}
	}

	public void Dispose()
	{
		disposed = true;
		wake.Set();
		thread.Join(500);
	}

	// Consecutive transfers on each endpoint get consecutive frames; a gap (the host was late) starts again from now, with
	// catchUp only when it is longer than MaxCatchUpFrames or the stream was paused.
	private int NextFrames(SubmitCommand command, bool catchUp, out double dueMs)
	{
		lock (gate)
		{
			double now = NowMs;
			frameBase ??= (long)now - command.StartFrame;
			long current = (long)now - frameBase.Value;
			var key = (command.Endpoint, command.Direction);
			bool known = streams.TryGetValue(key, out (long Next, bool Paused) stream);
			long start = Math.Max(stream.Next, current);
			long late = current - stream.Next;
			if (catchUp && known && !stream.Paused && late < PausedFrames)
			{
				if (late > 0 && late <= MaxCatchUpFrames)
				{
					start = stream.Next;
				}
				CountSubmit(late);
			}
			else if (catchUp)
			{
				behind = 0;
			}
			long end = start + command.Packets.Length;
			streams[key] = (end, false);
			// A late transfer is due now, not in the past: that keeps the completions in order and their lateness ours.
			dueMs = Math.Max(frameBase.Value + end, now);
			return (int)start;
		}
	}

	// One OUT transfer, late by so many frames (0 or less: in time). A host that falls behind counts once until it has
	// caught up or the stream starts again from now. Caller holds gate.
	private void CountSubmit(long late)
	{
		if (late <= 0)
		{
			timing.CaughtUpMs += behind;
			behind = 0;
			return;
		}
		if (behind == 0)
		{
			timing.HostLate++;
		}
		behind = Math.Max(behind, late);
		timing.HostWorstMs = Math.Max(timing.HostWorstMs, late);
		if (late > MaxCatchUpFrames)
		{
			timing.LostMs += late;
			behind = 0;
		}
	}

	private void Schedule(SubmitCommand command, double dueMs, Action<SubmitResult> complete, SubmitResult result)
	{
		bool earlier;
		lock (gate)
		{
			// Usually appended (consecutive transfers get later frames).
			int at = scheduled.Count;
			while (at > 0 && scheduled[at - 1].DueMs > dueMs)
			{
				at--;
			}
			scheduled.Insert(at, new IsoCompletion(command.Sequence, command.Endpoint, command.Direction, dueMs, complete, result));
			earlier = dueMs < waitingFor;
			if (earlier)
			{
				waitingFor = dueMs;
			}
		}
		if (earlier)
		{
			wake.Set();
		}
	}

	// Completes scheduled transfers when they are due: waits for the earliest due time (high-resolution timer), or without
	// a timer while nothing is scheduled. Allocates nothing per pass.
	private void Loop()
	{
		Bluetooth.IPreciseWait? wait = null;
		try
		{
			Passes(ref wait);
		}
		finally
		{
			wait?.Dispose();
		}
	}

	private void Passes(ref Bluetooth.IPreciseWait? wait)
	{
		while (!disposed)
		{
			double dueMs;
			lock (gate)
			{
				double now = NowMs;
				int taken = 0;
				while (taken < scheduled.Count && scheduled[taken].DueMs <= now)
				{
					IsoCompletion c = scheduled[taken];
					due.Add(c);
					taken++;
					if (c.Direction == UsbIpCodes.DirOut)
					{
						timing.Completions++;
						timing.SlowCompletions += now - c.DueMs > SlowCompletionMs ? 1 : 0;
						timing.CompletionWorstMs = Math.Max(timing.CompletionWorstMs, now - c.DueMs);
					}
				}
				scheduled.RemoveRange(0, taken);
				dueMs = scheduled.Count > 0 ? scheduled[0].DueMs : double.PositiveInfinity;
				waitingFor = dueMs;
			}
			foreach (IsoCompletion c in due)
			{
				c.Complete(c.Result);
			}
			due.Clear();
			if (double.IsPositiveInfinity(dueMs))
			{
				wait?.Idle();
				wake.WaitOne();
			}
			else
			{
				wait ??= Bluetooth.PreciseWait.CreateOrFallback(waitFactory);
				long at = Stopwatch.GetTimestamp() + (long)((dueMs - NowMs) * Stopwatch.Frequency / 1000);
				wait.WaitUntil(at, false, wake);
			}
			Interlocked.Increment(ref wakeups);
		}
	}
}
