// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Audio;
using Xunit.Abstractions;

namespace Kopru.Core.Tests;

// Issue #27 (static on the controller speaker over Bluetooth, clean on the cable): the host side of the Bluetooth speaker
// path measured with known tones. The game's 4-channel 48 kHz audio goes in in 10 ms chunks, frames are taken on the
// 10.67 ms report clock (SpeakerAudioSender: mono mix, 48 -> 45 kHz resampling, PI trim, Opus), and the decoded stream
// is compared with an ideal tone, block by block (THD+N: everything that is not the tone). The same tone encoded straight
// at the 45 kHz rate (Opus alone) separates the codec from the sender.
public class SpeakerChainMeasureTests(ITestOutputHelper output)
{
	private const int Frame = SpeakerAudioSender.FrameSamples;
	private const int Block = 240;

#pragma warning disable CS0618
	private static Concentus.Structs.OpusDecoder Decoder() => new(48000, 2);
#pragma warning restore CS0618

	// The sender fed in real time: 10 ms pushes and a take every 32/3000 s, for seconds; returns the decoded left channel.
	private static short[] ThroughSender(double hz, double amplitude, double seconds, double sourceClock = 1.0)
	{
		using SpeakerAudioSender sender = new(new ConcentusOpusEncoder());
		var decoder = Decoder();
		List<short> outSamples = [];
		byte[] opus = new byte[Kopru.Core.Audio.SpeakerReports.OpusFrameBytes];
		short[] decoded = new short[Frame * 2];
		long inputFrame = 0;
		double pushPeriod = 0.010 / sourceClock, takePeriod = 32.0 / 3000;
		double nextPush = 0, nextTake = 0.004;
		while (nextTake < seconds)
		{
			if (nextPush <= nextTake)
			{
				byte[] chunk = new byte[480 * 8];
				for (int i = 0; i < 480; i++)
				{
					short v = (short)Math.Round(amplitude * 32767 * Math.Sin(2 * Math.PI * hz * (inputFrame + i) / 48000));
					BitConverter.TryWriteBytes(chunk.AsSpan(i * 8), v);
					BitConverter.TryWriteBytes(chunk.AsSpan(i * 8 + 2), v);
				}
				inputFrame += 480;
				sender.Push(chunk);
				nextPush += pushPeriod;
			}
			else
			{
				if (sender.TakeFrame(opus))
				{
					decoder.Decode(opus, decoded, Frame, false);
					for (int i = 0; i < Frame; i++)
					{
						outSamples.Add(decoded[2 * i]);
					}
				}
				nextTake += takePeriod;
			}
		}
		return [.. outSamples];
	}

	// The same tone made at the 45 kHz rate and only encoded/decoded.
	private static short[] OpusOnly(double hz, double amplitude, double seconds)
	{
		using ConcentusOpusEncoder encoder = new();
		var decoder = Decoder();
		int frames = (int)(seconds * 45000 / Frame);
		short[] pcm = new short[Frame * 2], decoded = new short[Frame * 2];
		byte[] packet = new byte[Kopru.Core.Audio.SpeakerReports.OpusFrameBytes];
		List<short> result = [];
		for (int f = 0; f < frames; f++)
		{
			for (int i = 0; i < Frame; i++)
			{
				pcm[2 * i] = pcm[2 * i + 1] = (short)Math.Round(amplitude * 32767 * Math.Sin(2 * Math.PI * hz * (f * Frame + i) / 45000));
			}
			encoder.Encode(pcm, packet);
			decoder.Decode(packet, decoded, Frame, false);
			for (int i = 0; i < Frame; i++)
			{
				result.Add(decoded[2 * i]);
			}
		}
		return [.. result];
	}

	// THD+N per block (dB below the tone), best fit over a small frequency range (the trim moves the pitch a little).
	private static (double Median, double Worst) Analyze(short[] x, double hz, int skip)
	{
		List<double> values = [];
		for (int start = skip; start + Block <= x.Length; start += Block)
		{
			double best = double.PositiveInfinity, power = 0;
			for (int i = 0; i < Block; i++)
			{
				power += (double)x[start + i] * x[start + i];
			}
			// Coarse, then fine around the best coarse ratio (the trim moves the pitch by less than the coarse step).
			double bestRatio = 0;
			foreach (double r in Ratios(-0.025, 0.025, 0.0005).Concat([double.NaN]).SelectMany(r => double.IsNaN(r) ? Ratios(bestRatio - 0.0005, bestRatio + 0.0005, 0.00001) : [r]))
			{
				double w = 2 * Math.PI * hz * (1 + r) / 45000;
				// Least squares: a sin + b cos + c.
				double ss = 0, cc = 0, sc = 0, s1 = 0, c1 = 0, ys = 0, yc = 0, y1 = 0;
				for (int i = 0; i < Block; i++)
				{
					double s = Math.Sin(w * i), c = Math.Cos(w * i), y = x[start + i];
					ss += s * s; cc += c * c; sc += s * c; s1 += s; c1 += c; ys += y * s; yc += y * c; y1 += y;
				}
				double[,] m = { { ss, sc, s1 }, { sc, cc, c1 }, { s1, c1, Block } };
				double[] v = [ys, yc, y1];
				double[] k = Solve(m, v);
				double residual = 0;
				for (int i = 0; i < Block; i++)
				{
					double e = x[start + i] - (k[0] * Math.Sin(w * i) + k[1] * Math.Cos(w * i) + k[2]);
					residual += e * e;
				}
				if (residual < best)
				{
					best = residual;
					bestRatio = r;
				}
			}
			values.Add(10 * Math.Log10(Math.Max(best, 1e-9) / Math.Max(power, 1e-9)));
		}
		values.Sort();
		return (values[values.Count / 2], values[^1]);
	}

	private static IEnumerable<double> Ratios(double from, double to, double step)
	{
		for (double r = from; r <= to + step / 2; r += step)
		{
			yield return r;
		}
	}

	private static double[] Solve(double[,] a, double[] b)
	{
		int n = b.Length;
		double[,] m = (double[,])a.Clone();
		double[] v = (double[])b.Clone();
		for (int i = 0; i < n; i++)
		{
			int p = i;
			for (int r = i + 1; r < n; r++)
			{
				if (Math.Abs(m[r, i]) > Math.Abs(m[p, i]))
				{
					p = r;
				}
			}
			for (int c = 0; c < n; c++)
			{
				(m[i, c], m[p, c]) = (m[p, c], m[i, c]);
			}
			(v[i], v[p]) = (v[p], v[i]);
			for (int r = i + 1; r < n; r++)
			{
				double f = m[r, i] / m[i, i];
				for (int c = i; c < n; c++)
				{
					m[r, c] -= f * m[i, c];
				}
				v[r] -= f * v[i];
			}
		}
		double[] x = new double[n];
		for (int i = n - 1; i >= 0; i--)
		{
			double s = v[i];
			for (int c = i + 1; c < n; c++)
			{
				s -= m[i, c] * x[c];
			}
			x[i] = s / m[i, i];
		}
		return x;
	}

	// Measured on the branch (THD+N median, dB): sender -49/-47/-45/-45 at 200/1000/3000/8000 Hz, Opus alone
	// -50/-52/-53/-47; with the old linear interpolation 8 kHz was -26 and 15 kHz -13.
	[Theory]
	[InlineData(200)]
	[InlineData(1000)]
	[InlineData(3000)]
	[InlineData(8000)]
	public void Tone_ThroughTheSender_StaysCloseToTheCodecAlone(double hz)
	{
		var chain = Analyze(ThroughSender(hz, 0.5, 3), hz, 45000);
		var codec = Analyze(OpusOnly(hz, 0.5, 3), hz, 45000);
		output.WriteLine($"{hz} Hz: sender median {chain.Median:F1} dB worst {chain.Worst:F1} | opus alone median {codec.Median:F1} worst {codec.Worst:F1}");
		Assert.True(chain.Median < -40, $"{hz} Hz: {chain.Median:F1} dB");
		Assert.True(chain.Median < codec.Median + 9, $"{hz} Hz: sender {chain.Median:F1} dB, codec {codec.Median:F1} dB");
	}

	// The resampler alone at the fixed 48 -> 45 kHz ratio (no trim, no codec): far below anything audible.
	[Theory]
	[InlineData(1000)]
	[InlineData(3000)]
	[InlineData(8000)]
	[InlineData(15000)]
	public void Tone_ThroughTheResamplerAlone_IsClean(double hz)
	{
		StereoResampler resampler = new(48000, 45000);
		List<short> outSamples = [];
		for (int i = 0; i < 48000; i++)
		{
			short v = (short)Math.Round(0.5 * 32767 * Math.Sin(2 * Math.PI * hz * i / 48000));
			resampler.Process(v, v, (l, _) => outSamples.Add((short)MathF.Round(l)));
		}
		var a = Analyze([.. outSamples], hz, 4500);
		output.WriteLine($"{hz} Hz: median {a.Median:F1} dB worst {a.Worst:F1}");
		Assert.True(a.Worst < -80, $"{hz} Hz: {a.Worst:F1} dB");
	}

	// A source clock 0.5 % off: the trim holds the buffer without hurting the tone.
	[Theory]
	[InlineData(1.005)]
	[InlineData(0.995)]
	public void Tone_WithASourceClockOff_StaysClean(double clock)
	{
		var a = Analyze(ThroughSender(1000, 0.5, 6, clock), 1000, 45000 * 2);
		output.WriteLine($"clock {clock}: median {a.Median:F1} dB worst {a.Worst:F1}");
		Assert.True(a.Median < -40, $"clock {clock}: {a.Median:F1} dB");
	}
}
