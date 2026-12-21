// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Kopru.Probe;

// `Kopru.Probe hapticstone [seconds] [hz] [level]` (app running): a steady sine on channels 3-4 of the virtual pad's
// render endpoint, like a game's long constant rumble, with 20 ms fades at both ends.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class HapticsTone
{
	public static int Run(string[] args)
	{
		double[] n = args.Select(a => double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN)
			.Where(v => !double.IsNaN(v)).ToArray();
		double seconds = n.Length > 0 ? n[0] : 20, hz = n.Length > 1 ? n[1] : 80, level = n.Length > 2 ? n[2] : 0.3;
		CaptureEndpoint? render = WasapiCapture.ListEndpoints(render: true)
			.FirstOrDefault(e => e.Name.Contains("DualSense", StringComparison.OrdinalIgnoreCase)
				|| e.Name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase));
		if (render == null)
		{
			Console.WriteLine("No virtual pad render endpoint");
			return 2;
		}
		Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Playing {hz:F0} Hz at {level:F2} on channels 3-4 of {render.Name} for {seconds:F0} s"));
		try
		{
			RenderResult played = WasapiCapture.Play(render.Index, TimeSpan.FromSeconds(seconds), t =>
			{
				double fade = Math.Clamp(Math.Min(t, seconds - t) / 0.02, 0, 1);
				return (float)(level * fade * Math.Sin(2 * Math.PI * hz * t));
			}, firstChannel: 2);
			Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
				$"Format {played.Format.Rate} Hz {played.Format.Channels} ch; {played.FramesWritten} frames written, buffer ran empty {played.Underruns} times"));
			return played.Format.Channels >= 4 ? 0 : 3;
		}
		catch (Exception e)
		{
			Console.WriteLine($"Playback failed: {e.GetType().Name}: {e.Message}");
			return 3;
		}
	}
}
