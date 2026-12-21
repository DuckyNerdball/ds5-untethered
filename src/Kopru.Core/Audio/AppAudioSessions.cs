// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Audio;

// One app's sound on the default output (a Core Audio session; several sessions of one app are one entry). Key: what
// tells apps apart across refreshes (the process path, or "system" for Windows' own sounds). Device: the output this app
// was sent to (null: it follows the default).
public sealed record AppAudioSession(string Key, string Name, string? ExePath, float Volume, bool Muted, bool IsPlaying,
	bool IsSystemSounds = false, string? Device = null);

// The apps that have sound on the default output (the mixer). Changed is raised after the list or a level changed
// (an app started or stopped playing, or its volume moved elsewhere); it may come on any thread.
public interface IAppAudioSessions
{
	IReadOnlyList<AppAudioSession> Sessions { get; }

	event Action? Changed;

	void SetVolume(string key, float level);

	void SetMute(string key, bool muted);

	// The mixer is open (true) or closed: while open the list follows apps that start or stop playing.
	void Watch(bool on)
	{
	}

	// Sending one app's sound to another output works here (an undocumented Windows interface; false: the picker opens
	// Windows' own page for it instead).
	bool CanRoute => false;

	// null: back to the default output.
	void Route(string key, string? deviceId) => throw new NotSupportedException();
}
