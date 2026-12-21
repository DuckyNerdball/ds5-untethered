// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// User-facing texts of the button combos that send keyboard shortcuts (Settings > Shortcuts).
public static partial class Text
{
	public static string CombosTitle(Language? l = null) => T(l, "Combos.Title");

	public static string CombosAdd(Language? l = null) => T(l, "Combos.Add");

	public static string CombosShort(Language? l = null) => T(l, "Combos.Short");

	public static string CombosHint(int ms, Language? l = null) => T(l, "Combos.Hint", A("ms", ms));

	public static string CombosEmpty(Language? l = null) => T(l, "Combos.Empty");

	public static string CombosEdit(Language? l = null) => T(l, "Combos.Edit");

	public static string CombosNewTitle(Language? l = null) => T(l, "Combos.NewTitle");

	public static string CombosEditTitle(Language? l = null) => T(l, "Combos.EditTitle");

	public static string CombosButtons(Language? l = null) => T(l, "Combos.Buttons");

	public static string CombosButtonsHint(int min, int max, Language? l = null) => T(l, "Combos.ButtonsHint", A("min", min), A("max", max));

	public static string CombosKeys(Language? l = null) => T(l, "Combos.Keys");

	public static string CombosKey(Language? l = null) => T(l, "Combos.Key");

	public static string CombosRecord(Language? l = null) => T(l, "Combos.Record");

	public static string CombosRecording(Language? l = null) => T(l, "Combos.Recording");

	public static string CombosStop(Language? l = null) => T(l, "Combos.Stop");

	public static string CombosNeedButtons(int min, Language? l = null) => T(l, "Combos.NeedButtons", A("min", min));

	public static string CombosNeedKey(Language? l = null) => T(l, "Combos.NeedKey");

	public static string CombosTaken(Language? l = null) => T(l, "Combos.Taken");
}
