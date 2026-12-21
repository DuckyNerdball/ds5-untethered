// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Kopru.Core.Virtual;

namespace Kopru.Core.Bridge;

// How long Windows gets to start a plugged-in virtual pad (awake time: sleep does not count). Silent: without a single
// request, which a working attach makes within 0.2 s, before any driver is looked for. Start: until its driver runs; the
// first pad on a PC may wait for a driver installation.
public sealed record PadStartLimits(TimeSpan Silent, TimeSpan Start)
{
	public static PadStartLimits Default { get; } = new(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(90));
}

// "usbip attach" returning a port only says that the USB/IP client took the pad. Windows can still fail to start it (two
// unknown USB devices with Code 43 in issue #31) and then no game sees a controller. So the bridge counts as running once
// Windows uses the pad, and ends with BridgeError.PadNotStarted when it never does.
public sealed partial class BridgeHost
{
	// How often a pad that has not started yet is looked at.
	private static readonly TimeSpan PadStartInterval = TimeSpan.FromMilliseconds(50);

	// Null: an attached pad counts as started at once (tests without a host; the app's hosts set PadStartLimits.Default).
	public PadStartLimits? PadStart { get; set; }

	// True once Windows started the connection's current pad; sets PadNotStarted when the time ran out.
	private bool CheckPadStart(Connection c)
	{
		if (c.PadStarted)
		{
			return true;
		}
		// The Xbox Series pad has its own check with a fallback (CheckXboxSeriesStart).
		if (PadStart is not { } limits || c.PadType == VirtualPadType.XboxSeries)
		{
			return c.PadStarted = true;
		}
		if (c.PadNotStarted != null || c.PadAttachedAt is not { } at)
		{
			return false;
		}
		(bool asked, bool configured, bool polled) = c.HostUse;
		TimeSpan waited = AwakeTime() - at;
		// The HID pads are polled by Windows itself; whether the Xbox 360 driver polls without a game is not known.
		if (c.PadType == VirtualPadType.Xbox360 ? configured : polled)
		{
			Diagnostics.AppLog.Write(string.Create(CultureInfo.InvariantCulture,
				$"virtual pad {c.PadType}{LogSlot}: started by Windows within {waited.TotalSeconds:F2} s"));
			return c.PadStarted = true;
		}
		if (waited >= (asked ? limits.Start : limits.Silent))
		{
			c.PadNotStarted = string.Create(CultureInfo.InvariantCulture,
				$"Windows did not start the virtual {c.PadType} pad within {waited.TotalSeconds:F0} s (asked {asked}, configured {configured}, polled {polled})");
		}
		return false;
	}
}
