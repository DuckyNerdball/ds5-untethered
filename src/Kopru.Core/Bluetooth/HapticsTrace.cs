// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Kopru.Core.Bluetooth;

// Diagnostic, off unless KOPRU_HAPTICS_TRACE names a folder: one CSV per haptics stream with a row per report
// (when the write began, how long it took, the mixer's frames before the take, whether the game's audio was arriving).
// Preallocated, nothing allocated per report; written after the stream stops, on the thread pool.
internal sealed class HapticsTrace
{
	public const string Variable = "KOPRU_HAPTICS_TRACE";

	// 10 minutes of reports at 93.75 per second.
	public const int Capacity = 56_250;

	private static readonly string? Folder = Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } f ? f : null;

	private readonly long[] start = new long[Capacity];
	private readonly int[] took = new int[Capacity];
	private readonly short[] fill = new short[Capacity];
	private readonly bool[] fed = new bool[Capacity];
	private int count;

	public static HapticsTrace? Create() => Folder != null ? new HapticsTrace() : null;

	public void Add(long writeStarted, long writeEnded, int buffered, bool gameFed)
	{
		if (count == Capacity)
		{
			return;
		}
		start[count] = writeStarted;
		took[count] = (int)Math.Min(int.MaxValue, writeEnded - writeStarted);
		fill[count] = (short)Math.Min(short.MaxValue, buffered);
		fed[count] = gameFed;
		count++;
	}

	public void Save(long stream, long frequency)
	{
		string folder = Folder!;
		ThreadPool.QueueUserWorkItem(_ =>
		{
			try
			{
				Directory.CreateDirectory(folder);
				StringBuilder csv = new("ms,interval_ms,write_ms,fill_frames,fed\n");
				for (int i = 0; i < count; i++)
				{
					double ms = (start[i] - start[0]) * 1000.0 / frequency;
					double interval = i == 0 ? 0 : (start[i] - start[i - 1]) * 1000.0 / frequency;
					csv.Append(string.Create(CultureInfo.InvariantCulture,
						$"{ms:F3},{interval:F3},{took[i] * 1000.0 / frequency:F3},{fill[i]},{(fed[i] ? 1 : 0)}\n"));
				}
				File.WriteAllText(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture,
					$"haptics-{DateTime.Now:yyyyMMdd-HHmmss}-{stream}.csv")), csv.ToString());
			}
			catch (Exception)
			{
				// A diagnostic that cannot be written is skipped.
			}
		});
	}
}
