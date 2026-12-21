// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Kopru.App.Tests.Shell;

// Every exit writes why: a closed window with Keep In Tray off ends the app without any error line, and a report of
// "it quit by itself" was only explained after a debug build (2026-12-20).
public class AppExitReasonTests
{
	[Theory]
	[InlineData(false, false, false, AppExitReason.WindowClosedNoTray)]
	[InlineData(false, false, true, AppExitReason.WindowClosedWhileExiting)]
	[InlineData(true, false, false, AppExitReason.SessionEnding)]
	[InlineData(false, true, false, AppExitReason.AppShutdown)]
	public void WindowClose_NamesWhyTheAppExits(bool osShutdown, bool appShutdown, bool exiting, string expected) =>
		Assert.Equal(expected, AppExitReason.ForWindowClose(osShutdown, appShutdown, exiting));

	[Fact]
	public void LogLine_StartsWithExit() =>
		Assert.Equal("exit: main window closed (Keep In Tray is off)", AppExitReason.LogLine(AppExitReason.WindowClosedNoTray));

	[AvaloniaFact]
	public void TrayExit_PassesItsReasonToTheShell()
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake);
		vm.Sticks.StopPreview();
		var shell = new ReasonShell();
		var tray = new TrayViewModel(fake, vm.Settings, shell);
		tray.ExitCommand.Execute(null);
		Assert.Equal(AppExitReason.TrayExit, shell.Reason);
	}

	private sealed class ReasonShell : IAppShell
	{
		public string? Reason { get; private set; }

		public void ShowMainWindow(AppPage? page = null)
		{
		}

		public void Exit() => Reason = "no reason";

		public void Exit(string reason) => Reason = reason;
	}
}
