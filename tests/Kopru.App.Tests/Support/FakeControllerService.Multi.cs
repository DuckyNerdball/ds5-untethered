// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.App.Services;
using Kopru.Core.Bridge;

namespace Kopru.App.Tests;

// Several simulated controllers (empty list: the single-controller service).
public sealed partial class FakeControllerService
{
	public List<ControllerEntry> ControllerList { get; } = [];

	public string? SelectedId { get; set; }

	public Dictionary<string, ControllerSettings?> ControllerProfiles { get; } = [];

	public IReadOnlyList<ControllerEntry> Controllers => [.. ControllerList];

	public ControllerEntry? SelectedController => ControllerList.FirstOrDefault(c => c.Id == SelectedId) ?? ControllerList.FirstOrDefault();

	public void SelectController(string id)
	{
		SelectedId = id;
		RaiseStateChanged();
	}

	// The slots the settings handed over at start (RememberSlots), and the controllers whose weak link warning was shown.
	public List<KeyValuePair<string, int>> RememberedSlots { get; } = [];

	public List<string> LinkAcknowledgedIds { get; } = [];

	public void RememberSlots(IEnumerable<KeyValuePair<string, int>> slots) => RememberedSlots.AddRange(slots);

	public void AcknowledgeLinkWarning(string id)
	{
		LinkAcknowledgedIds.Add(id);
		int i = ControllerList.FindIndex(c => c.Id == id);
		if (i >= 0 && ControllerList[i].Link is { } link)
		{
			ControllerList[i] = ControllerList[i] with { Link = link with { WarningDue = false } };
		}
	}

	// How often a controller's own settings were pushed.
	public int ProfilePushes { get; private set; }

	public void SetControllerProfile(string id, ControllerSettings? settings)
	{
		ProfilePushes++;
		ControllerProfiles[id] = settings;
	}

	// Each controller's own mic button state as last set (absent: it follows the global microphone).
	public Dictionary<string, ControllerMic> ControllerMics { get; } = [];

	public void SetControllerMic(string id, ControllerMic? mic)
	{
		if (mic is { } m)
		{
			ControllerMics[id] = m;
		}
		else
		{
			ControllerMics.Remove(id);
		}
	}

	// The slots the PS + Triangle shortcut turned off, in order.
	public List<int> PowerOffSlots { get; } = [];

	public Task<bool> PowerOffAsync(int slot)
	{
		PowerOffSlots.Add(slot);
		return PowerOffAsync();
	}

	// Profile numbers shown on one slot's player LEDs: (index, slot).
	public List<(int Index, int Slot)> SlotProfileIndicators { get; } = [];

	public void ShowProfileIndicator(int index, int slot)
	{
		SlotProfileIndicators.Add((index, slot));
		ShowProfileIndicator(index);
	}
}
