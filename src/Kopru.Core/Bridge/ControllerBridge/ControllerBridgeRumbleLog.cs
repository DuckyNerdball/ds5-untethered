// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Kopru.Core.Protocol;

namespace Kopru.Core.Bridge;

// What the game does with the classic motors (diagnostics, issue #36). A run is the time from the motors starting until
// both stand still. Log lines (through RumbleLog):
//   "rumble: classic run 1365 ms, motors up to 255/0 (left/right), game bits 0x02/0x04, sent bits 0x02/0x04, ended by the
//    game": each run in Classic, at most ClassicRunLogLimit per bridge.
//   "rumble: summary (no game output for 3 s): 26 runs of 120-1365 ms, left motor in 26 (up to 255), right motor in 3 (up to
//    180), game bits 0x02/0x04": once per game output session with rumble, in every Rumble Feel.
public sealed partial class ControllerBridge
{
	public const int ClassicRunLogLimit = 40;

	private readonly object rumbleLogGate = new();

	// The run in progress and the session's counters (guarded by rumbleLogGate).
	private bool rumbleRunning;
	private long rumbleRunStarted;
	private (byte Left, byte Right) rumbleRunPeak;
	private RumbleBits rumbleRunBits;
	private int classicRunsLogged;
	private int rumbleRuns, leftRuns, rightRuns;
	private (byte Left, byte Right) rumblePeak;
	private double shortestRunMs, longestRunMs;
	private readonly SortedSet<string> rumbleBitsSeen = new(StringComparer.Ordinal);

	// A new game report with the rumble bits: the motors it asks for.
	private void NoteRumbleRun((byte Left, byte Right) motors, RumbleBits bits)
	{
		if (motors == (0, 0))
		{
			EndRumbleRun("by the game");
			return;
		}
		lock (rumbleLogGate)
		{
			if (!rumbleRunning)
			{
				rumbleRunning = true;
				rumbleRunStarted = Time.GetTimestamp();
				rumbleRunPeak = (0, 0);
			}
			rumbleRunPeak = (Math.Max(rumbleRunPeak.Left, motors.Left), Math.Max(rumbleRunPeak.Right, motors.Right));
			rumbleRunBits = bits;
			rumbleBitsSeen.Add(bits.ToString());
		}
	}

	private void EndRumbleRun(string ended)
	{
		string? line = null;
		lock (rumbleLogGate)
		{
			if (!rumbleRunning)
			{
				return;
			}
			rumbleRunning = false;
			double ms = Time.GetElapsedTime(rumbleRunStarted, Time.GetTimestamp()).TotalMilliseconds;
			shortestRunMs = rumbleRuns == 0 ? ms : Math.Min(shortestRunMs, ms);
			longestRunMs = rumbleRuns == 0 ? ms : Math.Max(longestRunMs, ms);
			rumbleRuns++;
			leftRuns += rumbleRunPeak.Left > 0 ? 1 : 0;
			rightRuns += rumbleRunPeak.Right > 0 ? 1 : 0;
			rumblePeak = (Math.Max(rumblePeak.Left, rumbleRunPeak.Left), Math.Max(rumblePeak.Right, rumbleRunPeak.Right));
			if (ClassicRumbleActive && classicRunsLogged < ClassicRunLogLimit)
			{
				classicRunsLogged++;
				line = string.Create(CultureInfo.InvariantCulture,
					$"rumble{LogSlot}: classic run {ms:F0} ms, motors up to {rumbleRunPeak.Left}/{rumbleRunPeak.Right} (left/right), game bits {rumbleRunBits}, sent bits {ClassicBits(rumbleRunBits)}, ended {ended}");
			}
		}
		if (line != null)
		{
			RumbleLog(line);
		}
	}

	// The game output session ended or the bridge stops: one line about its finished runs, then counting starts anew.
	private void LogRumbleSummary(string why)
	{
		string line;
		lock (rumbleLogGate)
		{
			if (rumbleRuns == 0)
			{
				return;
			}
			line = string.Create(CultureInfo.InvariantCulture,
				$"rumble{LogSlot}: summary ({why}): {rumbleRuns} runs of {shortestRunMs:F0}-{longestRunMs:F0} ms, left motor in {leftRuns} (up to {rumblePeak.Left}), right motor in {rightRuns} (up to {rumblePeak.Right}), game bits {string.Join(" ", rumbleBitsSeen)}");
			rumbleRuns = leftRuns = rightRuns = 0;
			rumblePeak = (0, 0);
			rumbleBitsSeen.Clear();
			if (rumbleRunning)
			{
				rumbleBitsSeen.Add(rumbleRunBits.ToString());
			}
		}
		RumbleLog(line);
	}
}
