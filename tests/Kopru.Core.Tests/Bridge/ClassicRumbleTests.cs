// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using Kopru.Core.Audio;
using Kopru.Core.Bluetooth;
using Kopru.Core.Bridge;
using Kopru.Core.Hid;
using Kopru.Core.Protocol;
using Kopru.Core.Virtual;

namespace Kopru.Core.Tests;

// Issue #36: Rumble Feel "Classic" hands the game's motors to the controller's own rumble emulation over Bluetooth
// (report 0x31 with the rumble bits) instead of playing them as haptic tones. What only a real controller can show (that
// it feels like the app closed, that the haptics stream pauses and comes back) is not tested here; these check the reports.
public class ClassicRumbleTests
{
	private sealed class Rig : IDisposable
	{
		public readonly FakeLink Link;
		public readonly GameClock Clock = new();
		public readonly TimerClock SessionClock = new();
		public readonly BluetoothSession Session;
		public readonly VirtualDualSense Pad;
		public readonly ControllerBridge Bridge;
		public readonly ConcurrentQueue<string> Log = new();

		public Rig(RumbleFeel feel = RumbleFeel.Classic, Transport transport = Transport.Bluetooth, bool improved = false)
		{
			Link = new FakeLink(transport);
			Session = new BluetoothSession(Link) { Time = SessionClock };
			Pad = GameLightTests.NewPad();
			Bridge = new ControllerBridge(Session, Pad)
			{
				Time = Clock, RumbleLog = Log.Enqueue, RumbleFeel = feel, KnowsImprovedRumble = () => improved
			};
		}

		public void Rumble(byte left, byte right) => GameLightTests.SendOutput(Pad, b => OutputBlock.SetRumble(b, left, right));

		public void Rumble(byte left, byte right, RumbleBits bits) => GameLightTests.SendOutput(Pad, b => OutputBlock.SetRumble(b, left, right, bits));

		// The time after a stop until the haptics mode is back.
		public void PassRelease() => SessionClock.Advance((long)BluetoothSession.ClassicReleaseDelay.TotalMilliseconds);

		// The output blocks of the 0x31 reports written so far.
		public byte[][] Blocks => Link.Writes.Where(w => w[0] == BluetoothReports.OutputId).Select(w => w.AsSpan(3, OutputBlock.Size).ToArray()).ToArray();

		public void Dispose()
		{
			Bridge.Dispose();
			Pad.Dispose();
			Session.Dispose();
		}
	}

	private static bool HasBits(byte[] block) =>
		(block[OutputBlock.Flag0] & (OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect)) == (OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect);

	private static (byte Left, byte Right) MotorsIn(byte[] block) => (block[OutputBlock.MotorLeft], block[OutputBlock.MotorRight]);

	[Fact]
	public void Classic_SendsTheGamesMotorsInReport0x31_AndNoHapticTones()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		byte[] last = rig.Blocks[^1];
		Assert.True(HasBits(last));
		Assert.Equal(((byte)200, (byte)100), MotorsIn(last));
		Assert.Equal(((byte)200, (byte)100), rig.Session.ClassicMotors);
		// No tones synthesised into the haptics stream.
		Assert.Equal(0, rig.Session.Haptics.Buffered);
		Assert.Contains(rig.Log, l => l.Contains("classic, played by the controller's own rumble emulation", StringComparison.Ordinal));
	}

	[Fact]
	public void Classic_WhileItRumbles_EveryReportKeepsTheMotors_NotTheHapticsMode()
	{
		using Rig rig = new();
		rig.Rumble(150, 0);
		// A light change while the motors run: the report still carries the rumble, not the haptics mode's power controls.
		GameLightTests.SendOutput(rig.Pad, b => OutputBlock.SetLightbar(b, 1, 2, 3));
		byte[] last = rig.Blocks[^1];
		Assert.True(HasBits(last));
		Assert.Equal(((byte)150, (byte)0), MotorsIn(last));
		Assert.Equal(0, last[OutputBlock.Flag1] & OutputBlock.HapticsLowPass);
	}

	[Fact]
	public void Classic_GameStops_TheMotorsStopAtOnce_TheHapticsModeIsBackAfterTheRelease()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		int before = rig.Blocks.Length;
		rig.Rumble(0, 0);
		// The motors at 0 with the rumble bits (the controller holds motor values until told otherwise), and no mode switch
		// right behind it (issue #36: with the app closed there is none).
		byte[] stop = Assert.Single(rig.Blocks[before..]);
		Assert.True(HasBits(stop));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(stop));
		rig.SessionClock.Advance((long)BluetoothSession.ClassicReleaseDelay.TotalMilliseconds - 1);
		Assert.Equal(before + 1, rig.Blocks.Length);
		// Then the haptics mode again, so a haptics stream plays.
		rig.SessionClock.Advance(1);
		Assert.Equal(before + 2, rig.Blocks.Length);
		byte[] last = rig.Blocks[^1];
		Assert.False(HasBits(last));
		Assert.NotEqual(0, last[OutputBlock.Flag1] & OutputBlock.HapticsLowPass);
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
	}

	[Fact]
	public void Classic_FollowsTheRumbleLevel_AndTheStaleFade()
	{
		using Rig rig = new();
		rig.Bridge.RumbleLevel = 0.5;
		rig.Rumble(200, 100);
		Assert.Equal(((byte)100, (byte)50), rig.Session.ClassicMotors);
		rig.Bridge.RumbleLevel = 2;
		Assert.Equal(((byte)255, (byte)200), rig.Session.ClassicMotors);

		// No rumble report for the hold limit: it fades (half way: half the bytes), then stops.
		rig.Bridge.RumbleLevel = 1;
		rig.Clock.Advance(ControllerBridge.RumbleHoldLimit + ControllerBridge.RumbleFadeTime / 2);
		rig.Bridge.CheckRumbleStale();
		Assert.InRange(rig.Session.ClassicMotors.Left, (byte)95, (byte)105);
		rig.Clock.Advance(ControllerBridge.RumbleFadeTime);
		rig.Bridge.CheckRumbleStale();
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.Equal(((byte)0, (byte)0), rig.Bridge.Motors);
	}

	[Fact]
	public void SwitchingFeel_WhileItRumbles_HandsTheMotorsOverAtOnce()
	{
		using Rig rig = new(RumbleFeel.Soft);
		rig.Rumble(200, 100);
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.True(rig.Session.Haptics.Buffered > 0);

		rig.Bridge.RumbleFeel = RumbleFeel.Classic;
		Assert.Equal(((byte)200, (byte)100), rig.Session.ClassicMotors);
		Assert.True(HasBits(rig.Blocks[^1]));

		rig.Bridge.RumbleFeel = RumbleFeel.Punchy;
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.Equal(((byte)0, (byte)0), MotorsIn(rig.Blocks[^1]));
		rig.PassRelease();
		Assert.False(HasBits(rig.Blocks[^1]));
	}

	[Fact]
	public void Classic_BridgeStops_TheControllersMotorsStop()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Bridge.Dispose();
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.Equal(((byte)0, (byte)0), MotorsIn(rig.Blocks[^1]));
		rig.PassRelease();
		Assert.False(HasBits(rig.Blocks[^1]));
	}

	// The link drops while the motors run: neither the monitor's pass nor the bridge's end may throw.
	[Fact]
	public void Classic_LostController_StopsWithoutAnError()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Link.FailWrites = true;
		rig.Clock.Advance(TimeSpan.FromMinutes(1));
		rig.Bridge.CheckRumbleStale();
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		rig.Link.FailWrites = false;
		rig.Rumble(100, 200);
		rig.Link.FailWrites = true;
		rig.Bridge.Dispose();
	}

	// The app exits during a Classic test rumble: the last report before the link closes stops the motors.
	[Fact]
	public void Classic_SessionCloses_TheControllersMotorsStop()
	{
		using Rig rig = new();
		rig.Session.SetClassicRumble(204, 204);
		Assert.Equal(((byte)204, (byte)204), MotorsIn(rig.Blocks[^1]));
		rig.Session.Dispose();
		// The haptics mode can't wait for its time: the link closes.
		Assert.Equal(((byte)0, (byte)0), MotorsIn(rig.Blocks[^2]));
		Assert.True(HasBits(rig.Blocks[^2]));
		Assert.False(HasBits(rig.Blocks[^1]));
		int closed = rig.Blocks.Length;
		rig.PassRelease();
		Assert.Equal(closed, rig.Blocks.Length);
	}

	// A new rumble within the release: the earlier stop's haptics mode never lands in it.
	[Fact]
	public void Classic_NewRumbleWithinTheRelease_KeepsTheRumbleBits()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		int before = rig.Blocks.Length;
		rig.Rumble(0, 0);
		rig.SessionClock.Advance(100);
		rig.Rumble(90, 0);
		rig.PassRelease();
		rig.PassRelease();
		Assert.Equal(before + 2, rig.Blocks.Length);
		Assert.All(rig.Blocks[before..], b => Assert.True(HasBits(b)));
		Assert.Equal(((byte)90, (byte)0), MotorsIn(rig.Blocks[^1]));

		// Its own stop waits its own full time.
		rig.Rumble(0, 0);
		rig.SessionClock.Advance(400);
		Assert.True(HasBits(rig.Blocks[^1]));
		rig.SessionClock.Advance(100);
		Assert.False(HasBits(rig.Blocks[^1]));
	}

	[Fact]
	public void Classic_LightWithinTheRelease_CarriesTheStoppedMotors()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Rumble(0, 0);
		GameLightTests.SendOutput(rig.Pad, b => OutputBlock.SetLightbar(b, 1, 2, 3));
		byte[] last = rig.Blocks[^1];
		Assert.Equal(1, last[OutputBlock.Red]);
		Assert.True(HasBits(last));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(last));
		rig.PassRelease();
		Assert.False(HasBits(rig.Blocks[^1]));
		Assert.Equal(1, rig.Blocks[^1][OutputBlock.Red]);
	}

	// Haptics with something to play don't wait for the release: the controller plays none of them until it is over.
	[Fact]
	public void Classic_HapticsWithinTheRelease_BringTheHapticsModeBackAtOnce()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Rumble(0, 0);
		// Silence doesn't end it.
		rig.Session.StartHaptics("test");
		Assert.True(SpinWait.SpinUntil(() => rig.Session.HapticsReports >= 2, 5000));
		rig.SessionClock.Advance(0);
		Assert.True(HasBits(rig.Blocks[^1]));
		for (int i = 0; i < 320; i++)
		{
			rig.Session.Haptics.Push(50, 50);
		}
		rig.Session.WakeHaptics();
		Assert.True(SpinWait.SpinUntil(() =>
		{
			rig.SessionClock.Advance(0);
			return !HasBits(rig.Blocks[^1]);
		}, 5000));
	}

	// The link fails while the release waits: the timer's write must not throw (it runs on a pool thread).
	// Issue #36: with Turn Sound Into Haptics on, a rumble goes out exactly as with it off: no sound haptics while it plays,
	// and none that end the release early; they come back after it.
	[Fact]
	public void Classic_SoundHaptics_StayOut_UntilTheReleaseIsOver()
	{
		using Rig rig = new();
		sbyte[] sound = Enumerable.Repeat((sbyte)60, 32).ToArray();
		rig.Rumble(200, 100);
		Assert.True(rig.Session.ClassicRumbleHolds);
		Assert.Equal(AudioHapticsPush.Played, rig.Bridge.PushAudioHaptics(sound, sound));
		rig.Rumble(0, 0);
		int stopped = rig.Blocks.Length;
		for (int i = 0; i < 5; i++)
		{
			Assert.Equal(AudioHapticsPush.Played, rig.Bridge.PushAudioHaptics(sound, sound));
			Thread.Sleep(15);
			rig.SessionClock.Advance(1);
		}
		Assert.Equal(0, rig.Session.Haptics.Buffered);
		Assert.Equal(0, rig.Bridge.AudioHapticsFrames);
		Assert.Equal(stopped, rig.Blocks.Length);
		Assert.True(HasBits(rig.Blocks[^1]));

		rig.PassRelease();
		Assert.False(rig.Session.ClassicRumbleHolds);
		Assert.False(HasBits(rig.Blocks[^1]));
		rig.Bridge.PushAudioHaptics(sound, sound);
		Assert.Equal(32, rig.Bridge.AudioHapticsFrames);
	}

	// The other feels mix rumble and sound haptics as before.
	[Fact]
	public void Soft_SoundHaptics_PlayWhileTheGameRumbles()
	{
		using Rig rig = new(RumbleFeel.Soft);
		sbyte[] sound = Enumerable.Repeat((sbyte)60, 32).ToArray();
		rig.Rumble(200, 100);
		Assert.False(rig.Session.ClassicRumbleHolds);
		rig.Bridge.PushAudioHaptics(sound, sound);
		Assert.Equal(32, rig.Bridge.AudioHapticsFrames);
	}

	[Fact]
	public void Classic_LostWithinTheRelease_EndsQuietly()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Rumble(0, 0);
		rig.Link.FailWrites = true;
		rig.PassRelease();
		rig.Link.FailWrites = false;
		rig.Session.UpdateOutput(_ => { });
		Assert.False(HasBits(rig.Blocks[^1]));
	}

	// Issue #36: the controller plays the emulation the game chose, so the rumble bits go out as the game set them.
	[Theory]
	[InlineData(0x03, 0x00)] // the original emulation
	[InlineData(0x01, 0x00)]
	[InlineData(0x02, 0x04)] // the improved one
	[InlineData(0x00, 0x04)]
	[InlineData(0x03, 0x04)]
	public void Classic_CarriesTheGamesOwnRumbleBits(byte flag0, byte flag2)
	{
		using Rig rig = new(improved: true);
		// The first game report always goes out a second time without its rumble.
		GameLightTests.SendOutput(rig.Pad, _ => { });
		int before = rig.Blocks.Length;
		RumbleBits bits = new(flag0, flag2);
		rig.Rumble(200, 100, bits);
		rig.Clock.Advance(TimeSpan.FromMilliseconds(50));
		rig.Rumble(200, 100, bits);
		rig.Rumble(0, 0, bits);
		byte[][] sent = rig.Blocks[before..];
		Assert.Equal(3, sent.Length);
		Assert.All(sent, b => Assert.Equal(bits, RumbleBits.From(b)));
		Assert.Equal(((byte)200, (byte)100), MotorsIn(sent[1]));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(sent[2]));
	}

	[Fact]
	public void Classic_GameChangesTheEmulation_WithTheSameMotors_GoesOut()
	{
		using Rig rig = new(improved: true);
		rig.Rumble(200, 100, new RumbleBits(0x03, 0));
		rig.Rumble(200, 100, new RumbleBits(0x02, 0x04));
		Assert.Equal(new RumbleBits(0x02, 0x04), RumbleBits.From(rig.Blocks[^1]));
		Assert.Equal(((byte)200, (byte)100), MotorsIn(rig.Blocks[^1]));
	}

	// The game chose by the virtual controller's firmware: a real one not known to have the improved emulation would stay
	// silent with its bit alone, so it gets both.
	[Theory]
	[InlineData(0x02, 0x04, true)]
	[InlineData(0x00, 0x04, true)]
	[InlineData(0x03, 0x00, false)]
	public void Classic_FirmwareNotKnownToHaveTheImprovedEmulation_StillRumbles(byte flag0, byte flag2, bool all)
	{
		using Rig rig = new(improved: false);
		RumbleBits bits = new(flag0, flag2);
		rig.Rumble(200, 100, bits);
		Assert.Equal(all ? RumbleBits.All : bits, RumbleBits.From(rig.Blocks[^1]));
	}

	// The other pads' games know nothing of the DualSense's rumble bits.
	[Fact]
	public void Classic_XboxPad_SetsAllRumbleBits()
	{
		using FakeLink link = new();
		using BluetoothSession session = new(link) { Time = new TimerClock() };
		using VirtualXbox360 pad = new();
		using ControllerBridge bridge = new(session, pad) { RumbleLog = _ => { }, RumbleFeel = RumbleFeel.Classic, KnowsImprovedRumble = () => true };
		byte[] rumble = [0x00, 0x08, 0x00, 200, 60, 0, 0, 0];
		pad.Submit(new UsbIp.SubmitCommand(5, 0, UsbIp.UsbIpCodes.DirOut, 1, 0, rumble.Length, 0, -1, 1, new byte[8], rumble, []), _ => { });
		byte[] last = link.Writes.Last(w => w[0] == BluetoothReports.OutputId).AsSpan(3, OutputBlock.Size).ToArray();
		Assert.Equal(RumbleBits.All, RumbleBits.From(last));
		Assert.Equal(((byte)200, (byte)60), MotorsIn(last));
	}

	[Fact]
	public void Log_SaysEachClassicRun_AndSumsUpTheGamesRumble()
	{
		using Rig rig = new(improved: true);
		RumbleBits bits = new(0x02, 0x04);
		rig.Rumble(100, 0, bits);
		rig.Clock.Advance(TimeSpan.FromMilliseconds(100));
		rig.Rumble(255, 0, bits);
		rig.Clock.Advance(TimeSpan.FromMilliseconds(100));
		rig.Rumble(0, 0, bits);
		Assert.Contains("rumble: classic run 200 ms, motors up to 255/0 (left/right), game bits 0x02/0x04, sent bits 0x02/0x04, ended by the game", rig.Log);
		rig.Rumble(0, 60, bits);
		rig.Clock.Advance(TimeSpan.FromMilliseconds(50));
		rig.Rumble(0, 0, bits);
		rig.Bridge.EndGameSession("test");
		Assert.Contains("rumble: summary (test): 2 runs of 50-200 ms, left motor in 1 (up to 255), right motor in 1 (up to 60), game bits 0x02/0x04", rig.Log);

		// Counting starts anew, and a session without rumble says nothing.
		int lines = rig.Log.Count;
		GameLightTests.SendOutput(rig.Pad, b => OutputBlock.SetLightbar(b, 1, 2, 3));
		rig.Bridge.EndGameSession("test");
		Assert.Equal(lines, rig.Log.Count);
	}

	[Fact]
	public void Log_LimitsTheClassicRuns_NotTheSummary()
	{
		using Rig rig = new();
		for (int i = 0; i < ControllerBridge.ClassicRunLogLimit + 5; i++)
		{
			rig.Rumble(200, 0);
			rig.Rumble(0, 0);
		}
		Assert.Equal(ControllerBridge.ClassicRunLogLimit, rig.Log.Count(l => l.Contains("classic run", StringComparison.Ordinal)));
		rig.Bridge.Dispose();
		Assert.Contains(rig.Log, l => l.Contains($"summary (bridge stopped): {ControllerBridge.ClassicRunLogLimit + 5} runs", StringComparison.Ordinal));
	}

	[Fact]
	public void SoftAndPunchy_NeverSetTheRumbleBits()
	{
		foreach (RumbleFeel feel in new[] { RumbleFeel.Soft, RumbleFeel.Punchy })
		{
			using Rig rig = new(feel);
			rig.Rumble(200, 100);
			Assert.All(rig.Blocks, b => Assert.False(HasBits(b)));
		}
	}

	// On the cable (a USB-only session): output report 0x02 carries the motors, then zeros, then the USB haptics mode.
	[Fact]
	public void OnTheCable_ClassicSendsTheMotorsInReport0x02()
	{
		using Rig rig = new(RumbleFeel.Classic, Transport.Usb);
		Assert.True(rig.Bridge.ClassicRumbleActive);
		rig.Rumble(200, 100);
		byte[][] usb() => rig.Link.Writes.Where(w => w[0] == UsbReports.OutputId).Select(w => w.AsSpan(1, OutputBlock.Size).ToArray()).ToArray();
		byte[] last = usb()[^1];
		Assert.True(HasBits(last));
		Assert.Equal(((byte)200, (byte)100), MotorsIn(last));
		Assert.Equal(0, rig.Session.Haptics.Buffered);
		int before = usb().Length;
		rig.Rumble(0, 0);
		byte[] stop = Assert.Single(usb()[before..]);
		Assert.True(HasBits(stop));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(stop));
		rig.PassRelease();
		Assert.False(HasBits(usb()[^1]));
		Assert.Empty(rig.Blocks);
	}

	[Theory]
	[InlineData(200, 1.0, 1.0, 200)]
	[InlineData(200, 0.5, 1.0, 100)]
	[InlineData(200, 2.0, 1.0, 255)]
	[InlineData(200, 1.0, 0.25, 50)]
	[InlineData(200, 0.0, 1.0, 0)]
	public void MotorBytes_AreTheGamesTimesLevelAndFade(int motor, double level, double gain, int expected) =>
		Assert.Equal(((byte)expected, (byte)expected), ControllerBridge.ClassicMotorBytes(((byte)motor, (byte)motor), level, gain));

	// Issue #36 follow-up ("the right motor isn't triggered", "a bit shorter"): the exact bytes of report 0x31 for each motor.
	// Block offsets as documented for the DualSense output report: byte 2 the right (light) motor, byte 3 the left (heavy)
	// one; Flag0 bits 0 and 1 and Flag2 bit 2 the rumble bits. The 0x31 report carries the block from byte 3.
	[Theory]
	[InlineData(200, 0)]
	[InlineData(0, 200)]
	[InlineData(0, 1)]
	[InlineData(255, 90)]
	public void Classic_Report0x31_CarriesEachMotorAtItsOffset(int left, int right)
	{
		using Rig rig = new();
		rig.Rumble((byte)left, (byte)right);
		byte[] report = rig.Link.Writes.Last(w => w[0] == BluetoothReports.OutputId);
		Assert.Equal(0x03, report[3 + 0] & 0x03);
		Assert.Equal(0x04, report[3 + 38] & 0x04);
		Assert.Equal(right, report[3 + 2]);
		Assert.Equal(left, report[3 + 3]);
		// No motor power reduction and none of the haptics mode's power controls.
		Assert.Equal(0, report[3 + 1] & (OutputBlock.PowerSaveControl | OutputBlock.HapticsLowPass | OutputBlock.MotorPowerControl));
		Assert.Equal(0, report[3 + 36]);
	}

	[Fact]
	public void Classic_RightOnly_ThenLeftOnly_ThenBoth_EachGoesOutAtOnce()
	{
		using Rig rig = new();
		rig.Rumble(0, 120);
		Assert.Equal(((byte)0, (byte)120), MotorsIn(rig.Blocks[^1]));
		rig.Rumble(180, 0);
		Assert.Equal(((byte)180, (byte)0), MotorsIn(rig.Blocks[^1]));
		rig.Rumble(180, 120);
		Assert.Equal(((byte)180, (byte)120), MotorsIn(rig.Blocks[^1]));
		// A light report while both run keeps both.
		GameLightTests.SendOutput(rig.Pad, b => OutputBlock.SetLightbar(b, 9, 9, 9));
		Assert.Equal(((byte)180, (byte)120), MotorsIn(rig.Blocks[^1]));
		Assert.True(HasBits(rig.Blocks[^1]));
	}

	// A short pulse: on, then off one game frame later. The controller gets the motors, then the zeros, in the same order and
	// with no hold of our own in between (nothing is written late: every write happens inside the game's report).
	[Fact]
	public void Classic_ShortPulse_StartAndStopGoOutInOrder()
	{
		using Rig rig = new();
		int before = rig.Blocks.Length;
		rig.Rumble(255, 255);
		int onAt = rig.Blocks.Length;
		Assert.Equal(((byte)255, (byte)255), MotorsIn(rig.Blocks[^1]));
		rig.Clock.Advance(TimeSpan.FromMilliseconds(16));
		rig.Rumble(0, 0);
		byte[] off = Assert.Single(rig.Blocks[onAt..]);
		Assert.True(HasBits(off));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(off));
		Assert.All(rig.Blocks[before..onAt], b => Assert.True(HasBits(b)));
		Assert.Equal(0, rig.Bridge.RumbleStops);
	}

	// A held rumble the game resends (identical reports): each resend reaches the controller as it does with the app closed,
	// at most one per ClassicRefreshInterval, with both motors.
	[Fact]
	public void Classic_HeldRumble_GameResends_AreWrittenAgain_RateLimited()
	{
		using Rig rig = new();
		rig.Rumble(140, 70);
		int before = rig.Blocks.Length;
		// 20 resends 5 ms apart (100 ms): one write per 20 ms.
		for (int i = 0; i < 20; i++)
		{
			rig.Clock.Advance(TimeSpan.FromMilliseconds(5));
			rig.Rumble(140, 70);
		}
		byte[][] refreshes = rig.Blocks[before..];
		Assert.Equal(5, refreshes.Length);
		Assert.Equal(5, rig.Bridge.ClassicRefreshes);
		Assert.All(refreshes, b =>
		{
			Assert.True(HasBits(b));
			Assert.Equal(((byte)140, (byte)70), MotorsIn(b));
		});
	}

	// A game that sets a rumble once and never resends it: nothing extra is written (the controller gets what it gets with
	// the app closed), and the rumble stays until the hold limit.
	[Fact]
	public void Classic_HeldRumble_NoResends_NothingExtraIsWritten_UntilTheHoldLimit()
	{
		using Rig rig = new();
		rig.Rumble(140, 70);
		int before = rig.Blocks.Length;
		rig.Clock.Advance(ControllerBridge.RumbleHoldLimit - TimeSpan.FromMilliseconds(1));
		rig.Bridge.CheckRumbleStale();
		Assert.Equal(before, rig.Blocks.Length);
		Assert.Equal(((byte)140, (byte)70), rig.Session.ClassicMotors);
	}

	// Resends of a stop, of a report without the rumble bits, or in Soft: no refresh.
	[Fact]
	public void Classic_Refresh_OnlyForResendsOfARunningRumble()
	{
		using Rig rig = new();
		rig.Rumble(0, 0);
		rig.Clock.Advance(TimeSpan.FromMilliseconds(50));
		rig.Rumble(0, 0);
		Assert.Equal(0, rig.Bridge.ClassicRefreshes);

		using Rig soft = new(RumbleFeel.Soft);
		soft.Rumble(140, 70);
		int before = soft.Blocks.Length;
		soft.Clock.Advance(TimeSpan.FromMilliseconds(50));
		soft.Rumble(140, 70);
		Assert.Equal(before, soft.Blocks.Length);
		Assert.Equal(0, soft.Bridge.ClassicRefreshes);
	}

	// A low level never drops the light right motor's small values to 0.
	[Theory]
	[InlineData(1, 0.3, 1)]
	[InlineData(3, 0.1, 1)]
	[InlineData(1, 0.5, 1)]
	[InlineData(5, 0.5, 3)]
	[InlineData(0, 0.5, 0)]
	public void MotorBytes_ARunningMotorNeverRoundsToZero(int motor, double level, int expected) =>
		Assert.Equal(((byte)0, (byte)expected), ControllerBridge.ClassicMotorBytes((0, (byte)motor), level, 1));

	// The other virtual pads hand the bridge the same two motors: heavy left, light right.
	[Fact]
	public void OtherPads_MapHeavyToLeftAndLightToRight()
	{
		byte[] xbox = XboxReports.RumbleToDualSense([0x00, 0x08, 0x00, 200, 60, 0, 0, 0])!;
		Assert.Equal((200, 60), (xbox[1 + OutputBlock.MotorLeft], xbox[1 + OutputBlock.MotorRight]));
		Assert.True(ControllerBridge.HasRumbleBits(xbox.AsSpan(1)));

		byte[] ds4 = DualShock4Reports.ToDualSense([DualShock4Reports.OutputId, DualShock4Reports.RumbleFlag, 0, 0, 60, 200, 0, 0, 0])!;
		Assert.Equal((200, 60), (ds4[1 + OutputBlock.MotorLeft], ds4[1 + OutputBlock.MotorRight]));

		byte[] gip = GipReports.RumbleToDualSense(new GipMotorLevels(100, 50, 0, 0));
		Assert.Equal((255, 128), (gip[1 + OutputBlock.MotorLeft], gip[1 + OutputBlock.MotorRight]));
	}

	[Fact]
	public void SoftStaysTheDefault() => Assert.Equal(RumbleFeel.Soft, new BridgeProfile().Feel);
}
