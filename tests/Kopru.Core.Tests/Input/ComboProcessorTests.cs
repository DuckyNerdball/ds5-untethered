// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Kopru.Core.Bridge;
using Kopru.Core.Input;
using Kopru.Core.Protocol;

namespace Kopru.Core.Tests;

// Button combos: detection (press window, order, no re-trigger, bigger combos first), what the game sees (held back,
// swallowed, passed late or as a tap) and the keys sent.
public class ComboProcessorTests
{
	private const PadButtons Options = PadButtons.Options, Create = PadButtons.Create, Triangle = PadButtons.Triangle;

	private readonly StepClock clock = new();
	private readonly RecordingSink sink = new();
	private readonly List<string> log = [];
	private readonly ComboProcessor combos;

	private static readonly KeyChord CtrlR = new(KeyModifiers.Control, 0x52);
	private static readonly KeyChord F5 = new(KeyModifiers.None, 0x74);

	public ComboProcessorTests()
	{
		combos = new ComboProcessor(sink, clock) { Log = log.Add };
		combos.Combos = ComboSet.From([new ButtonCombo(Options | Create, CtrlR)]);
	}

	// A body with these buttons down (the D-pad through the hat; L2/R2 also fully pulled). Left stick X 77 marks it.
	internal static byte[] Body(PadButtons buttons)
	{
		var b = new byte[InputState.BodySize];
		int dirs = ((buttons & PadButtons.DpadUp) != 0 ? 1 : 0) | ((buttons & PadButtons.DpadRight) != 0 ? 2 : 0)
			| ((buttons & PadButtons.DpadDown) != 0 ? 4 : 0) | ((buttons & PadButtons.DpadLeft) != 0 ? 8 : 0);
		b[7] = (byte)(ButtonRemap.HatOf(dirs) | (((uint)buttons & 0x0F) << 4));
		b[8] = (byte)((uint)buttons >> 8);
		b[9] = (byte)(((buttons & PadButtons.PS) != 0 ? 1 : 0) | ((buttons & PadButtons.Touchpad) != 0 ? 2 : 0));
		b[4] = (buttons & PadButtons.L2) != 0 ? (byte)200 : (byte)0;
		b[5] = (buttons & PadButtons.R2) != 0 ? (byte)200 : (byte)0;
		b[0] = 77;
		return b;
	}

	// One report ms after the last one; what the game gets.
	private PadButtons Step(PadButtons buttons, double ms = 4)
	{
		clock.Advance(TimeSpan.FromMilliseconds(ms));
		byte[] body = Body(buttons);
		combos.Apply(body);
		Assert.Equal(77, body[0]);
		return InputSnapshot.DecodeButtons(body[7], body[8], body[9]);
	}

	private List<string> Keys => sink.Events;

	private static string Down(ushort vk) => $"key {vk:X2} down";

	private static string Up(ushort vk) => $"key {vk:X2} up";

	[Fact]
	public void NoCombos_LeavesTheBodyUntouched_AndSendsNothing()
	{
		combos.Combos = ComboSet.Empty;
		byte[] body = Body(Options | Create | PadButtons.L2);
		byte[] copy = body.ToArray();
		combos.Apply(body);
		Assert.Equal(copy, body);
		Assert.Empty(Keys);
	}

	[Fact]
	public void ButtonsInNoCombo_PassAtOnce()
	{
		Assert.Equal(PadButtons.Cross, Step(PadButtons.Cross));
		Assert.Equal(PadButtons.Cross | PadButtons.L1, Step(PadButtons.Cross | PadButtons.L1));
		Assert.Empty(Keys);
	}

	[Fact]
	public void BothPressedTogether_FireTheShortcut_AndTheGameSeesNeither()
	{
		Assert.Equal(PadButtons.None, Step(Options));
		Assert.Equal(PadButtons.None, Step(Options | Create, 30));
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52)], Keys);
		// Held: nothing more, still hidden.
		Assert.Equal(PadButtons.None, Step(Options | Create, 500));
		Assert.Equal(2, Keys.Count);
		Assert.Single(log);
		Assert.Contains("Create+Options -> Ctrl+R", log[0]);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void FirstButtonLetGo_ReleasesTheShortcut_InAnyOrder_TheOtherStaysHidden(bool optionsFirst)
	{
		Step(Options | Create);
		PadButtons rest = optionsFirst ? Create : Options;
		Assert.Equal(PadButtons.None, Step(rest, 100));
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52), Up(0x52), Up(VirtualKeys.Control)], Keys);
		// The other button stays used until it is released: no press reaches the game.
		Assert.Equal(PadButtons.None, Step(rest, 300));
		Assert.Equal(PadButtons.None, Step(PadButtons.None));
		Assert.Equal(4, Keys.Count);
	}

	[Fact]
	public void NoRetrigger_WhileHeld_OrWhenOneButtonIsPressedAgain()
	{
		Step(Options | Create);
		Step(Options, 50);
		// Create again while Options is still held from the combo: no second match, Create goes to the game at once.
		Assert.Equal(Create, Step(Options | Create, 50));
		Assert.Equal(Create, Step(Options | Create, 100));
		Assert.Equal(4, Keys.Count);
		// Everything released, then both pressed again: a new match.
		Step(PadButtons.None);
		Step(Options | Create, 50);
		Assert.Equal(6, Keys.Count);
	}

	[Fact]
	public void OneButtonAlone_IsHeldBackForTheWindow_ThenReachesTheGame()
	{
		Assert.Equal(PadButtons.None, Step(Options));
		Assert.Equal(PadButtons.None, Step(Options, 70));
		// 80 ms after the press: the game gets it, held as long as it is held.
		Assert.Equal(Options, Step(Options, 10));
		Assert.Equal(Options, Step(Options, 500));
		Assert.Equal(PadButtons.None, Step(PadButtons.None));
		Assert.Empty(Keys);
	}

	[Fact]
	public void SecondButtonTooLate_IsNoCombo()
	{
		Step(Options);
		Step(Options, 90);
		Assert.Equal(Options | Create, Step(Options | Create, 10));
		Assert.Empty(Keys);
	}

	[Fact]
	public void QuickTapOfAComboButton_ReachesTheGameAsAShortTap()
	{
		Assert.Equal(PadButtons.None, Step(Options));
		Assert.Equal(Options, Step(PadButtons.None, 30));
		Assert.Equal(Options, Step(PadButtons.None, 40));
		Assert.Equal(PadButtons.None, Step(PadButtons.None, 20));
		Assert.Empty(Keys);
	}

	[Fact]
	public void AComboButton_PressedWhileTheOtherWasAlreadyGivenToTheGame_PassesAtOnce()
	{
		Step(Create);
		Assert.Equal(Create, Step(Create, 100));
		// Options can no longer make the combo (Create is the game's): no hold-back.
		Assert.Equal(Options | Create, Step(Options | Create));
		Assert.Empty(Keys);
	}

	[Fact]
	public void OtherButtons_HeldMeanwhile_DoNotStopAMatch_AndStillPass()
	{
		Assert.Equal(PadButtons.Cross, Step(PadButtons.Cross));
		Assert.Equal(PadButtons.Cross, Step(PadButtons.Cross | Options));
		Assert.Equal(PadButtons.Cross, Step(PadButtons.Cross | Options | Create, 20));
		Assert.Equal(2, Keys.Count);
	}

	[Fact]
	public void BiggerCombo_Wins_TheSmallerOneInsideItNeverFires()
	{
		combos.Combos = ComboSet.From([new ButtonCombo(Options | Create, CtrlR), new ButtonCombo(Options | Create | Triangle, F5)]);
		Step(Options | Create);
		// Complete, but a bigger one may still come: wait.
		Assert.Empty(Keys);
		Assert.Equal(PadButtons.None, Step(Options | Create | Triangle, 30));
		Assert.Equal([Down(0x74)], Keys);
		// Triangle let go: F5 goes up; Options + Create still held do not fire their own combo.
		Assert.Equal(PadButtons.None, Step(Options | Create, 100));
		Assert.Equal(PadButtons.None, Step(Options | Create, 300));
		Assert.Equal([Down(0x74), Up(0x74)], Keys);
	}

	[Fact]
	public void SmallerCombo_FiresWhenTheBiggerDoesNotComeWithinTheWindow()
	{
		combos.Combos = ComboSet.From([new ButtonCombo(Options | Create, CtrlR), new ButtonCombo(Options | Create | Triangle, F5)]);
		Step(Options | Create);
		Step(Options | Create, 70);
		Assert.Empty(Keys);
		Step(Options | Create, 10);
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52)], Keys);
		// Triangle now: the bigger combo cannot match any more; it goes to the game at once.
		Assert.Equal(Triangle, Step(Options | Create | Triangle));
		Assert.Equal(2, Keys.Count);
	}

	[Fact]
	public void SharedModifier_GoesUpWithTheLastComboHoldingIt()
	{
		var ctrlF = new KeyChord(KeyModifiers.Control, 0x46);
		combos.Combos = ComboSet.From([new ButtonCombo(Options | Create, CtrlR), new ButtonCombo(PadButtons.L1 | PadButtons.R1, ctrlF)]);
		Step(Options | Create);
		Step(Options | Create | PadButtons.L1 | PadButtons.R1);
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52), Down(0x46)], Keys);
		Step(Create | PadButtons.L1 | PadButtons.R1);
		Assert.Equal(Up(0x52), Keys[^1]);
		Step(Create | PadButtons.L1);
		Assert.Equal([Up(0x46), Up(VirtualKeys.Control)], Keys[^2..]);
	}

	[Fact]
	public void Dpad_AndTriggers_AreHiddenAndTappedLikeTheOthers()
	{
		combos.Combos = ComboSet.From([new ButtonCombo(PadButtons.DpadUp | PadButtons.L2, F5)]);
		clock.Advance(TimeSpan.FromMilliseconds(4));
		byte[] body = Body(PadButtons.DpadUp | PadButtons.DpadLeft | PadButtons.L2);
		combos.Apply(body);
		Assert.Equal(PadButtons.DpadLeft, InputSnapshot.DecodeButtons(body[7], body[8], body[9]));
		Assert.Equal(0, body[4]);
		Assert.Equal([Down(0x74)], Keys);

		// L2 alone, let go quickly: a full trigger tap.
		Step(PadButtons.None);
		Step(PadButtons.L2, 10);
		clock.Advance(TimeSpan.FromMilliseconds(20));
		body = Body(PadButtons.None);
		combos.Apply(body);
		Assert.Equal(PadButtons.L2, InputSnapshot.DecodeButtons(body[7], body[8], body[9]));
		Assert.Equal(255, body[4]);
	}

	[Fact]
	public void ChangedCombos_ReleaseHeldKeys_AndPassHeldBackButtons()
	{
		Step(Options | Create);
		combos.Combos = ComboSet.From([new ButtonCombo(PadButtons.L1 | PadButtons.R1, F5)]);
		Assert.Equal(PadButtons.None, Step(Options | Create));
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52), Up(0x52), Up(VirtualKeys.Control)], Keys);
		Step(PadButtons.None);
		Assert.Equal(Options | Create, Step(Options | Create));
	}

	[Fact]
	public void Reset_ReleasesHeldKeys()
	{
		Step(Options | Create);
		combos.Reset();
		Assert.Equal([Down(VirtualKeys.Control), Down(0x52), Up(0x52), Up(VirtualKeys.Control)], Keys);
		// The buttons still down after a reset are a fresh press.
		Assert.Equal(PadButtons.None, Step(Options | Create));
		Assert.Equal(6, Keys.Count);
	}

	[Fact]
	public void CustomWindow_IsUsed()
	{
		var slow = new ComboProcessor(sink, clock) { PressWindow = TimeSpan.FromMilliseconds(200), Log = log.Add };
		slow.Combos = combos.Combos;
		clock.Advance(TimeSpan.FromMilliseconds(4));
		slow.Apply(Body(Options));
		clock.Advance(TimeSpan.FromMilliseconds(150));
		slow.Apply(Body(Options | Create));
		Assert.Equal(2, Keys.Count);
	}

	// Through the bridge path (ControllerBridge.OnInput order): PS shortcuts, combos, then mouse mode, which never sees the
	// combo's buttons.
	[Fact]
	public void BeforeMouseMode_TheComboButtonsDoNothingThere()
	{
		var desktop = new DesktopMode(sink, clock) { Active = true };
		byte[] body = Body(PadButtons.None);
		combos.Apply(body);
		desktop.Apply(body);
		clock.Advance(TimeSpan.FromMilliseconds(4));
		body = Body(Options | Create);
		combos.Apply(body);
		desktop.Apply(body);
		// Options alone would be the Windows key in mouse mode.
		Assert.DoesNotContain(Down(VirtualKeys.LeftWindows), sink.Events);
		Assert.Contains(Down(0x52), sink.Events);
	}
}

public class ButtonComboSettingsTests
{
	private static readonly JsonSerializerOptions Options = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

	private sealed record Holder(ComboSet? Combos);

	[Fact]
	public void RoundTrips_AsButtonNamesAndAKeyText()
	{
		ComboSet set = ComboSet.From([
			new ButtonCombo(PadButtons.Options | PadButtons.Create, new KeyChord(KeyModifiers.Control, 0x52)),
			new ButtonCombo(PadButtons.L1 | PadButtons.R1 | PadButtons.DpadUp, new KeyChord(KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Windows, VirtualKeys.PrintScreen))
		]);
		string json = JsonSerializer.Serialize(new Holder(set), Options);
		Assert.Contains("\"Buttons\":[\"Create\",\"Options\"],\"Keys\":\"Ctrl+R\"", json);
		Assert.Contains("\"Keys\":\"Ctrl+Shift+Alt+Win+PrintScreen\"", json);
		Assert.Equal(set, JsonSerializer.Deserialize<Holder>(json, Options)!.Combos);
	}

	[Fact]
	public void MissingOrNull_ReadsAsNone()
	{
		Assert.Null(JsonSerializer.Deserialize<Holder>("{}", Options)!.Combos);
		Assert.Equal(ComboSet.Empty, JsonSerializer.Deserialize<Holder>("{\"Combos\":null}", Options)!.Combos);
		Assert.Equal(ComboSet.Empty, JsonSerializer.Deserialize<Holder>("{\"Combos\":{\"x\":1}}", Options)!.Combos);
	}

	[Fact]
	public void BadEntries_AreDropped_TheRestKept()
	{
		const string json = """
			{"Combos":[
			  {"Buttons":["Options","Create"],"Keys":"ctrl + r"},
			  {"Buttons":["Options","Jetpack"],"Keys":"F5"},
			  {"Buttons":["Cross"],"Keys":"F5"},
			  {"Buttons":["Cross","Circle"],"Keys":"Ctrl+Hyper"},
			  {"Buttons":["Cross","Circle"]},
			  {"Buttons":["PS","Circle"],"Keys":"F5"},
			  {"Buttons":["Create","Options"],"Keys":"F6","Extra":[1,2]},
			  {"Buttons":["Cross","Circle","Square","Triangle","L1"],"Keys":"F5"},
			  42,
			  {"Buttons":["L3","R3"],"Keys":"F12","Future":{"a":1}}
			]}
			""";
		ComboSet set = JsonSerializer.Deserialize<Holder>(json, Options)!.Combos!;
		Assert.Equal(2, set.Count);
		Assert.Equal(new KeyChord(KeyModifiers.Control, 0x52), set.Items[0].Keys);
		Assert.Equal(PadButtons.L3 | PadButtons.R3, set.Items[1].Buttons);
		Assert.Equal(new KeyChord(KeyModifiers.None, 0x7B), set.Items[1].Keys);
	}

	[Theory]
	[InlineData("Ctrl+R", true)]
	[InlineData("Shift+F12", true)]
	[InlineData("Win+Num5", true)]
	[InlineData("VolumeUp", true)]
	[InlineData("Ctrl", false)]
	[InlineData("Ctrl+R+T", false)]
	[InlineData("", false)]
	[InlineData("Ctrl+", false)]
	public void KeyChord_Parses(string text, bool ok)
	{
		Assert.Equal(ok, KeyChord.TryParse(text, out KeyChord chord));
		if (ok)
		{
			Assert.True(KeyChord.TryParse(chord.ToString(), out KeyChord again));
			Assert.Equal(chord, again);
		}
	}

	[Fact]
	public void Set_ReplacesAddsAndRemoves_KeepingButtonSetsUnique()
	{
		var a = new ButtonCombo(PadButtons.Options | PadButtons.Create, new KeyChord(KeyModifiers.Control, 0x52));
		var b = new ButtonCombo(PadButtons.L1 | PadButtons.R1, new KeyChord(KeyModifiers.None, 0x74));
		ComboSet set = ComboSet.Empty.Add(a).Add(b);
		Assert.Equal(2, set.Count);
		Assert.Equal(set, set.Add(a with { Keys = new KeyChord(KeyModifiers.None, 0x75) }));
		ComboSet replaced = set.Replace(1, b with { Buttons = a.Buttons });
		Assert.Equal([b with { Buttons = a.Buttons }], replaced.Items);
		Assert.Equal([b], set.RemoveAt(0).Items);
		Assert.Equal(PadButtons.Options | PadButtons.Create | PadButtons.L1 | PadButtons.R1, set.AllButtons);
	}
}
