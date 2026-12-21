// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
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
		public readonly BluetoothSession Session;
		public readonly VirtualDualSense Pad;
		public readonly ControllerBridge Bridge;
		public readonly ConcurrentQueue<string> Log = new();

		public Rig(RumbleFeel feel = RumbleFeel.Classic, Transport transport = Transport.Bluetooth)
		{
			Link = new FakeLink(transport);
			Session = new BluetoothSession(Link);
			Pad = GameLightTests.NewPad();
			Bridge = new ControllerBridge(Session, Pad) { Time = Clock, RumbleLog = Log.Enqueue, RumbleFeel = feel };
		}

		public void Rumble(byte left, byte right) => GameLightTests.SendOutput(Pad, b => OutputBlock.SetRumble(b, left, right));

		// The output blocks of the 0x31 reports written so far.
		public byte[][] Blocks => Link.Writes.Where(w => w[0] == BluetoothReports.OutputId).Select(w => w.AsSpan(3, OutputBlock.Size).ToArray()).ToArray();

		public void Dispose()
		{
			Bridge.Dispose();
			Pad.Dispose();
			Session.Dispose();
		}
	}

	private static bool RumbleBits(byte[] block) =>
		(block[OutputBlock.Flag0] & (OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect)) == (OutputBlock.CompatibleVibration | OutputBlock.HapticsSelect);

	private static (byte Left, byte Right) MotorsIn(byte[] block) => (block[OutputBlock.MotorLeft], block[OutputBlock.MotorRight]);

	[Fact]
	public void Classic_SendsTheGamesMotorsInReport0x31_AndNoHapticTones()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		byte[] last = rig.Blocks[^1];
		Assert.True(RumbleBits(last));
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
		Assert.True(RumbleBits(last));
		Assert.Equal(((byte)150, (byte)0), MotorsIn(last));
		Assert.Equal(0, last[OutputBlock.Flag1] & OutputBlock.HapticsLowPass);
	}

	[Fact]
	public void Classic_GameStops_OneReportZeroesTheMotors_ThenHapticsModeIsBack()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		int before = rig.Blocks.Length;
		rig.Rumble(0, 0);
		byte[][] after = rig.Blocks[before..];
		Assert.True(after.Length >= 2);
		// First the motors at 0 with the rumble bits (the controller holds motor values until told otherwise)...
		Assert.True(RumbleBits(after[0]));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(after[0]));
		// ...then the haptics mode again, so a haptics stream plays.
		byte[] last = after[^1];
		Assert.False(RumbleBits(last));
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
		Assert.True(RumbleBits(rig.Blocks[^1]));

		rig.Bridge.RumbleFeel = RumbleFeel.Punchy;
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.False(RumbleBits(rig.Blocks[^1]));
	}

	[Fact]
	public void Classic_BridgeStops_TheControllersMotorsStop()
	{
		using Rig rig = new();
		rig.Rumble(200, 100);
		rig.Bridge.Dispose();
		Assert.Equal(((byte)0, (byte)0), rig.Session.ClassicMotors);
		Assert.False(RumbleBits(rig.Blocks[^1]));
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
		Assert.Equal(((byte)0, (byte)0), MotorsIn(rig.Blocks[^1]));
	}

	[Fact]
	public void SoftAndPunchy_NeverSetTheRumbleBits()
	{
		foreach (RumbleFeel feel in new[] { RumbleFeel.Soft, RumbleFeel.Punchy })
		{
			using Rig rig = new(feel);
			rig.Rumble(200, 100);
			Assert.All(rig.Blocks, b => Assert.False(RumbleBits(b)));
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
		Assert.True(RumbleBits(last));
		Assert.Equal(((byte)200, (byte)100), MotorsIn(last));
		Assert.Equal(0, rig.Session.Haptics.Buffered);
		int before = usb().Length;
		rig.Rumble(0, 0);
		byte[][] after = usb()[before..];
		Assert.True(RumbleBits(after[0]));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(after[0]));
		Assert.False(RumbleBits(after[^1]));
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
		Assert.True(RumbleBits(rig.Blocks[^1]));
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
		byte[][] off = rig.Blocks[onAt..];
		Assert.True(RumbleBits(off[0]));
		Assert.Equal(((byte)0, (byte)0), MotorsIn(off[0]));
		Assert.False(RumbleBits(off[^1]));
		Assert.All(rig.Blocks[before..onAt], b => Assert.True(RumbleBits(b)));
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
			Assert.True(RumbleBits(b));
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
