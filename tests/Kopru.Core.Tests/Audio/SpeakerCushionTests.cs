// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Kopru.Core.Audio;
using Xunit;

namespace Kopru.Core.Tests;

// The speaker buffer's cushion growing with cuts and shrinking back, and what counts as a cut (issue #37). The game's 10 ms
// chunks and the 10.67 ms reports run in simulated time.
public sealed class SpeakerCushionTests : IDisposable
{
	private const double ChunkMs = 10, ReportMs = 32.0 / 3;

	private static readonly byte[] Sound = Chunk(6000), Silence = Chunk(0);

	private readonly SpeakerAudioSender sender = new(new FakeOpusEncoder());

	private readonly byte[] opus = new byte[SpeakerReports.OpusFrameBytes];

	private double now, chunkAt;

	private long reports;

	// Largest trim used so far.
	private double maxTrim;

	public void Dispose() => sender.Dispose();

	private static byte[] Chunk(short value)
	{
		byte[] chunk = new byte[480 * 8];
		for (int i = 0; i < chunk.Length; i += 2)
		{
			BinaryPrimitives.WriteInt16LittleEndian(chunk.AsSpan(i), value);
		}
		return chunk;
	}

	// The game sends the chunk every 10 ms (null: nothing at all) for ms; returns the average buffer level (samples).
	private double Play(byte[]? chunk, double ms)
	{
		double end = now + ms, levels = 0;
		long before = reports;
		for (; now < end; now = ++reports * ReportMs)
		{
			for (; chunkAt <= now; chunkAt += ChunkMs)
			{
				if (chunk != null)
				{
					sender.Push(chunk);
				}
			}
			levels += sender.Buffered;
			sender.TakeFrame(opus);
			maxTrim = Math.Max(maxTrim, Math.Abs(sender.Trim));
		}
		return levels / (reports - before);
	}

	[Fact]
	public void WithoutGaps_TheCushionAndTheLatencyStay()
	{
		Play(Sound, 1000);
		double level = Play(Sound, 40000);

		Assert.Equal(SpeakerAudioSender.TargetSamples, sender.Cushion);
		Assert.InRange(level, SpeakerAudioSender.TargetSamples * 0.95, SpeakerAudioSender.TargetSamples * 1.05);
		Assert.Equal((0L, 0L), sender.Cuts);
	}

	[Fact]
	public void ACut_GrowsTheCushion_AndACleanStretchTakesItBack()
	{
		int grown = SpeakerAudioSender.TargetSamples + SpeakerAudioSender.CushionStepSamples;
		double relaxMs = SpeakerAudioSender.CushionRelaxTakes * ReportMs;
		Play(Sound, 2000);
		Play(null, 100);
		Play(Sound, 10000);
		Assert.Equal(1, sender.Cuts.Count);
		Assert.Equal(grown, sender.Cushion);
		// The buffer was taken to the new level by the resampling alone.
		Assert.InRange(Play(Sound, 5000), grown * 0.9, grown * 1.1);
		Assert.True(maxTrim <= SpeakerAudioSender.MaxTrim);

		Play(Sound, relaxMs - 14000);
		Assert.Equal(grown - SpeakerAudioSender.FrameSamples, sender.Cushion);
		Play(Sound, relaxMs * (SpeakerAudioSender.CushionStepSamples / SpeakerAudioSender.FrameSamples));
		Assert.Equal(SpeakerAudioSender.TargetSamples, sender.Cushion);
		Assert.InRange(Play(Sound, 5000), SpeakerAudioSender.TargetSamples * 0.9, SpeakerAudioSender.TargetSamples * 1.1);
		Assert.Equal(1, sender.Cuts.Count);
	}

	[Fact]
	public void ManyCuts_TheCushionStopsAtItsLimit()
	{
		Play(Sound, 1000);
		for (int i = 0; i < 10; i++)
		{
			Play(null, 150);
			Play(Sound, 500);
		}
		Assert.Equal(10, sender.Cuts.Count);
		Assert.Equal(SpeakerAudioSender.MaxCushionSamples, sender.Cushion);
		Assert.Equal(0, sender.DroppedSamples);
	}

	// Nothing at all for longer than StoppedAfterTakes: taken for the end of the sound at first, but it goes on.
	[Fact]
	public void SoundThatGoesOnAfterALongGap_WasCut_ThoughNotCountedAsAnUnderrun()
	{
		Play(Sound, 1000);
		Play(null, 150);
		Play(Sound, 500);

		Assert.Equal(0, sender.Underruns);
		(long count, long silentMs) = sender.Cuts;
		Assert.Equal(1, count);
		// 150 ms less the ~53 ms buffered, plus the wait for the prefill (~53 ms).
		Assert.InRange(silentMs, 110, 190);
	}

	[Fact]
	public void TheEndOfASound_IsNoCut()
	{
		// Ends in silence (the bridge's tail), and the next sound follows soon.
		Play(Sound, 1000);
		Play(Silence, 200);
		Play(null, 150);
		Play(Sound, 1000);
		// Stops dead, and the next sound comes later.
		Play(null, 600);
		Play(Sound, 1000);

		Assert.Equal((0L, 0L), sender.Cuts);
		Assert.Equal(0, sender.Underruns);
		Assert.Equal(SpeakerAudioSender.TargetSamples, sender.Cushion);
	}
}
