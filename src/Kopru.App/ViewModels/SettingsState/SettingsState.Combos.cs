// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.Core.Input;

namespace Kopru.App.ViewModels;

// Button combos that send keyboard shortcuts (an app setting, not per profile; saved, pushed to every controller).
public sealed partial class SettingsState
{
	private CombosViewModel? _combosPanel;

	[ObservableProperty]
	private ComboSet _buttonCombos = ComboSet.Empty;

	// The keyboard shortcuts card on the Shortcuts tab and its editor.
	public CombosViewModel CombosPanel => _combosPanel ??= new CombosViewModel(this);
}
