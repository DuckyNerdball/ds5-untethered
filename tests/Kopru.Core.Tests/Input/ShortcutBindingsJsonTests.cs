// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Kopru.Core.Input;

namespace Kopru.Core.Tests;

// How the PS shortcut buttons are read from settings.json.
public class ShortcutBindingsJsonTests
{
	[Theory]
	[InlineData("{}", DsButton.DpadRight, DsButton.Triangle)]
	[InlineData("""{ "PowerOff": "R3" }""", DsButton.DpadRight, DsButton.R3)]
	[InlineData("""{ "NextProfile": "None", "PowerOff": "DpadRight" }""", DsButton.None, DsButton.DpadRight)]
	[InlineData("""{ "NextProfile": "BackButton9", "PowerOff": null }""", DsButton.None, DsButton.None)]
	[InlineData("""{ "NextProfile": 9, "PowerOff": 999 }""", DsButton.L1, DsButton.None)]
	[InlineData("""{ "NextProfile": ["L1"], "PowerOff": { "a": 1 }, "OpenApp": "L1", "Later": { "b": [2] } }""", DsButton.None, DsButton.None)]
	[InlineData("\"L1\"", DsButton.DpadRight, DsButton.Triangle)]
	[InlineData("[1, [2]]", DsButton.DpadRight, DsButton.Triangle)]
	public void Bindings_ReadFromAnyFile(string json, DsButton next, DsButton power)
	{
		ShortcutBindings read = JsonSerializer.Deserialize<ShortcutBindings>(json)!;
		Assert.Equal(new ShortcutBindings { NextProfile = next, PowerOff = power }, read);
		Assert.Equal(read, JsonSerializer.Deserialize<ShortcutBindings>(JsonSerializer.Serialize(read)));
	}
}
