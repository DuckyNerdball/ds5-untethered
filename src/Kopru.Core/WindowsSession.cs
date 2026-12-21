// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace Kopru.Core;

// Whether Windows is ending the user session (shut down, restart, sign out). Programs can no longer be started then:
// HidHideCLI (discussion #24) and usbip.exe (issue #33) fail with 0xC0000142 and Windows shows that as an error. So the
// exit cleanup leaves the hiding to the next start's recovery (HidingLifecycle.StartAsync), and the virtual pad to the
// closing USB/IP connection and the next start's cleanup (BridgeHost.CleanupStaleAsync).
public static class WindowsSession
{
	// GetSystemMetrics(SM_SHUTTINGDOWN): nonzero while the current session is shutting down.
	private const int SmShuttingDown = 0x2000;

	// Set by the app when its window is closed with the OS shutdown reason (the end-session message).
	private static volatile bool endingSeen;

	public static void MarkEnding() => endingSeen = true;

	public static bool IsEnding() => endingSeen || (OperatingSystem.IsWindows() && GetSystemMetrics(SmShuttingDown) != 0);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int index);
}
