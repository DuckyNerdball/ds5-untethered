// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Kopru.Core.UsbIp;

namespace Kopru.Core.Virtual;

// The host's waiting interrupt IN transfers and the input reports that answer them (DualSense, DualShock 4).
//
// A real pad on USB answers every poll, about each 4 ms, whether something changed or not; Bluetooth reports come
// unevenly, now and then 10-50 ms apart. A game may take a frame without a report for "everything released" and count a
// held button twice (discussion #44). So a transfer that has waited RepeatMs since the last answer gets the last report
// again. In a repeat only the report counter moves on (later reports are shifted along, so it never goes back): the
// sensor samples and their timestamp stay, so a game that integrates the gyro over the timestamp adds nothing for the
// repeat, and the whole gap with the next real report, as without repeats.
//
// Repeats never hold up a real report: one that finds no transfer waiting answers the next one at once. They stop
// RepeatLimitMs after the last real report, when the controller is lost and when the host lets go.
internal sealed class InputPolls : IDisposable
{
	// Both real pads answer every 4 ms on USB: the DualSense's bInterval 6 (high speed) is 4 ms, and Windows polls the
	// DualShock 4's 5 ms (full speed) at the next lower power of two. Half a millisecond less, because the timer wakes up
	// to 0.58 ms late (p99, see PreciseWait) and a frame at 240 fps is only 4.17 ms. Bluetooth reports normally come every
	// 1.3-1.8 ms, so nothing is repeated on a good link.
	public const double RepeatMs = 3.5;

	// The same while the controller is on the cable: its reports come every 4 ms, so RepeatMs would put a repeat between
	// any two of them. Only one that is really late is worth a repeat there.
	public const double CableRepeatMs = 6;

	// Longer silence is no late report any more: a held button or stick must not run on. From then on the game sees none.
	public const double RepeatLimitMs = 200;

	// Reports kept for a host that is not polling just now: the newest, and before it those whose buttons would go unseen.
	private const int MaxUnseen = 4;

	private readonly record struct Poll(uint Sequence, Action<SubmitResult> Complete);

	// Held while a transfer completes too, so a repeat can never overtake (and undo) a newer report. Completing only hands
	// the answer to the socket.
	private readonly object gate = new();

	private readonly Queue<Poll> waiting = new();

	// Real reports no transfer has carried yet, oldest first. Empty whenever a transfer waits.
	private readonly List<byte[]> unseen = [];

	private readonly string threadName;

	private readonly Action<byte[], int> advanceCounter;

	private readonly Func<byte[], int> buttons;

	private readonly PadRequestLog requests;

	private readonly Func<Func<Bluetooth.IPreciseWait>?> waitFactory;

	private readonly TimeProvider time;

	private readonly long started;

	private readonly AutoResetEvent wake = new(false);

	// Started with the first transfer that may need a repeat; null before (and in tests that call Step themselves).
	private Thread? thread;

	private readonly bool threaded;

	// The last answer (null: no real report yet), the counter's shift by the repeats so far, and when (NowMs) the last
	// answer and the last real report came and when the host last polled or had a transfer waiting.
	private byte[]? last;
	private int shift;
	private double answeredMs, realMs, polledMs = double.NegativeInfinity;

	// RepeatMs, or CableRepeatMs while the controller is on the cable.
	private double repeatMs = RepeatMs;

	// The thread waits without a timer: nothing to repeat.
	private bool idle = true;

	private bool disposed;

	// advanceCounter: moves a report's counter on; buttons: a report's buttons, to compare; waitFactory: as IsoFrameClock.
	public InputPolls(string threadName, Action<byte[], int> advanceCounter, Func<byte[], int> buttons, PadRequestLog requests,
		Func<Func<Bluetooth.IPreciseWait>?> waitFactory, TimeProvider? time = null, bool threaded = true)
	{
		this.threadName = threadName;
		this.advanceCounter = advanceCounter;
		this.buttons = buttons;
		this.requests = requests;
		this.waitFactory = waitFactory;
		this.time = time ?? TimeProvider.System;
		this.threaded = threaded;
		started = this.time.GetTimestamp();
	}

	private double NowMs => time.GetElapsedTime(started).TotalMilliseconds;

	// An interrupt IN transfer from the host.
	public void Submit(uint sequence, Action<SubmitResult> complete)
	{
		lock (gate)
		{
			double now = NowMs;
			// A host that was away (no game had the pad open) gets the state as it is, not old presses.
			if (now - polledMs > RepeatLimitMs && unseen.Count > 1)
			{
				unseen.RemoveRange(0, unseen.Count - 1);
			}
			polledMs = now;
			if (unseen.Count > 0)
			{
				byte[] report = unseen[0];
				unseen.RemoveAt(0);
				Answer(new Poll(sequence, complete), report, now);
				return;
			}
			waiting.Enqueue(new Poll(sequence, complete));
			WakeForRepeats();
		}
	}

	// Whether the controller's reports come over the cable from now on. A wait under way is not cut short.
	public void InputOverCable(bool cable)
	{
		lock (gate)
		{
			repeatMs = cable ? CableRepeatMs : RepeatMs;
		}
	}

	// A real report from the controller; the array is kept.
	public void Push(byte[] report)
	{
		lock (gate)
		{
			if (disposed)
			{
				return;
			}
			double now = NowMs;
			realMs = now;
			if (shift != 0)
			{
				advanceCounter(report, shift);
			}
			if (waiting.Count > 0)
			{
				Answer(waiting.Dequeue(), report, now);
				WakeForRepeats();
				return;
			}
			int count = unseen.Count;
			if (count > 0 && (count == MaxUnseen || !ButtonsWouldGoUnseen(report)))
			{
				unseen[^1] = report;
			}
			else
			{
				unseen.Add(report);
			}
		}
	}

	public bool Unlink(uint sequence)
	{
		lock (gate)
		{
			int before = waiting.Count;
			for (int i = 0; i < before; i++)
			{
				Poll poll = waiting.Dequeue();
				if (poll.Sequence != sequence)
				{
					waiting.Enqueue(poll);
				}
			}
			return waiting.Count < before;
		}
	}

	// The controller is gone: nothing more until its next real report.
	public void InputLost()
	{
		lock (gate)
		{
			last = null;
			unseen.Clear();
		}
	}

	// The host let go: its transfers are dropped too.
	public void Reset()
	{
		lock (gate)
		{
			waiting.Clear();
			InputLost();
		}
	}

	public void Dispose()
	{
		lock (gate)
		{
			disposed = true;
			Reset();
			wake.Set();
		}
		thread?.Join(500);
	}

	// The newest unseen report has buttons that neither the one before it nor the next one has: a short press or release.
	private bool ButtonsWouldGoUnseen(byte[] next)
	{
		int newest = buttons(unseen[^1]);
		byte[]? before = unseen.Count > 1 ? unseen[^2] : last;
		return newest != buttons(next) && (before == null || newest != buttons(before));
	}

	private void Answer(Poll poll, byte[] report, double now)
	{
		last = report;
		answeredMs = polledMs = now;
		requests.InputDelivered();
		poll.Complete(SubmitResult.In(report));
	}

	// Caller holds gate.
	private void WakeForRepeats()
	{
		if (!idle || !threaded || waiting.Count == 0 || last == null || NowMs - realMs > RepeatLimitMs)
		{
			return;
		}
		idle = false;
		if (thread == null)
		{
			thread = new Thread(Loop) { Name = threadName, IsBackground = true, Priority = ThreadPriority.Highest };
			thread.Start();
		}
		else
		{
			wake.Set();
		}
	}

	// Answers the oldest waiting transfer with the last report when that is due; returns when to look again (NowMs, +inf:
	// when WakeForRepeats says so). A newer report meanwhile needs no wake-up: the look finds it and waits on.
	internal double Step()
	{
		lock (gate)
		{
			double now = NowMs, due = answeredMs + repeatMs;
			if (last == null || Math.Max(now, due) - realMs > RepeatLimitMs || (now >= due && waiting.Count == 0))
			{
				idle = true;
				return double.PositiveInfinity;
			}
			if (now < due)
			{
				return due;
			}
			byte[] repeat = (byte[])last.Clone();
			advanceCounter(repeat, 1);
			shift++;
			last = repeat;
			// On the grid while the thread is on time; after a stall from now, not a burst.
			answeredMs = now - due < repeatMs ? due : now;
			polledMs = now;
			requests.InputRepeated();
			waiting.Dequeue().Complete(SubmitResult.In(repeat));
			return answeredMs + repeatMs;
		}
	}

	private void Loop()
	{
		Bluetooth.IPreciseWait? wait = null;
		try
		{
			while (!Volatile.Read(ref disposed))
			{
				double due = Step();
				if (double.IsPositiveInfinity(due))
				{
					wait?.Idle();
					wake.WaitOne();
				}
				else
				{
					wait ??= Bluetooth.PreciseWait.CreateOrFallback(waitFactory);
					wait.WaitUntil(Stopwatch.GetTimestamp() + (long)((due - NowMs) * Stopwatch.Frequency / 1000), false, wake);
				}
			}
		}
		finally
		{
			wait?.Dispose();
		}
	}
}
