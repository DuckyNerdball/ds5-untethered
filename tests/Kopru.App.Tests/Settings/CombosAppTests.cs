// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Input;
using Kopru.Core.Localization;
using KeyModifiers = Kopru.Core.Input.KeyModifiers;

namespace Kopru.App.Tests;

// Keyboard shortcut combos (Settings > Shortcuts): the editor, the list, what reaches the service and what is saved.
public class CombosAppTests
{
	private static (MainWindowViewModel Vm, FakeControllerService Fake, MemorySettingsStore Store) NewViewModel(AppSettings? saved = null)
	{
		var fake = new FakeControllerService(ControllerKind.DualSense, animate: false);
		var store = new MemorySettingsStore(saved ?? new AppSettings());
		var vm = new MainWindowViewModel(fake, new AppEnvironment(store));
		vm.Sticks.StopPreview();
		return (vm, fake, store);
	}

	private static void Pick(ComboEditorViewModel editor, params DsButton[] buttons)
	{
		foreach (DsButton b in buttons)
		{
			editor.ButtonChoices.Single(c => c.Button == b).IsSelected = true;
		}
	}

	private static ComboKeyOption KeyOf(ComboEditorViewModel editor, ushort vk) => editor.KeyOptions.Single(o => o.Key == vk);

	[AvaloniaFact]
	public void Add_PickButtonsAndKey_Save_ReachesTheServiceAndTheFile()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MemorySettingsStore store) = NewViewModel();
		CombosViewModel panel = vm.Settings.CombosPanel;
		ComboEditorViewModel editor = panel.Editor;
		Assert.True(panel.IsEmpty);
		Assert.True(fake.Settings.Combos.IsEmpty);

		panel.AddCommand.Execute(null);
		Assert.True(editor.IsOpen);
		Assert.True(editor.IsNew);
		Assert.Equal(Text.CombosNewTitle(), editor.Title);
		// Nothing picked yet: buttons first, then the key.
		Assert.Equal(Text.CombosNeedButtons(2), editor.Problem);
		Assert.False(editor.SaveCommand.CanExecute(null));
		Pick(editor, DsButton.Options);
		Assert.Equal(Text.CombosNeedButtons(2), editor.Problem);
		Pick(editor, DsButton.Create);
		Assert.Equal(Text.CombosNeedKey(), editor.Problem);
		editor.SelectedKey = KeyOf(editor, 0x52);
		editor.Control = true;
		Assert.Null(editor.Problem);
		Assert.True(editor.SaveCommand.CanExecute(null));
		editor.SaveCommand.Execute(null);

		Assert.False(editor.IsOpen);
		var expected = new ButtonCombo(PadButtons.Options | PadButtons.Create, new KeyChord(KeyModifiers.Control, 0x52));
		Assert.Equal([expected], vm.Settings.ButtonCombos.Items);
		Assert.Equal(vm.Settings.ButtonCombos, fake.Settings.Combos);
		ComboItemViewModel row = Assert.Single(panel.Items);
		Assert.Equal(Text.ButtonName(DsButton.Create) + " + " + Text.ButtonName(DsButton.Options), row.ButtonsText);
		Assert.Equal("Ctrl + R", row.KeysText);
		vm.Settings.SaveNow();
		Assert.Equal(vm.Settings.ButtonCombos, store.Saved!.ButtonCombos);
	}

	[AvaloniaFact]
	public void Editor_LimitsTheButtons_AndRefusesAButtonSetAlreadyUsed()
	{
		(MainWindowViewModel vm, _, _) = NewViewModel();
		ComboEditorViewModel editor = vm.Settings.CombosPanel.Editor;
		vm.Settings.ButtonCombos = ComboSet.From([new ButtonCombo(PadButtons.L1 | PadButtons.R1, new KeyChord(KeyModifiers.None, 0x74))]);

		vm.Settings.CombosPanel.AddCommand.Execute(null);
		Pick(editor, DsButton.Cross, DsButton.Circle, DsButton.Square, DsButton.Triangle);
		// Four picked: the other chips are off, a picked one can still be taken off.
		Assert.All(editor.ButtonChoices, c => Assert.Equal(c.IsSelected, c.IsEnabled));
		editor.ButtonChoices.Single(c => c.Button == DsButton.Square).IsSelected = false;
		editor.ButtonChoices.Single(c => c.Button == DsButton.Triangle).IsSelected = false;
		Assert.All(editor.ButtonChoices, c => Assert.True(c.IsEnabled));

		editor.ButtonChoices.Single(c => c.Button == DsButton.Cross).IsSelected = false;
		editor.ButtonChoices.Single(c => c.Button == DsButton.Circle).IsSelected = false;
		Pick(editor, DsButton.R1, DsButton.L1);
		editor.SelectedKey = KeyOf(editor, 0x75);
		Assert.Equal(Text.CombosTaken(), editor.Problem);
		Assert.False(editor.SaveCommand.CanExecute(null));

		// Cancel: nothing changes.
		editor.CancelCommand.Execute(null);
		Assert.False(editor.IsOpen);
		Assert.Single(vm.Settings.ButtonCombos.Items);
	}

	[AvaloniaFact]
	public void Edit_OpensWithTheCombo_SavesInPlace_AndDeleteRemovesIt()
	{
		(MainWindowViewModel vm, FakeControllerService fake, _) = NewViewModel();
		var first = new ButtonCombo(PadButtons.Options | PadButtons.Create, new KeyChord(KeyModifiers.Control, 0x52));
		var second = new ButtonCombo(PadButtons.L3 | PadButtons.R3, new KeyChord(KeyModifiers.None, VirtualKeys.MediaPlayPause));
		vm.Settings.ButtonCombos = ComboSet.From([first, second]);
		CombosViewModel panel = vm.Settings.CombosPanel;
		ComboEditorViewModel editor = panel.Editor;
		Assert.Equal(2, panel.Items.Count);
		Assert.Equal(Text.DesktopActionName(MouseAction.PlayPause), panel.Items[1].KeysText);

		panel.Items[0].EditCommand.Execute(null);
		Assert.True(editor.IsOpen);
		Assert.False(editor.IsNew);
		Assert.Equal(Text.CombosEditTitle(), editor.Title);
		Assert.Equal([DsButton.Create, DsButton.Options], editor.ButtonChoices.Where(c => c.IsSelected).Select(c => c.Button));
		Assert.True(editor.Control);
		Assert.Equal(0x52, editor.SelectedKey!.Key);
		// Its own buttons are not "taken".
		Assert.Null(editor.Problem);
		editor.Shift = true;
		editor.SelectedKey = KeyOf(editor, 0x7B);
		editor.SaveCommand.Execute(null);
		Assert.Equal([first with { Keys = new KeyChord(KeyModifiers.Control | KeyModifiers.Shift, 0x7B) }, second], vm.Settings.ButtonCombos.Items);
		Assert.Equal("Ctrl + Shift + F12", panel.Items[0].KeysText);

		panel.Items[0].DeleteCommand.Execute(null);
		Assert.Equal([second], vm.Settings.ButtonCombos.Items);
		Assert.Equal([second], fake.Settings.Combos.Items);
	}

	[AvaloniaFact]
	public void Recording_TakesTheFirstKeyThatCanBeSent_WithTheModifiersHeld()
	{
		(MainWindowViewModel vm, _, _) = NewViewModel();
		ComboEditorViewModel editor = vm.Settings.CombosPanel.Editor;
		vm.Settings.CombosPanel.AddCommand.Execute(null);
		Assert.False(editor.RecordKey(Key.R, Avalonia.Input.KeyModifiers.None));

		editor.ToggleRecordCommand.Execute(null);
		Assert.True(editor.IsRecording);
		Assert.Equal(Text.CombosStop(), editor.RecordText);
		Assert.Equal(Text.CombosRecording(), editor.KeysCaption);
		// A modifier alone and a key no combo can send keep it listening.
		Assert.True(editor.RecordKey(Key.LeftCtrl, Avalonia.Input.KeyModifiers.Control));
		Assert.True(editor.RecordKey(Key.OemComma, Avalonia.Input.KeyModifiers.Control));
		Assert.True(editor.IsRecording);
		Assert.True(editor.RecordKey(Key.F5, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Alt));
		Assert.False(editor.IsRecording);
		Assert.Equal(Text.CombosRecord(), editor.RecordText);
		Assert.Equal((true, false, true, false), (editor.Control, editor.Shift, editor.Alt, editor.Windows));
		Assert.Equal(0x74, editor.SelectedKey!.Key);
	}

	[Theory]
	[InlineData(Key.A, 0x41)]
	[InlineData(Key.Z, 0x5A)]
	[InlineData(Key.D0, 0x30)]
	[InlineData(Key.D9, 0x39)]
	[InlineData(Key.F1, 0x70)]
	[InlineData(Key.F24, 0x87)]
	[InlineData(Key.NumPad7, 0x67)]
	[InlineData(Key.Escape, 0x1B)]
	[InlineData(Key.PrintScreen, 0x2C)]
	[InlineData(Key.MediaPlayPause, 0xB3)]
	public void AvaloniaKeys_MapToVirtualKeys(Key key, int vk)
	{
		Assert.Equal((ushort)vk, ComboEditorViewModel.VirtualKeyOf(key));
		Assert.True(ComboKeys.IsKnown((ushort)vk));
	}

	[Fact]
	public void EveryKeyInThePicker_HasAName()
	{
		foreach ((ushort key, _) in ComboKeys.All)
		{
			Assert.False(string.IsNullOrWhiteSpace(ComboText.KeyName(key)));
			Assert.NotEqual("?", ComboText.KeyName(key));
		}
	}

	// An older settings file without combos loads with none; saved combos load back.
	[AvaloniaFact]
	public void SettingsFile_WithoutCombos_LoadsNone_AndCombosRoundTrip()
	{
		string path = Path.Combine(Path.GetTempPath(), "kopru-combos-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			File.WriteAllText(path, """{ "Language": "en", "GameHapticsLevel": 120 }""");
			var store = new JsonSettingsStore(path);
			AppSettings old = store.Load()!;
			Assert.Null(old.ButtonCombos);
			(MainWindowViewModel vm, FakeControllerService fake, _) = NewViewModel(old);
			Assert.True(vm.Settings.ButtonCombos.IsEmpty);
			Assert.True(fake.Settings.Combos.IsEmpty);
			// None: not written at all.
			store.Save(vm.Settings.ToAppSettings());
			Assert.DoesNotContain("ButtonCombos", File.ReadAllText(path));

			vm.Settings.ButtonCombos = ComboSet.From([new ButtonCombo(PadButtons.Options | PadButtons.Create, new KeyChord(KeyModifiers.Control, 0x52))]);
			store.Save(vm.Settings.ToAppSettings());
			string json = File.ReadAllText(path);
			Assert.Contains("\"ButtonCombos\"", json);
			Assert.Contains("\"Keys\": \"Ctrl+R\"", json);
			(MainWindowViewModel again, FakeControllerService fakeAgain, _) = NewViewModel(store.Load());
			Assert.Equal(vm.Settings.ButtonCombos, again.Settings.ButtonCombos);
			Assert.Equal(vm.Settings.ButtonCombos, fakeAgain.Settings.Combos);
		}
		finally
		{
			File.Delete(path);
		}
	}

	// The pop-up: Add Combo shows it over the page, Esc closes it (not while recording: then Esc is a key to record).
	[AvaloniaFact]
	public void Dialog_OpensFromTheCard_AndEscClosesIt()
	{
		(MainWindowViewModel vm, _, _) = NewViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.OpenSettingsAt(SettingsViewModel.ShortcutsTab);
		FitCheck.Settle(window);
		Panel layer = window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "ComboEditorLayer");
		Assert.False(layer.IsVisible);
		Button add = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AddComboButton");
		Assert.True(add.IsEffectivelyVisible);
		add.Command!.Execute(null);
		FitCheck.Settle(window);
		Assert.True(layer.IsVisible);

		ComboEditorViewModel editor = vm.Settings.CombosPanel.Editor;
		editor.ToggleRecordCommand.Execute(null);
		window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
		FitCheck.Settle(window);
		Assert.True(editor.IsOpen);
		Assert.False(editor.IsRecording);
		Assert.Equal(0x1B, editor.SelectedKey!.Key);

		window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
		FitCheck.Settle(window);
		Assert.False(editor.IsOpen);
		Assert.False(layer.IsVisible);
		window.Close();
	}
}
