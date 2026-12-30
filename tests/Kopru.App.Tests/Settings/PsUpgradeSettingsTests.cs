// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Input;

namespace Kopru.App.Tests;

// Before the PS bindings, "PS: Open The App" and "PS: Hold To Turn Off" worked only with the shortcuts switch on: a file
// from then with the switch off loads both as off, so an update keeps what the PS button did.
public sealed class PsUpgradeSettingsTests : IDisposable
{
	private readonly string path = Path.Combine(Path.GetTempPath(), $"kopru-ps-upgrade-{Guid.NewGuid():N}.json");

	public void Dispose() => File.Delete(path);

	private (SettingsState State, FakeControllerService Fake) Load(string? json = null)
	{
		if (json != null)
		{
			File.WriteAllText(path, json);
		}
		var fake = new FakeControllerService(animate: false);
		return (new SettingsState(fake, new JsonSettingsStore(path)), fake);
	}

	private static void Check((SettingsState State, FakeControllerService Fake) loaded, bool shortcuts, bool opensApp, bool holdPowersOff)
	{
		Assert.Equal((shortcuts, opensApp, holdPowersOff), (loaded.State.ShortcutsEnabled, loaded.State.PsOpensApp, loaded.State.PsHoldPowersOff));
		Assert.Equal((shortcuts, opensApp, holdPowersOff),
			(loaded.Fake.Settings.ShortcutsEnabled, loaded.Fake.Settings.PsOpensApp, loaded.Fake.Settings.PsHoldPowersOff));
	}

	[AvaloniaTheory]
	[InlineData("""{ "ShortcutsEnabled": false }""")]
	[InlineData("""{ "ShortcutsEnabled": false, "PsOpensApp": true, "PsHoldPowersOff": true }""")]
	[InlineData("""{ "ShortcutsEnabled": false, "PsOpensApp": true, "PsHoldPowersOff": true, "PsBindings": null }""")]
	public void OldFile_WithShortcutsOff_LoadsBothOff_AndKeepsThemOff(string json)
	{
		var loaded = Load(json);
		Check(loaded, shortcuts: false, opensApp: false, holdPowersOff: false);
		Assert.Equal(ShortcutBindings.Default, loaded.State.PsBindings);

		// Saved by this version: still off, and from now on the user's own choice.
		loaded.State.GameHapticsLevel = 120;
		loaded.State.SaveNow();
		Check(Load(), shortcuts: false, opensApp: false, holdPowersOff: false);
		(SettingsState state, _) = Load();
		state.PsOpensApp = true;
		state.PsHoldPowersOff = true;
		state.SaveNow();
		Check(Load(), shortcuts: false, opensApp: true, holdPowersOff: true);
	}

	[AvaloniaTheory]
	[InlineData("{}", true, false)]
	[InlineData("""{ "ShortcutsEnabled": true, "PsOpensApp": true, "PsHoldPowersOff": true }""", true, true)]
	[InlineData("""{ "ShortcutsEnabled": true, "PsOpensApp": false, "PsHoldPowersOff": false }""", false, false)]
	public void OldFile_WithShortcutsOn_IsUnchanged(string json, bool opensApp, bool holdPowersOff) =>
		Check(Load(json), shortcuts: true, opensApp, holdPowersOff);

	[AvaloniaFact]
	public void NewFile_WithShortcutsOff_KeepsTheSavedValues()
	{
		Check(Load("""{ "ShortcutsEnabled": false, "PsOpensApp": true, "PsBindings": {} }"""), shortcuts: false, opensApp: true, holdPowersOff: false);
		Check(Load("""{ "ShortcutsEnabled": false, "PsOpensApp": false, "PsHoldPowersOff": true, "PsBindings": { "PowerOff": "R3" } }"""),
			shortcuts: false, opensApp: false, holdPowersOff: true);
	}

	[AvaloniaFact]
	public void FreshInstall_HasTheDefaults() => Check(Load(), shortcuts: true, opensApp: true, holdPowersOff: false);

	[AvaloniaFact]
	public void Bindings_RoundTrip_ThroughTheFile_AsNames()
	{
		(SettingsState state, _) = Load();
		var mine = new ShortcutBindings { NextProfile = DsButton.None, PowerOff = DsButton.DpadRight };
		state.PsBindings = mine;
		state.ShortcutsEnabled = false;
		state.SaveNow();
		Assert.Contains("\"PowerOff\": \"DpadRight\"", File.ReadAllText(path));
		var again = Load();
		Check(again, shortcuts: false, opensApp: true, holdPowersOff: false);
		Assert.Equal(mine, again.State.PsBindings);
		Assert.Equal(mine, again.Fake.Settings.PsBindings);
	}

	// Bindings this version cannot read never cost the user the other settings.
	[AvaloniaTheory]
	[InlineData("""{ "NextProfile": "SomethingNew", "PowerOff": null }""")]
	[InlineData("\"broken\"")]
	[InlineData("[1, 2]")]
	public void UnreadableBindings_LeaveTheOtherSettingsAlone(string bindings)
	{
		var loaded = Load($$"""{ "GameHapticsLevel": 120, "PsBindings": {{bindings}}, "ShortcutsEnabled": false, "RumbleLevel": 70 }""");
		Assert.Equal(120, loaded.State.GameHapticsLevel);
		Assert.Equal(70, loaded.State.RumbleLevel);
		Assert.Equal(DsButton.DpadLeft, loaded.State.PsBindings.PreviousProfile);
		Check(loaded, shortcuts: false, opensApp: true, holdPowersOff: false);
	}
}
