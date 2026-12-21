// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Kopru.App.Services;
using Kopru.Core.Audio;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// One app in the mixer: its icon (or its first letter), name, volume and mute switch, and where its sound plays.
public sealed partial class AppAudioItem : ViewModelBase
{
	private readonly IAppAudioSessions _sessions;
	private double _volume;
	private bool _muted;
	private bool _syncing;

	public AppAudioItem(IAppAudioSessions sessions, AppAudioSession session, Func<string, Bitmap?>? readIcon = null)
	{
		_sessions = sessions;
		Key = session.Key;
		Update(session);
		// The exe's icon, read off the UI thread (the first letter until then, or when it has none).
		if (readIcon != null && session.ExePath is { } path)
		{
			_ = Task.Run(() => readIcon(path)).ContinueWith(t =>
			{
				if (t.Status == TaskStatus.RanToCompletion && t.Result is { } icon)
				{
					RunOnUi(() => Icon = icon);
				}
			}, TaskScheduler.Default);
		}
	}

	[ObservableProperty]
	private Bitmap? _icon;

	public string Key { get; }

	[ObservableProperty]
	private string _name = string.Empty;

	[ObservableProperty]
	private bool _isPlaying;

	[ObservableProperty]
	private bool _isSystemSounds;

	public string Monogram => Name.Length > 0 ? char.ToUpperInvariant(Name[0]).ToString() : "?";

	public double Volume
	{
		get => _volume;
		set
		{
			value = Math.Clamp(Math.Round(value), 0, 100);
			if (value == _volume)
			{
				return;
			}
			_volume = value;
			OnPropertyChanged();
			OnPropertyChanged(nameof(VolumeText));
			if (!_syncing)
			{
				_sessions.SetVolume(Key, (float)(value / 100));
			}
		}
	}

	public string VolumeText => Text.PercentValue(_volume);

	public bool Muted
	{
		get => _muted;
		private set
		{
			if (SetProperty(ref _muted, value))
			{
				OnPropertyChanged(nameof(MuteTip));
			}
		}
	}

	public string MuteTip => Muted ? Text.SystemVolumeUnmute() : Text.SystemVolumeMute();

	[RelayCommand]
	private void ToggleMute()
	{
		Muted = !Muted;
		_sessions.SetMute(Key, Muted);
	}

	public void Update(AppAudioSession session)
	{
		_syncing = true;
		try
		{
			Name = session.IsSystemSounds ? Text.MixerSystemSounds() : session.Name;
			OnPropertyChanged(nameof(Monogram));
			IsPlaying = session.IsPlaying;
			IsSystemSounds = session.IsSystemSounds;
			Volume = Math.Round(session.Volume * 100);
			Muted = session.Muted;
		}
		finally
		{
			_syncing = false;
		}
	}
}

// The mixer opened from the Overview's Sound part: the output and microphone pickers (AudioDevicesViewModel) and one row
// per app that has sound on the default output, following apps that start or stop playing.
public sealed partial class MixerViewModel : ViewModelBase
{
	private readonly IAppAudioSessions? _sessions;
	private readonly Func<string, Bitmap?>? _readIcon;

	public MixerViewModel(IControllerService service, AudioDevicesViewModel audio, Func<string, Bitmap?>? readIcon = null)
	{
		Audio = audio;
		_readIcon = readIcon;
		_sessions = service.AppAudioSessions;
		if (_sessions != null)
		{
			_sessions.Changed += () => RunOnUi(Refresh);
			Refresh();
		}
	}

	public AudioDevicesViewModel Audio { get; }

	public ObservableCollection<AppAudioItem> Apps { get; } = [];

	public bool HasApps => Apps.Count > 0;

	public bool ShowsNoApps => !HasApps;

	public string Title => Text.Mixer();
	public string Tip => Text.MixerTip();
	public string AppsTitle => Text.MixerApps();

	// The mixer is open (the list follows apps that start or stop playing) or closed.
	public void Watch(bool open) => _sessions?.Watch(open);
	public string NoAppsText => Text.MixerNoApps();
	public string WindowsSettingsText => Text.MixerWindowsSettings();

	// Windows' "App volume and device preferences" page (also where an app's output is chosen when routing does not work here).
	public Action<string>? OpenUri { get; set; }

	[RelayCommand]
	private void OpenWindowsSettings() => OpenUri?.Invoke("ms-settings:apps-volume");

	// Windows' sounds first, then the apps that play now, then the rest, each by name.
	private void Refresh()
	{
		IReadOnlyList<AppAudioSession> now = _sessions!.Sessions;
		var keys = now.Select(s => s.Key).ToHashSet();
		for (int i = Apps.Count - 1; i >= 0; i--)
		{
			if (!keys.Contains(Apps[i].Key))
			{
				Apps.RemoveAt(i);
			}
		}
		foreach (AppAudioSession s in now)
		{
			if (Apps.FirstOrDefault(a => a.Key == s.Key) is { } item)
			{
				item.Update(s);
			}
			else
			{
				Apps.Add(new AppAudioItem(_sessions, s, _readIcon));
			}
		}
		List<AppAudioItem> ordered = [.. Apps.OrderByDescending(a => a.IsSystemSounds).ThenByDescending(a => a.IsPlaying)
			.ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
		for (int i = 0; i < ordered.Count; i++)
		{
			int at = Apps.IndexOf(ordered[i]);
			if (at != i)
			{
				Apps.Move(at, i);
			}
		}
		OnPropertyChanged(nameof(HasApps));
		OnPropertyChanged(nameof(ShowsNoApps));
	}
}
