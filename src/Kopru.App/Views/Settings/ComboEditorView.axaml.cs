// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;

namespace Kopru.App.Views;

// The combo editor. While recording, every key that reaches it goes to the view model first (tunnelling, so Space or Enter
// does not press the focused button and Tab does not move the focus).
public partial class ComboEditorView : UserControl
{
	public ComboEditorView()
	{
		InitializeComponent();
		AddHandler(KeyDownEvent, OnRecordKey, RoutingStrategies.Tunnel);
	}

	private void OnRecordKey(object? sender, KeyEventArgs e)
	{
		if (DataContext is ComboEditorViewModel { IsRecording: true } vm && vm.RecordKey(e.Key, e.KeyModifiers))
		{
			e.Handled = true;
		}
	}

	// Puts the keyboard on the first button chip (when the editor opens).
	public void FocusFirst() => ComboButtonChips.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault()?.Focus();
}
