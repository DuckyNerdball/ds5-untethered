// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.App.Tests;

// Every test that builds the app (a FakeControllerService) first collects what earlier tests left behind once it passes
// a size: their main windows, view models and rendered frames are garbage, but until a collection runs, the view models
// still get each language switch (WeakLanguage, LabelledChoice hold them weakly), so a long test process slowed down
// test by test (a test of 40 ms took 2-50 s) and grew to gigabytes. xUnit's per-test hooks do not run for [AvaloniaFact].
internal static class TestHeap
{
	// Above this many bytes in use, a full collection (a few live megabytes take milliseconds).
	public const long CollectAbove = 96L * 1024 * 1024;

	public static int Collections { get; private set; }

	public static void CollectLeftovers()
	{
		if (GC.GetTotalMemory(false) < CollectAbove)
		{
			return;
		}
		Collections++;
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
	}
}
