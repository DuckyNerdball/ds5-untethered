// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;

namespace Kopru.App.Tests;

// The Light page draws the controller it edits: with a DualSense and a DualSense Edge connected, selecting the Edge draws an
// Edge, and back.
public sealed class LightEdgeArtTests
{
	[AvaloniaFact]
	public void LightPage_DrawsTheSelectedController()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = MonitorSheet.Scene("en");
		fake.ControllerList.Add(ControllerLookTests.Entry("pad-a"));
		fake.ControllerList.Add(ControllerLookTests.Entry("pad-b", slot: 2, edge: true));
		fake.RaiseStateChanged();
		var window = new MainWindow { DataContext = vm, Width = 1280, Height = 720 };
		window.Show();
		vm.Navigate(vm.Light);
		MonitorSheet.Settle(window);
		ControllerArt art = window.GetVisualDescendants().OfType<ControllerArt>().Single(a => a.Name == "LightArt");
		Assert.False(art.IsEdge);

		fake.SelectController("pad-b");
		fake.RaiseStateChanged();
		MonitorSheet.Settle(window);
		Assert.True(art.IsEdge);

		fake.SelectController("pad-a");
		fake.RaiseStateChanged();
		MonitorSheet.Settle(window);
		Assert.False(art.IsEdge);
		window.Close();
		fake.Dispose();
	}
}
