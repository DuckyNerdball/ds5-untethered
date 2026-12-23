// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// "PS: Open The App", "Also In Games" and "PS: Hold To Turn Off" (Settings, Controller Shortcuts group).
public static partial class Text
{
	public static string PsOpenApp(Language? l = null) => T(l, "Ps.OpenApp");

	public static string PsOpenAppHint(Language? l = null) => T(l, "Ps.OpenAppHint");

	public static string PsOpenAppInGames(Language? l = null) => T(l, "Ps.OpenAppInGames");

	public static string PsOpenAppInGamesShort(Language? l = null) => T(l, "Ps.OpenAppInGamesShort");

	public static string PsOpenAppInGamesHint(Language? l = null) => T(l, "Ps.OpenAppInGamesHint");

	public static string PsHoldPowerOff(Language? l = null) => T(l, "Ps.HoldPowerOff");

	public static string PsHoldPowerOffShort(Language? l = null) => T(l, "Ps.HoldPowerOffShort");

	public static string PsHoldPowerOffHint(Language? l = null) => T(l, "Ps.HoldPowerOffHint");
}
