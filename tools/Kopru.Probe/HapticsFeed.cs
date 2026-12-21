// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Kopru.Core.Bluetooth;
using Kopru.Core.Bridge;
using Kopru.Core.Haptics;
using Kopru.Core.Protocol;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;

namespace Kopru.Probe;

// `Kopru.Probe hapticsfeed <capture.json> [seconds] [hz]` (app CLOSED, no controller needed): plugs a virtual DualSense
// in, plays a steady sine on its haptics channels (3-4) through Windows, and runs the Bluetooth haptics path without the
// controller: the game audio goes through HapticsConverter into a HapticsMixer as in the bridge, and a thread paced like
// the haptics stream (one take of 32 frames every 10.67 ms) takes from it. Prints the audio arrival pattern and how
// often a take found fewer than 32 frames (a report with silence in a steady sound), and writes both timelines as CSV
// (arrivals: ms,bytes; takes: ms,fill) to %TEMP%.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class HapticsFeed
{
	public static async Task<int> Run(string[] args)
	{
		string capture = args[0];
		int seconds = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 25;
		double hz = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 80;
		using VirtualDualSense pad = new(DeviceIdentity.FromCaptureFile(capture));
		HapticsConverter converter = new();
		HapticsMixer mixer = new();
		object gate = new();
		List<(long At, int Bytes)> arrivals = new(200_000);
		List<(long At, int Fill)> takes = new(10_000);
		sbyte[] l = new sbyte[4096], r = new sbyte[4096];
		pad.AudioReceived += a =>
		{
			long now = Stopwatch.GetTimestamp();
			lock (gate)
			{
				arrivals.Add((now, a.Length));
				int frames = converter.Convert(a.Span, l, r);
				mixer.Push(l.AsSpan(0, frames), r.AsSpan(0, frames));
			}
		};
		await using UsbIpServer server = new(pad);
		server.Start();
		string usbip = @"C:\Program Files\USBip\usbip.exe";
		Process attach = Process.Start(new ProcessStartInfo(usbip, $"-t {server.Port} attach -r 127.0.0.1 -b {VirtualDualSense.BusId} --once --terse")
		{ RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
		string attachOut = (await attach.StandardOutput.ReadToEndAsync()).Trim();
		await attach.WaitForExitAsync();
		Console.WriteLine($"attach exit {attach.ExitCode}, port '{attachOut}' {(await attach.StandardError.ReadToEndAsync()).Trim()}");
		byte[] neutral = new byte[64];
		neutral[0] = 0x01;
		neutral[1] = neutral[2] = neutral[3] = neutral[4] = 0x80;
		neutral[8] = 0x08;
		using CancellationTokenSource feeding = new();
		Task feeder = Task.Run(async () =>
		{
			while (!feeding.IsCancellationRequested)
			{
				neutral[7]++;
				pad.PushInput(neutral);
				await Task.Delay(4);
			}
		});
		try
		{
			CaptureEndpoint? render = null;
			for (int i = 0; i < 30 && render == null; i++)
			{
				await Task.Delay(500);
				render = WasapiCapture.ListEndpoints(render: true).FirstOrDefault(e =>
					e.Name.Contains("DualSense", StringComparison.OrdinalIgnoreCase) || e.Name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase));
			}
			if (render == null)
			{
				Console.WriteLine("No virtual pad render endpoint appeared");
				return 2;
			}
			Console.WriteLine($"endpoint: {render.Name}");
			bool stop = false;
			long interval = (long)(BluetoothReports.HapticsInterval.TotalSeconds * Stopwatch.Frequency);
			Thread taker = new(() =>
			{
				using IPreciseWait wait = PreciseWait.Create();
				sbyte[] tl = new sbyte[32], tr = new sbyte[32];
				// Start like the session: at the first audio that is not silent.
				while (!Volatile.Read(ref stop) && mixer.Audible == 0)
				{
					Thread.Sleep(1);
				}
				long next = Stopwatch.GetTimestamp();
				while (!Volatile.Read(ref stop))
				{
					int fill = mixer.Buffered;
					mixer.Take(tl, tr);
					lock (takes)
					{
						takes.Add((Stopwatch.GetTimestamp(), fill));
					}
					next += interval;
					wait.WaitUntil(next, true);
				}
			}) { Priority = ThreadPriority.Highest, IsBackground = true };
			taker.Start();
			RenderResult played = WasapiCapture.Play(render.Index, TimeSpan.FromSeconds(seconds),
				t => (float)(0.3 * Math.Clamp(Math.Min(t, seconds - t) / 0.02, 0, 1) * Math.Sin(2 * Math.PI * hz * t)), firstChannel: 2);
			Volatile.Write(ref stop, true);
			taker.Join();
			Console.WriteLine($"render {played.Format.Rate} Hz {played.Format.Channels} ch, {played.FramesWritten} frames, {played.Underruns} empty");
			List<(long, int)> arrived;
			lock (gate)
			{
				arrived = [.. arrivals];
			}
			Report(arrived, takes);
		}
		finally
		{
			feeding.Cancel();
			await feeder;
			if (int.TryParse(attachOut, out int port))
			{
				Process.Start(new ProcessStartInfo(usbip, $"detach -p {port}") { UseShellExecute = false, CreateNoWindow = true })!.WaitForExit();
			}
		}
		return 0;
	}

	private static void Report(List<(long At, int Bytes)> arrivals, List<(long At, int Fill)> takes)
	{
		double f = Stopwatch.Frequency / 1000.0;
		// The steady part: from 1 s after the first take to 1 s before the last.
		long from = takes[0].At + (long)(1000 * f), to = takes[^1].At - (long)(1000 * f);
		List<double> gaps = [];
		List<int> sizes = [];
		for (int i = 1; i < arrivals.Count; i++)
		{
			if (arrivals[i].At >= from && arrivals[i].At <= to)
			{
				gaps.Add((arrivals[i].At - arrivals[i - 1].At) / f);
				sizes.Add(arrivals[i].Bytes);
			}
		}
		gaps.Sort();
		sizes.Sort();
		var steady = takes.Where(t => t.At >= from && t.At <= to).ToList();
		int starved = steady.Count(t => t.Fill < 32);
		Console.WriteLine(F($"arrivals {gaps.Count}: gap ms mean {gaps.Average():F2} p50 {P(gaps, 50):F2} p95 {P(gaps, 95):F2} p99 {P(gaps, 99):F2} max {gaps[^1]:F2}; bytes p50 {P(sizes, 50)} min {sizes[0]} max {sizes[^1]}"));
		double audioMs = sizes.Sum() / 8.0 / 48.0, spanMs = (to - from) / f;
		Console.WriteLine(F($"audio rate: {audioMs:F0} ms of audio in {spanMs:F0} ms ({(audioMs / spanMs - 1) * 1e6:F0} ppm)"));
		Console.WriteLine(F($"takes {steady.Count}: starved {starved} ({100.0 * starved / steady.Count:F1} %), fill min {steady.Min(t => t.Fill)} p50 {P(steady.Select(t => (double)t.Fill).OrderBy(x => x).ToList(), 50)} max {steady.Max(t => t.Fill)}"));
		string dir = Path.Combine(Path.GetTempPath(), "kopru-hapticsfeed");
		Directory.CreateDirectory(dir);
		StringBuilder a = new("ms,bytes\n");
		foreach (var x in arrivals)
		{
			a.Append(F($"{(x.At - arrivals[0].At) / f:F3},{x.Bytes}\n"));
		}
		StringBuilder t = new("ms,fill\n");
		foreach (var x in takes)
		{
			t.Append(F($"{(x.At - arrivals[0].At) / f:F3},{x.Fill}\n"));
		}
		File.WriteAllText(Path.Combine(dir, "arrivals.csv"), a.ToString());
		File.WriteAllText(Path.Combine(dir, "takes.csv"), t.ToString());
		Console.WriteLine($"csv: {dir}");
	}

	private static double P(List<double> sorted, int p) => sorted[Math.Min(sorted.Count - 1, sorted.Count * p / 100)];

	private static int P(List<int> sorted, int p) => sorted[Math.Min(sorted.Count - 1, sorted.Count * p / 100)];

	private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
