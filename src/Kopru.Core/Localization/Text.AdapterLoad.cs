// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// Several controllers on one Bluetooth adapter: the adapter test over all of them (MultiAdapterCheck) and the overload
// notice (AdapterLoadMonitor).
public static partial class Text
{
	public static string AdapterMultiHeadline(int count, string headline, Language? l = null) =>
		T(l, "Adapter.MultiHeadline", A("count", count), A("headline", headline));

	public static string AdapterPadMeasured(int slot, double rate, double haptics, Language? l = null) =>
		T(l, "Adapter.PadMeasured", A("slot", slot), A("rate", rate, "F0"), A("haptics", haptics, "F0"));

	public static string AdapterPadNoData(int slot, Language? l = null) => T(l, "Adapter.PadNoData", A("slot", slot));

	public static string AdapterNeedPadData(Language? l = null) => T(l, "Adapter.NeedPadData");

	public static string AdapterTotalMeasured(double rate, double haptics, Language? l = null) =>
		T(l, "Adapter.TotalMeasured", A("rate", rate, "F0"), A("haptics", haptics, "F0"));

	public static string AdapterAdviceFewerPads(Language? l = null) => T(l, "Adapter.AdviceFewerPads");

	public static string SetupAdapterAllPadsNote(Language? l = null) => T(l, "Setup.AdapterAllPadsNote");

	public static string NotifyAdapterLoadTitle(Language? l = null) => T(l, "Notify.AdapterLoadTitle");

	public static string NotifyAdapterLoadBody(int count, Language? l = null) => T(l, "Notify.AdapterLoadBody", A("count", count));
}
