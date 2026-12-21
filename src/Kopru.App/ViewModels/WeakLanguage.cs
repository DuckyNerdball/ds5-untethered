// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// Language switches for objects that may be short-lived (view models of a closed window, a game panel, a test's main
// window): the static Localizer.LanguageChanged would hold each subscriber forever and call it on every later switch.
// Here the owner is held weakly; its handler gets the owner as an argument (it must not capture it), in subscription order.
public static class WeakLanguage
{
	private sealed record Entry(WeakReference<object> Owner, Action<object> Handler);

	private static readonly List<Entry> Entries = [];
	private static int _pruneAt = 64;

	static WeakLanguage()
	{
		Localizer.LanguageChanged += _ => Raise();
	}

	public static void Subscribe<T>(T owner, Action<T> handler) where T : class
	{
		lock (Entries)
		{
			if (Entries.Count >= _pruneAt)
			{
				Entries.RemoveAll(e => !e.Owner.TryGetTarget(out _));
				_pruneAt = Math.Max(64, Entries.Count * 2);
			}
			Entries.Add(new Entry(new WeakReference<object>(owner), o => handler((T)o)));
		}
	}

	// The owners still alive (tests).
	public static int LiveCount
	{
		get
		{
			lock (Entries)
			{
				return Entries.Count(e => e.Owner.TryGetTarget(out _));
			}
		}
	}

	private static void Raise()
	{
		List<(object Owner, Action<object> Handler)> alive = [];
		lock (Entries)
		{
			Entries.RemoveAll(e => !e.Owner.TryGetTarget(out _));
			foreach (Entry e in Entries)
			{
				if (e.Owner.TryGetTarget(out object? owner))
				{
					alive.Add((owner, e.Handler));
				}
			}
		}
		foreach ((object owner, Action<object> handler) in alive)
		{
			handler(owner);
		}
	}
}
