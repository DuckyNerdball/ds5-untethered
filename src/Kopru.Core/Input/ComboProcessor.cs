// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Kopru.Core.Input;

// The user's button combos (ComboSet): pressing all buttons of a combo together holds its keyboard shortcut down through the
// IInputSink until one of them is let go. Works on the 63-byte input body in place, after the PS shortcuts and before mouse
// mode, the remapping and the tuning, so it sees the physical buttons and works the same in a game and in Mouse Mode.
//
// Detection:
// - a combo matches when all of its buttons go down within PressWindow of its first one (any order; each combo counts
//   from its own first button);
// - only fresh presses count: a combo button that was already down and given to the game (or used by another combo) keeps
//   every combo with it from matching until it is released;
// - when the pressed buttons complete one combo but could still become a bigger one (A+B pressed, A+B+C configured, the
//   window still open), it waits for the bigger one until the window closes; then the biggest complete combo wins (the
//   first in the list on a tie);
// - the shortcut goes down when the combo matches and up when the first of its buttons is released (release order does
//   not matter); the other buttons stay used until each is released, so nothing fires again while any of them is held,
//   and a smaller combo inside a held bigger one never fires.
//
// Swallowing (what the game, or Mouse Mode, sees):
// - buttons that belong to no combo pass at once, untouched: with no combos the body is not even decoded;
// - a combo button going down is held back while a combo with it can still match (at most PressWindow). If the combo
//   matches, the game never sees its buttons (until each is released). If not, the button goes to the game late, when the
//   window closes; one let go inside the window still reaches the game as a TapLength press.
// So a combo never leaks a press to the game (Options + Create does not open the game's menu), at the cost of up to
// PressWindow of latency on the buttons used in combos, and on those only.
//
// Apply runs on the input thread; Combos and Sink may be set from any thread; Reset may be called from any thread (a lock
// keeps it apart from Apply).
public sealed class ComboProcessor
{
	public const int Buttons0 = 7, Buttons1 = 8, Buttons2 = 9, LeftTrigger = 4, RightTrigger = 5;

	public static readonly TimeSpan DefaultPressWindow = TimeSpan.FromMilliseconds(80);

	// A held-back button let go inside the window reaches the game for this long (3 frames at 60 fps).
	public static readonly TimeSpan TapLength = TimeSpan.FromMilliseconds(50);

	private readonly TimeProvider time;
	private readonly object gate = new();
	private volatile ComboSet combos = ComboSet.Empty;
	private volatile IInputSink sink;

	private ComboSet applied = ComboSet.Empty;
	private PadButtons previous;
	// Held back from the game while a combo may still match, and when each button went down.
	private PadButtons pending;
	private readonly long[] pressedAt = new long[32];
	// Hidden from the game until released (the buttons of a combo that matched).
	private PadButtons swallowed;
	// Held-back buttons let go inside the window: shown to the game until tapUntil[bit].
	private PadButtons tapping;
	private readonly long[] tapUntil = new long[32];
	// The combos whose shortcut is down, and how many of them hold each key.
	private readonly List<ButtonCombo> held = [];
	private readonly int[] keyCount = new int[256];

	public ComboProcessor(IInputSink? sink = null, TimeProvider? time = null)
	{
		this.sink = sink ?? NullInputSink.Instance;
		this.time = time ?? TimeProvider.System;
	}

	public TimeSpan PressWindow { get; init; } = DefaultPressWindow;

	public ComboSet Combos
	{
		get => combos;
		set => combos = value ?? ComboSet.Empty;
	}

	public IInputSink Sink
	{
		get => sink;
		set => sink = value ?? NullInputSink.Instance;
	}

	// One line per match (input thread; tests replace it).
	public Action<string> Log { get; set; } = Diagnostics.AppLog.Write;

	// Lets go of every shortcut still down and forgets everything in progress (a connection opened or closed).
	public void Reset()
	{
		lock (gate)
		{
			ReleaseAllKeys(sink);
			previous = pending = swallowed = tapping = PadButtons.None;
		}
	}

	public void Apply(Span<byte> body)
	{
		if (body.Length <= Buttons2)
		{
			return;
		}
		lock (gate)
		{
			ComboSet set = combos;
			IInputSink output = sink;
			if (!ReferenceEquals(set, applied))
			{
				// The combos changed: shortcuts held for old ones go up, held-back buttons go to the game; buttons already used
				// stay used until released.
				ReleaseAllKeys(output);
				pending = PadButtons.None;
				applied = set;
			}
			if (set.IsEmpty && swallowed == PadButtons.None && tapping == PadButtons.None)
			{
				previous = PadButtons.None;
				return;
			}
			long now = time.GetTimestamp();
			PadButtons down = InputSnapshot.DecodeButtons(body[Buttons0], body[Buttons1], body[Buttons2]) & ButtonCombo.ChoosableBits;
			PadButtons pressed = down & ~previous;
			PadButtons released = previous & ~down;
			previous = down;

			// The first button of a held combo let go: its shortcut goes up.
			for (int i = held.Count - 1; i >= 0; i--)
			{
				if ((held[i].Buttons & released) != 0)
				{
					ReleaseKeys(output, held[i].Keys);
					held.RemoveAt(i);
				}
			}
			swallowed &= down;
			PadButtons letGo = pending & released;
			if (letGo != PadButtons.None)
			{
				pending &= ~letGo;
				StartTap(letGo, now);
			}
			// A tap ends on time, or at once when its button goes down again (that press is a new one).
			if (tapping != PadButtons.None)
			{
				tapping &= ~pressed;
				for (int bit = 0; bit < 32; bit++)
				{
					var b = (PadButtons)(1u << bit);
					if ((tapping & b) != 0 && now >= tapUntil[bit])
					{
						tapping &= ~b;
					}
				}
			}

			PadButtons fresh = pressed & set.AllButtons;
			if (fresh != PadButtons.None)
			{
				for (int bit = 0; bit < 32; bit++)
				{
					if (((uint)fresh & (1u << bit)) != 0)
					{
						pressedAt[bit] = now;
					}
				}
				pending |= fresh;
			}
			if (pending != PadButtons.None)
			{
				Decide(set, down, now, output);
			}
			Write(body, pending | swallowed, tapping);
		}
	}

	// Matches, waits or lets the held-back buttons go to the game.
	private void Decide(ComboSet set, PadButtons down, long now, IInputSink output)
	{
		long window = (long)(PressWindow.TotalSeconds * time.TimestampFrequency);
		while (pending != PadButtons.None)
		{
			ButtonCombo? best = null;
			PadButtons wanted = PadButtons.None;
			List<PadButtons>? incomplete = null;
			foreach (ButtonCombo c in set.Items)
			{
				// Out of the running: one of its buttons is down but already given to the game or used, or none is pending.
				if ((c.Buttons & down & ~pending) != 0 || (c.Buttons & pending) == 0)
				{
					continue;
				}
				(long first, long last) = PressSpan(c.Buttons & pending);
				if ((c.Buttons & ~pending) == 0)
				{
					// Complete: all of its buttons went down within the window.
					if (last - first < window && (best == null || c.ButtonCount > best.ButtonCount))
					{
						best = c;
					}
				}
				else if (now - first < window)
				{
					// Still possible: its first button went down less than the window ago.
					wanted |= c.Buttons & pending;
					(incomplete ??= []).Add(c.Buttons);
				}
			}
			if (best != null && !(incomplete?.Any(c => (c & best.Buttons) == best.Buttons) ?? false))
			{
				Fire(best, output, now);
				pending &= ~best.Buttons;
				swallowed |= best.Buttons;
				continue;
			}
			if (best != null)
			{
				// A bigger combo with these buttons may still come: wait for it.
				wanted |= best.Buttons;
			}
			// What no combo can use any more goes to the game now.
			pending &= wanted;
			break;
		}
	}

	// The earliest and latest press time of these (pending) buttons.
	private (long First, long Last) PressSpan(PadButtons buttons)
	{
		long first = long.MaxValue, last = long.MinValue;
		for (int bit = 0; bit < 32; bit++)
		{
			if (((uint)buttons & (1u << bit)) != 0)
			{
				first = Math.Min(first, pressedAt[bit]);
				last = Math.Max(last, pressedAt[bit]);
			}
		}
		return (first, last);
	}

	private void Fire(ButtonCombo combo, IInputSink output, long now)
	{
		foreach (ushort m in combo.Keys.ModifierKeys())
		{
			KeyDown(output, m);
		}
		KeyDown(output, combo.Keys.Key);
		held.Add(combo);
		double ms = (now - PressSpan(combo.Buttons).First) * 1000.0 / time.TimestampFrequency;
		try
		{
			Log(string.Create(CultureInfo.InvariantCulture, $"combo: {combo} ({ms:F0} ms after its first button)"));
		}
		catch (Exception)
		{
			// Logging never breaks input.
		}
	}

	private void ReleaseKeys(IInputSink output, KeyChord keys)
	{
		KeyUp(output, keys.Key);
		foreach (ushort m in keys.ModifierKeys().Reverse())
		{
			KeyUp(output, m);
		}
	}

	private void ReleaseAllKeys(IInputSink output)
	{
		for (int i = held.Count - 1; i >= 0; i--)
		{
			ReleaseKeys(output, held[i].Keys);
		}
		held.Clear();
	}

	// Two combos can share a key (both with Ctrl): it goes up when the last of them lets go.
	private void KeyDown(IInputSink output, ushort key)
	{
		if (keyCount[key & 0xFF]++ == 0)
		{
			Send(output, key, true);
		}
	}

	private void KeyUp(IInputSink output, ushort key)
	{
		ref int count = ref keyCount[key & 0xFF];
		if (count > 0 && --count == 0)
		{
			Send(output, key, false);
		}
	}

	private static void Send(IInputSink output, ushort key, bool down)
	{
		try
		{
			output.Key(key, down);
		}
		catch (Exception)
		{
			// The sink must not throw; input goes on regardless.
		}
	}

	private void StartTap(PadButtons buttons, long now)
	{
		long until = now + (long)(TapLength.TotalSeconds * time.TimestampFrequency);
		for (int bit = 0; bit < 32; bit++)
		{
			if (((uint)buttons & (1u << bit)) != 0)
			{
				tapUntil[bit] = until;
			}
		}
		tapping |= buttons;
	}

	// Hides and shows buttons in the body (the D-pad through its hat; a hidden trigger reads released, a tapped one full).
	internal static void Write(Span<byte> body, PadButtons hide, PadButtons show)
	{
		if (hide == PadButtons.None && show == PadButtons.None)
		{
			return;
		}
		foreach (DsButton b in ButtonCombo.Choosable)
		{
			PadButtons bit = ButtonCombo.BitOf(b);
			if (((hide | show) & bit) == 0 || b is DsButton.DpadUp or DsButton.DpadDown or DsButton.DpadLeft or DsButton.DpadRight)
			{
				continue;
			}
			(int offset, byte mask) = ButtonRemap.Location(b);
			if ((hide & bit) != 0)
			{
				body[offset] &= unchecked((byte)~mask);
			}
			else
			{
				body[offset] |= mask;
			}
		}
		const PadButtons Dpad = PadButtons.DpadUp | PadButtons.DpadDown | PadButtons.DpadLeft | PadButtons.DpadRight;
		if (((hide | show) & Dpad) != 0)
		{
			// Direction bits: 1 up, 2 right, 4 down, 8 left (ButtonRemap's order).
			int dirs = ButtonRemap.DirectionsOf(body[Buttons0] & ButtonRemap.HatMask);
			dirs &= ~DirBits(hide);
			dirs |= DirBits(show);
			body[Buttons0] = (byte)((body[Buttons0] & 0xF0) | ButtonRemap.HatOf(dirs));
		}
		if (body.Length > RightTrigger)
		{
			if ((hide & PadButtons.L2) != 0)
			{
				body[LeftTrigger] = 0;
			}
			else if ((show & PadButtons.L2) != 0)
			{
				body[LeftTrigger] = 255;
			}
			if ((hide & PadButtons.R2) != 0)
			{
				body[RightTrigger] = 0;
			}
			else if ((show & PadButtons.R2) != 0)
			{
				body[RightTrigger] = 255;
			}
		}
	}

	private static int DirBits(PadButtons b) =>
		((b & PadButtons.DpadUp) != 0 ? 1 : 0) | ((b & PadButtons.DpadRight) != 0 ? 2 : 0)
		| ((b & PadButtons.DpadDown) != 0 ? 4 : 0) | ((b & PadButtons.DpadLeft) != 0 ? 8 : 0);
}
