// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Audio;

namespace Kopru.App.Tests;

// Apps with sound for the fake service's mixer: Windows' sounds, a game, a browser and a chat app (sample names only).
public sealed class FakeAppAudioSessions : IAppAudioSessions
{
	private readonly List<AppAudioSession> sessions =
	[
		new("system", "System Sounds", null, 1f, false, false, IsSystemSounds: true),
		new(@"C:\Games\Starlight Rally\StarlightRally.exe", "Starlight Rally", null, 0.8f, false, true),
		new(@"C:\Apps\Browser\browser.exe", "Web Browser", null, 0.55f, false, true),
		new(@"C:\Apps\Chat\chat.exe", "Voice Chat", null, 0.7f, true, false),
	];

	public IReadOnlyList<AppAudioSession> Sessions => sessions;

	public event Action? Changed;

	public void SetVolume(string key, float level) => Replace(key, s => s with { Volume = level });

	public void SetMute(string key, bool muted) => Replace(key, s => s with { Muted = muted });

	// How many open mixers watch the list now.
	public int Watching { get; private set; }

	public void Watch(bool on) => Watching += on ? 1 : -1;

	public void Start(AppAudioSession session)
	{
		sessions.Add(session);
		Changed?.Invoke();
	}

	public void Stop(string key)
	{
		sessions.RemoveAll(s => s.Key == key);
		Changed?.Invoke();
	}

	public void Clear()
	{
		sessions.Clear();
		Changed?.Invoke();
	}

	private void Replace(string key, Func<AppAudioSession, AppAudioSession> change)
	{
		int i = sessions.FindIndex(s => s.Key == key);
		if (i >= 0)
		{
			sessions[i] = change(sessions[i]);
		}
	}
}
