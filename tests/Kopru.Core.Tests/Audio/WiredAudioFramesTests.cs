// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Audio;
using Xunit;

namespace Kopru.Core.Tests;

// The wired (USB) audio mix: haptics on channels 3-4 (16x upsampled, ramped), the game's speaker on channels 1-2.
public class WiredAudioFramesTests
{
	private static byte[] FourChannel(int frames, short left, short right)
	{
		byte[] audio = new byte[frames * 8];
		for (int i = 0; i < frames; i++)
		{
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8), left);
			BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 8 + 2), right);
		}
		return audio;
	}

	[Fact]
	public void HapticsBlock_RampsToEachSample_OnChannels3And4_AndStartsWhereTheLastBlockEnded()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 4];

		Assert.Equal(WiredAudioFrames.Upsample, frames.Build([(sbyte)127], [(sbyte)-127], output, 4));

		for (int k = 0; k < WiredAudioFrames.Upsample; k++)
		{
			float t = (k + 1) / (float)WiredAudioFrames.Upsample;
			Assert.Equal(t, output[k * 4 + 2], 4);
			Assert.Equal(-t, output[k * 4 + 3], 4);
			// No speaker audio: channels 1-2 stay silent.
			Assert.Equal(0, output[k * 4]);
			Assert.Equal(0, output[k * 4 + 1]);
		}

		Array.Clear(output);
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		for (int k = 0; k < WiredAudioFrames.Upsample; k++)
		{
			Assert.Equal(1f - (k + 1) / (float)WiredAudioFrames.Upsample, output[k * 4 + 2], 4);
			Assert.Equal(-1f + (k + 1) / (float)WiredAudioFrames.Upsample, output[k * 4 + 3], 4);
		}
	}

	[Fact]
	public void Speaker_WaitsForTheCushion_PlaysInOrder_AndWaitsAgainAfterRunningDry()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 4];

		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerStartFrames - 2, 1000, 2000));
		Assert.Equal(WiredAudioFrames.SpeakerStartFrames - 2, frames.SpeakerBuffered);
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		Assert.All(output, v => Assert.Equal(0, v));

		frames.PushSpeaker(FourChannel(100, 1000, 2000));
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		Assert.Equal(1000 / 32768f, output[0]);
		Assert.Equal(2000 / 32768f, output[1]);
		// One block (16 frames) was played.
		Assert.Equal(WiredAudioFrames.SpeakerStartFrames + 98 - WiredAudioFrames.Upsample, frames.SpeakerBuffered);

		// Pushing the rest and building enough blocks drains the buffer in order, then one underrun is counted.
		Array.Clear(output);
		while (frames.SpeakerBuffered > 0)
		{
			frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		}
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		Assert.Equal(1, frames.SpeakerUnderruns);
		Assert.Equal(0, output[0]);
		Assert.Equal(0, output[1]);

		// Below the cushion again: still silent even though frames arrived.
		frames.PushSpeaker(FourChannel(10, 3000, 4000));
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		Assert.Equal(0, output[0]);
		Assert.Equal(0, output[1]);
	}

	[Fact]
	public void Speaker_DropsTheOldest_WhenMoreThan200MsAreBuffered()
	{
		WiredAudioFrames frames = new();
		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerMaxFrames, 1, 1));
		Assert.Equal(0, frames.DroppedSpeakerFrames);

		frames.PushSpeaker(FourChannel(10, 2, 2));
		Assert.Equal(WiredAudioFrames.SpeakerMaxFrames, frames.SpeakerBuffered);
		Assert.Equal(10, frames.DroppedSpeakerFrames);
	}

	// Speaker audio alone plays on channels 1-2 only: without haptics pushed, channels 3-4 stay at zero.
	[Fact]
	public void SpeakerAlone_LeavesChannels3And4Silent()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 4];
		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerStartFrames, 9000, -9000));

		frames.Build([(sbyte)0], [(sbyte)0], output, 4);

		Assert.Equal(9000 / 32768f, output[0]);
		Assert.Equal(-9000 / 32768f, output[1]);
		for (int k = 0; k < WiredAudioFrames.Upsample; k++)
		{
			Assert.Equal(0, output[k * 4 + 2]);
			Assert.Equal(0, output[k * 4 + 3]);
		}
	}

	[Fact]
	public void Build_SixChannels_LeavesChannels5And6Silent()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 6];
		Array.Fill(output, 9);

		frames.Build([(sbyte)127], [(sbyte)127], output, 6);

		for (int k = 0; k < WiredAudioFrames.Upsample; k++)
		{
			Assert.Equal(0, output[k * 6 + 4]);
			Assert.Equal(0, output[k * 6 + 5]);
			Assert.NotEqual(0, output[k * 6 + 2]);
		}
	}

	// A tail left below the start cushion (the game went quiet mid-buffer) is not speaker audio: the stream may
	// stop, and after SpeakerFlushFrames of output without a push the tail is dropped, never played late.
	[Fact]
	public void Speaker_AStaleTail_BelowTheCushion_IsNotSpeakerAudio_AndIsFlushed()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 4];

		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerStartFrames + 10, 5000, 6000));
		Assert.True(frames.HasSpeakerAudio);
		while (frames.SpeakerBuffered > 0)
		{
			frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		}
		Assert.Equal(1, frames.SpeakerUnderruns);
		Assert.False(frames.HasSpeakerAudio);

		frames.PushSpeaker(FourChannel(10, 7000, 8000));
		Assert.False(frames.HasSpeakerAudio);
		long before = frames.DroppedSpeakerFrames;
		for (int i = 0; i <= WiredAudioFrames.SpeakerFlushFrames / WiredAudioFrames.Upsample; i++)
		{
			frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		}
		Assert.Equal(0, frames.SpeakerBuffered);
		Assert.Equal(before + 10, frames.DroppedSpeakerFrames);
		Assert.All(output, v => Assert.Equal(0, v));

		// The next sound starts fresh: the flushed tail never played.
		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerStartFrames, 1000, 1000));
		frames.Build([(sbyte)0], [(sbyte)0], output, 4);
		Assert.Equal(1000 / 32768f, output[0]);
	}

	// The game's 10 ms packets against 10.67 ms blocks, with a sound that is a tone of `hz`. The packets due from lateFromMs on
	// come lateMs late, all at once. Returns what was played and the buffer level before each block.
	private static (float[] Played, int[] Levels) PlayTone(double hz, int seconds, double lateFromMs = 0, double lateMs = 0)
	{
		WiredAudioFrames frames = new();
		float[] output = new float[32 * WiredAudioFrames.Upsample * 4];
		List<float> played = [];
		List<int> levels = [];
		long pushed = 0;
		for (int block = 0; block * 512 < seconds * WiredAudioFrames.Rate; block++)
		{
			double now = block * 512 * 1000.0 / WiredAudioFrames.Rate;
			for (double due = pushed / 48.0; due <= now && (due < lateFromMs || due >= lateFromMs + lateMs || now >= lateFromMs + lateMs); due = pushed / 48.0)
			{
				byte[] packet = new byte[480 * 8];
				for (int i = 0; i < 480; i++, pushed++)
				{
					BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i * 8), Tone(hz, pushed));
					BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i * 8 + 2), Tone(hz, pushed));
				}
				frames.PushSpeaker(packet);
			}
			levels.Add(frames.SpeakerBuffered);
			frames.Build(new sbyte[32], new sbyte[32], output, 4);
			for (int i = 0; i < 512; i++)
			{
				Assert.Equal(output[i * 4], output[i * 4 + 1]);
				played.Add(output[i * 4]);
			}
		}
		return ([.. played], [.. levels]);
	}

	private static short Tone(double hz, long frame) => (short)Math.Round(8000 * Math.Cos(2 * Math.PI * hz * frame / WiredAudioFrames.Rate));

	[Fact]
	public void Speaker_InTime_IsPlayedAsItCame()
	{
		(float[] played, int[] levels) = PlayTone(440, 30);

		int start = Array.FindIndex(played, v => v != 0);
		for (int i = start; i < played.Length; i++)
		{
			Assert.Equal(Tone(440, i - start) / 32768f, played[i]);
		}
		Assert.InRange(levels.Skip(10).Min(), WiredAudioFrames.SpeakerStartFrames - 512, WiredAudioFrames.SpeakerStartFrames);
	}

	// After a gap whose audio came late in one burst, the delay goes back to normal while the sound goes on without a jump
	// in it, in volume or in pitch.
	[Theory]
	[InlineData(2000)]
	[InlineData(8000)]
	public void Speaker_ALateBurst_IsPlayedOffWithoutAJump(double hz)
	{
		(float[] played, int[] levels) = PlayTone(hz, 20, 3000, 100);

		int normal = levels.Take(280).Skip(10).Min();
		int late = levels.Skip(300).Take(150).Min(); // 3.2-4.8 s
		Assert.InRange(late - normal, 40 * 48, 100 * 48);
		Assert.InRange(levels.TakeLast(400).Min(), normal, WiredAudioFrames.SpeakerStartFrames + WiredAudioFrames.SpeakerTrimSlackFrames);

		// y(n)^2 - y(n-1) y(n+1) = (A sin w)^2 for a steady tone: a click, a jump in phase or a dip would show at once.
		double w = 2 * Math.PI * hz / WiredAudioFrames.Rate, steady = Math.Pow(8000 / 32768.0 * Math.Sin(w), 2);
		int resumed = 3300 * 48;
		for (int i = resumed; i < played.Length - 1; i++)
		{
			Assert.InRange((played[i] * (double)played[i] - played[i - 1] * (double)played[i + 1]) / steady, 0.95, 1.05);
		}
	}

	[Fact]
	public void Reset_ClearsSpeakerAudio_AndTheHapticsRamp()
	{
		WiredAudioFrames frames = new();
		float[] output = new float[WiredAudioFrames.Upsample * 4];
		frames.PushSpeaker(FourChannel(WiredAudioFrames.SpeakerStartFrames, 9000, 9000));
		frames.Build([(sbyte)127], [(sbyte)127], output, 4);
		Assert.True(frames.HasSpeakerAudio);

		frames.Reset();

		Assert.Equal(0, frames.SpeakerBuffered);
		Assert.False(frames.HasSpeakerAudio);
		Array.Clear(output);
		frames.Build([(sbyte)127], [(sbyte)0], output, 4);
		Assert.Equal(1 / (float)WiredAudioFrames.Upsample, output[2], 4);
	}

	[Fact]
	public void Build_RefusesTooFewChannels_OrAShortOutput()
	{
		WiredAudioFrames frames = new();
		Assert.Throws<ArgumentException>(() => frames.Build([(sbyte)0], [(sbyte)0], new float[WiredAudioFrames.Upsample * 3], 3));
		Assert.Throws<ArgumentException>(() => frames.Build([(sbyte)0], [(sbyte)0], new float[WiredAudioFrames.Upsample * 4 - 1], 4));
	}
}
