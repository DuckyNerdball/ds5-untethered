// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kopru.Core.Input;

// The modifier keys of a keyboard shortcut.
[Flags]
public enum KeyModifiers
{
	None = 0,
	Control = 1,
	Shift = 2,
	Alt = 4,
	Windows = 8
}

// A keyboard shortcut: modifiers held around one key (a Windows virtual key code from ComboKeys.All).
public readonly record struct KeyChord(KeyModifiers Modifiers, ushort Key)
{
	public bool IsValid => ComboKeys.IsKnown(Key) && (Modifiers & ~ComboKeys.AllModifiers) == 0;

	// The modifiers' virtual keys in press order (Ctrl, Shift, Alt, Win).
	public IEnumerable<ushort> ModifierKeys()
	{
		if ((Modifiers & KeyModifiers.Control) != 0)
		{
			yield return VirtualKeys.Control;
		}
		if ((Modifiers & KeyModifiers.Shift) != 0)
		{
			yield return VirtualKeys.Shift;
		}
		if ((Modifiers & KeyModifiers.Alt) != 0)
		{
			yield return VirtualKeys.Alt;
		}
		if ((Modifiers & KeyModifiers.Windows) != 0)
		{
			yield return VirtualKeys.LeftWindows;
		}
	}

	// "Ctrl+Shift+R": the saved form (invariant key names, ComboKeys.Name), also used in the log.
	public override string ToString()
	{
		var sb = new StringBuilder();
		foreach ((KeyModifiers m, string name) in ComboKeys.ModifierNames)
		{
			if ((Modifiers & m) != 0)
			{
				sb.Append(name).Append('+');
			}
		}
		return sb.Append(ComboKeys.Name(Key) ?? "?").ToString();
	}

	// Reads the saved form ("Ctrl+R", case ignored, spaces allowed); false for an unknown name, no key or two keys.
	public static bool TryParse(string? text, out KeyChord chord)
	{
		chord = default;
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		KeyModifiers mods = KeyModifiers.None;
		ushort key = 0;
		// "Ctrl++" would be Ctrl and a plus key: no such key in the table, so a plain split is enough.
		foreach (string raw in text.Split('+'))
		{
			string part = raw.Trim();
			if (ComboKeys.ModifierOf(part) is KeyModifiers m)
			{
				mods |= m;
			}
			else if (key == 0 && ComboKeys.Parse(part) is ushort vk)
			{
				key = vk;
			}
			else
			{
				return false;
			}
		}
		chord = new KeyChord(mods, key);
		return chord.IsValid;
	}
}

// The keys a combo can press: letters, digits, F1-F24, the editing and navigation block, the numpad and the media and
// volume keys. Keys whose character depends on the keyboard layout (punctuation) are left out: their names would lie
// on half the keyboards. Each has an invariant name (saved in settings.json and logged).
public static class ComboKeys
{
	public const KeyModifiers AllModifiers = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Windows;

	public static IReadOnlyList<(KeyModifiers Modifier, string Name)> ModifierNames { get; } =
		[(KeyModifiers.Control, "Ctrl"), (KeyModifiers.Shift, "Shift"), (KeyModifiers.Alt, "Alt"), (KeyModifiers.Windows, "Win")];

	// Every key, in the order the picker lists them.
	public static IReadOnlyList<(ushort Key, string Name)> All { get; } = Build();

	private static readonly Dictionary<ushort, string> Names = All.ToDictionary(k => k.Key, k => k.Name);
	private static readonly Dictionary<string, ushort> ByName = All.ToDictionary(k => k.Name, k => k.Key, StringComparer.OrdinalIgnoreCase);

	public static bool IsKnown(ushort key) => Names.ContainsKey(key);

	public static string? Name(ushort key) => Names.TryGetValue(key, out string? name) ? name : null;

	public static ushort? Parse(string name) => ByName.TryGetValue(name, out ushort key) ? key : null;

	public static KeyModifiers? ModifierOf(string name) => name.ToUpperInvariant() switch
	{
		"CTRL" or "CONTROL" => KeyModifiers.Control,
		"SHIFT" => KeyModifiers.Shift,
		"ALT" => KeyModifiers.Alt,
		"WIN" or "WINDOWS" => KeyModifiers.Windows,
		_ => null
	};

	private static List<(ushort, string)> Build()
	{
		List<(ushort, string)> keys = [];
		for (char c = 'A'; c <= 'Z'; c++)
		{
			keys.Add((c, c.ToString()));
		}
		for (char c = '0'; c <= '9'; c++)
		{
			keys.Add((c, c.ToString()));
		}
		for (int f = 1; f <= 24; f++)
		{
			keys.Add(((ushort)(0x6F + f), "F" + f));
		}
		keys.AddRange([
			(VirtualKeys.Space, "Space"), (VirtualKeys.Enter, "Enter"), (VirtualKeys.Tab, "Tab"), (VirtualKeys.Escape, "Esc"),
			(VirtualKeys.Backspace, "Backspace"), (VirtualKeys.Delete, "Delete"), (VirtualKeys.Insert, "Insert"),
			(VirtualKeys.Home, "Home"), (VirtualKeys.End, "End"), (VirtualKeys.PageUp, "PageUp"), (VirtualKeys.PageDown, "PageDown"),
			(VirtualKeys.Up, "Up"), (VirtualKeys.Down, "Down"), (VirtualKeys.Left, "Left"), (VirtualKeys.Right, "Right"),
			(VirtualKeys.PrintScreen, "PrintScreen"), (VirtualKeys.Pause, "Pause")
		]);
		for (int n = 0; n <= 9; n++)
		{
			keys.Add(((ushort)(VirtualKeys.Numpad0 + n), "Num" + n));
		}
		keys.AddRange([
			(VirtualKeys.Multiply, "NumMultiply"), (VirtualKeys.Add, "NumAdd"), (VirtualKeys.Subtract, "NumSubtract"),
			(VirtualKeys.Decimal, "NumDecimal"), (VirtualKeys.Divide, "NumDivide"),
			(VirtualKeys.VolumeMute, "VolumeMute"), (VirtualKeys.VolumeDown, "VolumeDown"), (VirtualKeys.VolumeUp, "VolumeUp"),
			(VirtualKeys.MediaPlayPause, "PlayPause"), (VirtualKeys.MediaNextTrack, "NextTrack"), (VirtualKeys.MediaPreviousTrack, "PreviousTrack")
		]);
		return keys;
	}
}

// One button combination and the keyboard shortcut it presses.
public sealed record ButtonCombo(PadButtons Buttons, KeyChord Keys)
{
	public const int MinButtons = 2, MaxButtons = 4;

	// The buttons a combo can use, in display order (also the order of the editor's chips). PS is left out (it is the
	// modifier of the built-in shortcuts, ShortcutProcessor), so is Mute (the mic button) and the Edge's extra buttons.
	public static IReadOnlyList<DsButton> Choosable { get; } =
	[
		DsButton.Cross, DsButton.Circle, DsButton.Square, DsButton.Triangle, DsButton.DpadUp, DsButton.DpadDown, DsButton.DpadLeft,
		DsButton.DpadRight, DsButton.L1, DsButton.R1, DsButton.L2, DsButton.R2, DsButton.L3, DsButton.R3, DsButton.Create,
		DsButton.Options, DsButton.Touchpad
	];

	// The input bit of a choosable button (None for any other).
	public static PadButtons BitOf(DsButton button) => button switch
	{
		DsButton.Cross => PadButtons.Cross,
		DsButton.Circle => PadButtons.Circle,
		DsButton.Square => PadButtons.Square,
		DsButton.Triangle => PadButtons.Triangle,
		DsButton.DpadUp => PadButtons.DpadUp,
		DsButton.DpadDown => PadButtons.DpadDown,
		DsButton.DpadLeft => PadButtons.DpadLeft,
		DsButton.DpadRight => PadButtons.DpadRight,
		DsButton.L1 => PadButtons.L1,
		DsButton.R1 => PadButtons.R1,
		DsButton.L2 => PadButtons.L2,
		DsButton.R2 => PadButtons.R2,
		DsButton.L3 => PadButtons.L3,
		DsButton.R3 => PadButtons.R3,
		DsButton.Create => PadButtons.Create,
		DsButton.Options => PadButtons.Options,
		DsButton.Touchpad => PadButtons.Touchpad,
		_ => PadButtons.None
	};

	public static PadButtons BitsOf(IEnumerable<DsButton> buttons)
	{
		PadButtons bits = PadButtons.None;
		foreach (DsButton b in buttons)
		{
			bits |= BitOf(b);
		}
		return bits;
	}

	// The buttons in display order.
	public IReadOnlyList<DsButton> ButtonList => Choosable.Where(b => (Buttons & BitOf(b)) != 0).ToList();

	public int ButtonCount => System.Numerics.BitOperations.PopCount((uint)Buttons);

	// 2 to 4 choosable buttons and a known key.
	public bool IsValid => ButtonCount is >= MinButtons and <= MaxButtons && (Buttons & ~ChoosableBits) == 0 && Keys.IsValid;

	internal static readonly PadButtons ChoosableBits = BitsOf(Choosable);

	// "Options+Create -> Ctrl+R" (the log line).
	public override string ToString() => string.Join("+", ButtonList) + " -> " + Keys;
}

// The user's combos: immutable, with value equality (it sits in ControllerSettings, compared by value and swapped as a whole
// for the input thread). Saved as [{ "Buttons": ["Options", "Create"], "Keys": "Ctrl+R" }, ...]; an entry that is not valid
// (unknown button or key name, too few or too many buttons, a button set already used) is dropped on reading, so a file from
// another version never fails the whole settings file.
[JsonConverter(typeof(ComboSetJsonConverter))]
public sealed class ComboSet : IEquatable<ComboSet>
{
	public const int MaxCombos = 32;

	public static ComboSet Empty { get; } = new([]);

	private readonly ButtonCombo[] _items;

	private ComboSet(ButtonCombo[] items)
	{
		_items = items;
		foreach (ButtonCombo c in items)
		{
			AllButtons |= c.Buttons;
		}
	}

	// Valid combos only, the first of two with the same buttons kept, at most MaxCombos.
	public static ComboSet From(IEnumerable<ButtonCombo> combos)
	{
		List<ButtonCombo> kept = [];
		foreach (ButtonCombo c in combos)
		{
			if (c != null && c.IsValid && kept.Count < MaxCombos && !kept.Any(k => k.Buttons == c.Buttons))
			{
				kept.Add(c);
			}
		}
		return kept.Count == 0 ? Empty : new ComboSet([.. kept]);
	}

	public IReadOnlyList<ButtonCombo> Items => _items;

	public int Count => _items.Length;

	public bool IsEmpty => _items.Length == 0;

	// Every button used by some combo.
	public PadButtons AllButtons { get; }

	// The index of the combo with exactly these buttons, or -1.
	public int IndexOf(PadButtons buttons) => Array.FindIndex(_items, c => c.Buttons == buttons);

	public ComboSet Add(ButtonCombo combo) => From(_items.Append(combo));

	// Replaces the combo at index (another combo with the same buttons is dropped).
	public ComboSet Replace(int index, ButtonCombo combo)
	{
		if (index < 0 || index >= _items.Length)
		{
			return Add(combo);
		}
		var next = (ButtonCombo[])_items.Clone();
		next[index] = combo;
		return From(next.Where((c, i) => i == index || c.Buttons != combo.Buttons));
	}

	public ComboSet RemoveAt(int index) =>
		index < 0 || index >= _items.Length ? this : From(_items.Where((_, i) => i != index));

	public bool Equals(ComboSet? other) => other is not null && _items.AsSpan().SequenceEqual(other._items);

	public override bool Equals(object? obj) => obj is ComboSet other && Equals(other);

	public override int GetHashCode()
	{
		var h = new HashCode();
		foreach (ButtonCombo c in _items)
		{
			h.Add(c);
		}
		return h.ToHashCode();
	}

	public static bool operator ==(ComboSet? a, ComboSet? b) => a is null ? b is null : a.Equals(b);

	public static bool operator !=(ComboSet? a, ComboSet? b) => !(a == b);

	internal static ComboSet Read(ref Utf8JsonReader reader)
	{
		if (reader.TokenType != JsonTokenType.StartArray)
		{
			reader.Skip();
			return Empty;
		}
		List<ButtonCombo> combos = [];
		while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
		{
			if (ReadOne(ref reader) is { } combo)
			{
				combos.Add(combo);
			}
		}
		return From(combos);
	}

	private static ButtonCombo? ReadOne(ref Utf8JsonReader reader)
	{
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			reader.Skip();
			return null;
		}
		PadButtons buttons = PadButtons.None;
		bool badButton = false;
		KeyChord? keys = null;
		while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
		{
			string? name = reader.GetString();
			reader.Read();
			if (string.Equals(name, "Buttons", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.StartArray)
			{
				while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
				{
					if (reader.TokenType == JsonTokenType.String && LenientEnum.TryParse(reader.GetString(), out DsButton b)
						&& ButtonCombo.BitOf(b) is var bit && bit != PadButtons.None)
					{
						buttons |= bit;
					}
					else
					{
						badButton = true;
						reader.Skip();
					}
				}
			}
			else if (string.Equals(name, "Keys", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.String
				&& KeyChord.TryParse(reader.GetString(), out KeyChord chord))
			{
				keys = chord;
			}
			else
			{
				reader.Skip();
			}
		}
		// A button this version does not know: the combo would fire on fewer buttons than the user picked, so it is dropped.
		return badButton || keys is not { } k ? null : new ButtonCombo(buttons, k);
	}

	internal void Write(Utf8JsonWriter writer)
	{
		writer.WriteStartArray();
		foreach (ButtonCombo c in _items)
		{
			writer.WriteStartObject();
			writer.WriteStartArray("Buttons");
			foreach (DsButton b in c.ButtonList)
			{
				writer.WriteStringValue(b.ToString());
			}
			writer.WriteEndArray();
			// Raw: the default encoder would write the plus as \u002B. The text is only letters, digits and pluses.
			writer.WritePropertyName("Keys");
			writer.WriteRawValue("\"" + c.Keys + "\"", skipInputValidation: false);
			writer.WriteEndObject();
		}
		writer.WriteEndArray();
	}
}

public sealed class ComboSetJsonConverter : JsonConverter<ComboSet>
{
	public override bool HandleNull => true;

	public override ComboSet Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.Null ? ComboSet.Empty : ComboSet.Read(ref reader);

	public override void Write(Utf8JsonWriter writer, ComboSet value, JsonSerializerOptions options) =>
		(value ?? ComboSet.Empty).Write(writer);
}
