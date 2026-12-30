// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kopru.Core.Input;

// Immutable so the UI can publish all six bindings together to the input thread.
// DsButton.None disables an action. PS is always the modifier.
[JsonConverter(typeof(ShortcutBindingsJsonConverter))]
public sealed record ShortcutBindings
{
	public static ShortcutBindings Default { get; } = new();
	public static IReadOnlyList<ShortcutAction> Actions { get; } = Array.AsReadOnly(new[]
	{
		ShortcutAction.PreviousProfile, ShortcutAction.NextProfile, ShortcutAction.HapticsUp,
		ShortcutAction.HapticsDown, ShortcutAction.ToggleDesktopMode, ShortcutAction.PowerOff
	});

	public DsButton PreviousProfile { get; init; } = DsButton.DpadLeft;
	public DsButton NextProfile { get; init; } = DsButton.DpadRight;
	public DsButton HapticsUp { get; init; } = DsButton.DpadUp;
	public DsButton HapticsDown { get; init; } = DsButton.DpadDown;
	public DsButton ToggleDesktopMode { get; init; } = DsButton.Options;
	public DsButton PowerOff { get; init; } = DsButton.Triangle;

	public DsButton Get(ShortcutAction action) => action switch
	{
		ShortcutAction.PreviousProfile => PreviousProfile,
		ShortcutAction.NextProfile => NextProfile,
		ShortcutAction.HapticsUp => HapticsUp,
		ShortcutAction.HapticsDown => HapticsDown,
		ShortcutAction.ToggleDesktopMode => ToggleDesktopMode,
		ShortcutAction.PowerOff => PowerOff,
		_ => throw new ArgumentOutOfRangeException(nameof(action))
	};

	public ShortcutBindings With(ShortcutAction action, DsButton button) => action switch
	{
		ShortcutAction.PreviousProfile => this with { PreviousProfile = button },
		ShortcutAction.NextProfile => this with { NextProfile = button },
		ShortcutAction.HapticsUp => this with { HapticsUp = button },
		ShortcutAction.HapticsDown => this with { HapticsDown = button },
		ShortcutAction.ToggleDesktopMode => this with { ToggleDesktopMode = button },
		ShortcutAction.PowerOff => this with { PowerOff = button },
		_ => throw new ArgumentOutOfRangeException(nameof(action))
	};

	// Old or hand-edited settings: never execute two actions for one button.
	public ShortcutBindings Validated()
	{
		PadButtons used = PadButtons.None;
		var result = this;
		foreach (var action in Actions)
		{
			DsButton button = Get(action);
			if (button == DsButton.None) continue;
			PadButtons bit = ButtonCombo.BitOf(button);
			if (bit == PadButtons.None || (used & bit) != 0)
			{
				result = result.With(action, DsButton.None);
			}
			used |= bit;
		}
		return result;
	}

	// Reads { "PreviousProfile": "DpadLeft", ... }: a missing action keeps its default, a button this version does not know
	// turns that action off, anything else is skipped, so a file from another version never resets the other settings.
	internal static ShortcutBindings Read(ref Utf8JsonReader reader)
	{
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			reader.Skip();
			return Default;
		}
		ShortcutBindings result = Default;
		while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
		{
			bool known = LenientEnum.TryParse(reader.GetString(), out ShortcutAction action) && Actions.Contains(action);
			reader.Read();
			if (!known)
			{
				reader.Skip();
				continue;
			}
			DsButton button = DsButton.None;
			if (reader.TokenType == JsonTokenType.String)
			{
				LenientEnum.TryParse(reader.GetString(), out button);
			}
			else if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int n) && Enum.IsDefined((DsButton)n))
			{
				button = (DsButton)n;
			}
			else
			{
				reader.Skip();
			}
			result = result.With(action, button);
		}
		return result;
	}

	internal void Write(Utf8JsonWriter writer)
	{
		writer.WriteStartObject();
		foreach (ShortcutAction action in Actions)
		{
			writer.WriteString(action.ToString(), Get(action).ToString());
		}
		writer.WriteEndObject();
	}
}

// Null stays null (AppSettings.PsBindings: a file from before the bindings).
public sealed class ShortcutBindingsJsonConverter : JsonConverter<ShortcutBindings>
{
	public override ShortcutBindings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		ShortcutBindings.Read(ref reader);

	public override void Write(Utf8JsonWriter writer, ShortcutBindings value, JsonSerializerOptions options) => value.Write(writer);
}
