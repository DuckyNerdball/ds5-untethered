// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.App.ViewModels;

// Why the app exits, written to the log on exit: an exit has no error line, so without it a report like "the app quit by
// itself" cannot tell a closed window (Keep In Tray off) from the tray's Exit, an update or Windows ending the session.
public static class AppExitReason
{
	public const string TrayExit = "tray menu Exit";
	public const string SetupRestart = "restart from setup";
	public const string Update = "update install";
	public const string SessionEnding = "Windows is ending the session";
	public const string AppShutdown = "application shutdown";
	public const string WindowClosedNoTray = "main window closed (Keep In Tray is off)";
	public const string WindowClosedWhileExiting = "main window closed while exiting";
	public const string Unspecified = "unspecified";

	// The main window closed and was not hidden to the tray.
	public static string ForWindowClose(bool osShutdown, bool appShutdown, bool exiting) => osShutdown
		? SessionEnding
		: appShutdown
			? AppShutdown
			: exiting ? WindowClosedWhileExiting : WindowClosedNoTray;

	public static string LogLine(string reason) => "exit: " + reason;
}
