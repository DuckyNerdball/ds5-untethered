// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kopru.Core.Input;
using Kopru.Core.Localization;
using KeyModifiers = Kopru.Core.Input.KeyModifiers;

namespace Kopru.App.ViewModels;

// How combos read on screen: the buttons by their names ("Options + Create"), the shortcut with the keys' names
// ("Ctrl + R"; Space, the arrows and the media keys by their localized names).
public static class ComboText
{
	public static string Buttons(ButtonCombo combo) => string.Join(" + ", combo.ButtonList.Select(b => Text.ButtonName(b)));

	public static string Keys(KeyChord chord)
	{
		List<string> parts = [];
		foreach ((KeyModifiers m, string name) in ComboKeys.ModifierNames)
		{
			if ((chord.Modifiers & m) != 0)
			{
				parts.Add(name);
			}
		}
		parts.Add(KeyName(chord.Key));
		return string.Join(" + ", parts);
	}

	public static string KeyName(ushort key) => key switch
	{
		VirtualKeys.Space => Text.DesktopActionName(MouseAction.Space),
		VirtualKeys.Backspace => Text.DesktopActionName(MouseAction.Backspace),
		VirtualKeys.Up => Text.DesktopActionName(MouseAction.ArrowUp),
		VirtualKeys.Down => Text.DesktopActionName(MouseAction.ArrowDown),
		VirtualKeys.Left => Text.DesktopActionName(MouseAction.ArrowLeft),
		VirtualKeys.Right => Text.DesktopActionName(MouseAction.ArrowRight),
		VirtualKeys.VolumeUp => Text.DesktopActionName(MouseAction.VolumeUp),
		VirtualKeys.VolumeDown => Text.DesktopActionName(MouseAction.VolumeDown),
		VirtualKeys.VolumeMute => Text.DesktopActionName(MouseAction.MuteSound),
		VirtualKeys.MediaPlayPause => Text.DesktopActionName(MouseAction.PlayPause),
		VirtualKeys.MediaNextTrack => Text.DesktopActionName(MouseAction.NextTrack),
		VirtualKeys.MediaPreviousTrack => Text.DesktopActionName(MouseAction.PreviousTrack),
		VirtualKeys.PageUp => "Page Up",
		VirtualKeys.PageDown => "Page Down",
		VirtualKeys.PrintScreen => "Print Screen",
		VirtualKeys.Multiply => "Num *",
		VirtualKeys.Add => "Num +",
		VirtualKeys.Subtract => "Num -",
		VirtualKeys.Decimal => "Num .",
		VirtualKeys.Divide => "Num /",
		>= VirtualKeys.Numpad0 and <= VirtualKeys.Numpad0 + 9 => "Num " + (key - VirtualKeys.Numpad0),
		_ => ComboKeys.Name(key) ?? "?"
	};
}

// The keyboard shortcuts card (Settings > Shortcuts): the combos, add, edit and delete; the editor pop-up.
public sealed partial class CombosViewModel : ViewModelBase
{
	public CombosViewModel(SettingsState settings)
	{
		Settings = settings;
		Editor = new ComboEditorViewModel(this);
		settings.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(SettingsState.ButtonCombos))
			{
				Rebuild();
			}
		};
		Rebuild();
	}

	public SettingsState Settings { get; }

	public ComboEditorViewModel Editor { get; }

	public ObservableCollection<ComboItemViewModel> Items { get; } = [];

	public bool HasItems => Items.Count > 0;

	public bool IsEmpty => Items.Count == 0;

	public string Title => Text.CombosTitle();
	public string AddText => Text.CombosAdd();
	public string Short => Text.CombosShort();
	public string Hint => Text.CombosHint((int)ComboProcessor.DefaultPressWindow.TotalMilliseconds);
	public string EmptyText => Text.CombosEmpty();

	// The list is full (ComboSet.MaxCombos): Add is off.
	public bool CanAdd => Settings.ButtonCombos.Count < ComboSet.MaxCombos;

	[RelayCommand(CanExecute = nameof(CanAdd))]
	private void Add() => Editor.Open(-1, null);

	public void Edit(int index)
	{
		if (index >= 0 && index < Settings.ButtonCombos.Count)
		{
			Editor.Open(index, Settings.ButtonCombos.Items[index]);
		}
	}

	public void Delete(int index) => Settings.ButtonCombos = Settings.ButtonCombos.RemoveAt(index);

	// Saves the editor's combo in place of the one at index (or as a new one, index -1).
	public void Save(int index, ButtonCombo combo) =>
		Settings.ButtonCombos = index >= 0 ? Settings.ButtonCombos.Replace(index, combo) : Settings.ButtonCombos.Add(combo);

	protected override void OnLanguageChanged()
	{
		Rebuild();
		base.OnLanguageChanged();
	}

	private void Rebuild()
	{
		Items.Clear();
		IReadOnlyList<ButtonCombo> combos = Settings.ButtonCombos.Items;
		for (int i = 0; i < combos.Count; i++)
		{
			Items.Add(new ComboItemViewModel(this, i, combos[i]));
		}
		OnPropertyChanged(nameof(HasItems));
		OnPropertyChanged(nameof(IsEmpty));
		AddCommand.NotifyCanExecuteChanged();
	}
}

// One combo in the list.
public sealed partial class ComboItemViewModel(CombosViewModel owner, int index, ButtonCombo combo)
{
	public ButtonCombo Combo { get; } = combo;
	public string ButtonsText { get; } = ComboText.Buttons(combo);
	public string KeysText { get; } = ComboText.Keys(combo.Keys);
	public string EditText => Text.CombosEdit();
	public string DeleteText => Text.ProfileDelete();
	public string MoreText => Text.ProfileMore();
	// "Options + Create: Ctrl + R" for screen readers.
	public string AccessibleName => ButtonsText + ": " + KeysText;

	[RelayCommand]
	private void Edit() => owner.Edit(index);

	[RelayCommand]
	private void Delete() => owner.Delete(index);
}

// A button chip in the editor.
public sealed partial class ComboButtonChoice : ObservableObject
{
	private readonly ComboEditorViewModel _editor;

	public ComboButtonChoice(ComboEditorViewModel editor, DsButton button)
	{
		_editor = editor;
		Button = button;
	}

	public DsButton Button { get; }

	public string Name => Text.ButtonName(Button);

	[ObservableProperty]
	private bool _isSelected;

	// Off while the combo already has the most buttons it can have (a picked one can always be taken off).
	public bool IsEnabled => IsSelected || _editor.SelectedButtonCount < ButtonCombo.MaxButtons;

	partial void OnIsSelectedChanged(bool value) => _editor.ButtonsChanged();

	internal void NotifyEnabled() => OnPropertyChanged(nameof(IsEnabled));
}

// One key in the editor's key picker.
public sealed record ComboKeyOption(ushort Key, string Name);

// The combo editor (a pop-up over the Settings page): the buttons as chips, the shortcut as modifier chips and a key picker,
// or recorded from the keyboard. Save is on only for a valid combo whose buttons no other combo uses.
public sealed partial class ComboEditorViewModel : ViewModelBase
{
	private readonly CombosViewModel _owner;
	private int _index = -1;
	private bool _loading;

	public ComboEditorViewModel(CombosViewModel owner)
	{
		_owner = owner;
		ButtonChoices = ButtonCombo.Choosable.Select(b => new ComboButtonChoice(this, b)).ToList();
		KeyOptions = BuildKeyOptions();
	}

	public IReadOnlyList<ComboButtonChoice> ButtonChoices { get; }

	public IReadOnlyList<ComboKeyOption> KeyOptions { get; private set; }

	[ObservableProperty]
	private bool _isOpen;

	[ObservableProperty]
	private bool _isNew = true;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))]
	[NotifyCanExecuteChangedFor(nameof(SaveCommand))]
	private ComboKeyOption? _selectedKey;

	[ObservableProperty]
	private bool _control;

	[ObservableProperty]
	private bool _shift;

	[ObservableProperty]
	private bool _alt;

	[ObservableProperty]
	private bool _windows;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RecordText), nameof(KeysCaption))]
	private bool _isRecording;

	public string Title => IsNew ? Text.CombosNewTitle() : Text.CombosEditTitle();
	public string ButtonsLabel => Text.CombosButtons();
	public string ButtonsHint => Text.CombosButtonsHint(ButtonCombo.MinButtons, ButtonCombo.MaxButtons);
	public string KeysLabel => Text.CombosKeys();
	public string KeyLabel => Text.CombosKey();
	public string RecordText => IsRecording ? Text.CombosStop() : Text.CombosRecord();
	// Under the shortcut: what to do while recording, else the problem (or nothing).
	public string? KeysCaption => IsRecording ? Text.CombosRecording() : null;
	public string SaveText => Text.ProfileSave();
	public string CancelText => Text.ProfileCancel();

	// The names of the modifier chips (as the keys are labelled).
	public string ControlName => "Ctrl";
	public string ShiftName => "Shift";
	public string AltName => "Alt";
	public string WindowsName => "Win";

	public int SelectedButtonCount => ButtonChoices.Count(c => c.IsSelected);

	// The combo as picked (not checked).
	public ButtonCombo Current => new(ButtonCombo.BitsOf(ButtonChoices.Where(c => c.IsSelected).Select(c => c.Button)),
		new KeyChord(Modifiers, SelectedKey?.Key ?? 0));

	private KeyModifiers Modifiers =>
		(Control ? KeyModifiers.Control : 0) | (Shift ? KeyModifiers.Shift : 0) | (Alt ? KeyModifiers.Alt : 0) | (Windows ? KeyModifiers.Windows : 0);

	// Why it cannot be saved yet; null when it can.
	public string? Problem
	{
		get
		{
			if (SelectedButtonCount < ButtonCombo.MinButtons)
			{
				return Text.CombosNeedButtons(ButtonCombo.MinButtons);
			}
			if (SelectedKey == null)
			{
				return Text.CombosNeedKey();
			}
			int other = _owner.Settings.ButtonCombos.IndexOf(Current.Buttons);
			return other >= 0 && other != _index ? Text.CombosTaken() : null;
		}
	}

	public bool HasProblem => Problem != null;

	public void Open(int index, ButtonCombo? combo)
	{
		_loading = true;
		_index = combo == null ? -1 : index;
		IsNew = combo == null;
		foreach (ComboButtonChoice c in ButtonChoices)
		{
			c.IsSelected = combo != null && (combo.Buttons & ButtonCombo.BitOf(c.Button)) != 0;
		}
		KeyChord keys = combo?.Keys ?? default;
		SetKeys(keys.Modifiers, keys.Key);
		IsRecording = false;
		_loading = false;
		ButtonsChanged();
		OnPropertyChanged(nameof(Title));
		IsOpen = true;
	}

	internal void ButtonsChanged()
	{
		if (_loading)
		{
			return;
		}
		foreach (ComboButtonChoice c in ButtonChoices)
		{
			c.NotifyEnabled();
		}
		OnPropertyChanged(nameof(SelectedButtonCount));
		OnPropertyChanged(nameof(Problem));
		OnPropertyChanged(nameof(HasProblem));
		SaveCommand.NotifyCanExecuteChanged();
	}

	private bool CanSave() => Problem == null;

	[RelayCommand(CanExecute = nameof(CanSave))]
	private void Save()
	{
		ButtonCombo combo = Current;
		if (!combo.IsValid)
		{
			return;
		}
		_owner.Save(_index, combo);
		IsRecording = false;
		IsOpen = false;
	}

	[RelayCommand]
	private void Cancel()
	{
		IsRecording = false;
		IsOpen = false;
	}

	[RelayCommand]
	private void ToggleRecord() => IsRecording = !IsRecording;

	// A key pressed on the keyboard while recording (the view passes every key down): a modifier alone waits for the key,
	// a key the combos can send ends the recording with it and the modifiers held. True when the key was taken.
	public bool RecordKey(Key key, Avalonia.Input.KeyModifiers modifiers)
	{
		if (!IsRecording)
		{
			return false;
		}
		if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
		{
			return true;
		}
		if (VirtualKeyOf(key) is not ushort vk)
		{
			// Not a key a combo can send: keep listening.
			return true;
		}
		KeyModifiers mods = ((modifiers & Avalonia.Input.KeyModifiers.Control) != 0 ? KeyModifiers.Control : 0)
			| ((modifiers & Avalonia.Input.KeyModifiers.Shift) != 0 ? KeyModifiers.Shift : 0)
			| ((modifiers & Avalonia.Input.KeyModifiers.Alt) != 0 ? KeyModifiers.Alt : 0)
			| ((modifiers & Avalonia.Input.KeyModifiers.Meta) != 0 ? KeyModifiers.Windows : 0);
		SetKeys(mods, vk);
		IsRecording = false;
		return true;
	}

	private void SetKeys(KeyModifiers mods, ushort key)
	{
		Control = (mods & KeyModifiers.Control) != 0;
		Shift = (mods & KeyModifiers.Shift) != 0;
		Alt = (mods & KeyModifiers.Alt) != 0;
		Windows = (mods & KeyModifiers.Windows) != 0;
		SelectedKey = KeyOptions.FirstOrDefault(o => o.Key == key);
	}

	// The Windows virtual key of an Avalonia key, for the keys a combo can send (ComboKeys); null for any other.
	public static ushort? VirtualKeyOf(Key key)
	{
		ushort? vk = key switch
		{
			>= Key.A and <= Key.Z => (ushort)('A' + (key - Key.A)),
			>= Key.D0 and <= Key.D9 => (ushort)('0' + (key - Key.D0)),
			>= Key.F1 and <= Key.F24 => (ushort)(0x70 + (key - Key.F1)),
			>= Key.NumPad0 and <= Key.NumPad9 => (ushort)(VirtualKeys.Numpad0 + (key - Key.NumPad0)),
			Key.Space => VirtualKeys.Space,
			Key.Enter => VirtualKeys.Enter,
			Key.Tab => VirtualKeys.Tab,
			Key.Escape => VirtualKeys.Escape,
			Key.Back => VirtualKeys.Backspace,
			Key.Delete => VirtualKeys.Delete,
			Key.Insert => VirtualKeys.Insert,
			Key.Home => VirtualKeys.Home,
			Key.End => VirtualKeys.End,
			Key.PageUp => VirtualKeys.PageUp,
			Key.PageDown => VirtualKeys.PageDown,
			Key.Up => VirtualKeys.Up,
			Key.Down => VirtualKeys.Down,
			Key.Left => VirtualKeys.Left,
			Key.Right => VirtualKeys.Right,
			Key.PrintScreen => VirtualKeys.PrintScreen,
			Key.Pause => VirtualKeys.Pause,
			Key.Multiply => VirtualKeys.Multiply,
			Key.Add => VirtualKeys.Add,
			Key.Subtract => VirtualKeys.Subtract,
			Key.Decimal => VirtualKeys.Decimal,
			Key.Divide => VirtualKeys.Divide,
			Key.VolumeMute => VirtualKeys.VolumeMute,
			Key.VolumeDown => VirtualKeys.VolumeDown,
			Key.VolumeUp => VirtualKeys.VolumeUp,
			Key.MediaPlayPause => VirtualKeys.MediaPlayPause,
			Key.MediaNextTrack => VirtualKeys.MediaNextTrack,
			Key.MediaPreviousTrack => VirtualKeys.MediaPreviousTrack,
			_ => null
		};
		return vk is ushort k && ComboKeys.IsKnown(k) ? k : null;
	}

	partial void OnControlChanged(bool value) => KeysChanged();
	partial void OnShiftChanged(bool value) => KeysChanged();
	partial void OnAltChanged(bool value) => KeysChanged();
	partial void OnWindowsChanged(bool value) => KeysChanged();

	private void KeysChanged()
	{
		OnPropertyChanged(nameof(Problem));
		OnPropertyChanged(nameof(HasProblem));
		SaveCommand.NotifyCanExecuteChanged();
	}

	protected override void OnLanguageChanged()
	{
		ushort key = SelectedKey?.Key ?? 0;
		KeyOptions = BuildKeyOptions();
		SelectedKey = KeyOptions.FirstOrDefault(o => o.Key == key);
		base.OnLanguageChanged();
	}

	private static List<ComboKeyOption> BuildKeyOptions() => ComboKeys.All.Select(k => new ComboKeyOption(k.Key, ComboText.KeyName(k.Key))).ToList();
}
