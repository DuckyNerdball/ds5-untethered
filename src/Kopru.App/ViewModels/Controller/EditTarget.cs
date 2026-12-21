// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Avalonia.Media;
using Kopru.App.Services;
using Kopru.Core.Bridge;
using Kopru.Core.Input;
using Kopru.Core.Lighting;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;

namespace Kopru.App.ViewModels;

// What the Light and Controller pages edit: the profile the selected controller runs. A controller on the global settings
// (or on its own profile when that is also the active global one) edits SettingsState as before, which captures the change
// into the active profile; a controller on a profile of its own edits that profile in the profile book, which pushes it to
// that controller only. The properties carry SettingsState's names, and PropertyChanged forwards SettingsState's own
// changes, so a page listens here instead of there: a global change of a profile setting is left out while the selected
// controller runs its own profile, and switching controllers raises every profile setting.
public sealed class EditTarget : ViewModelBase
{
	// The profile settings these pages edit, with what each one changes besides itself.
	private static readonly Dictionary<string, string[]> Edited = new()
	{
		[nameof(SettingsState.LightFromGame)] = [],
		[nameof(SettingsState.LightbarColour)] = [nameof(SettingsState.LightColor)],
		[nameof(SettingsState.Brightness)] = [nameof(SettingsState.BrightnessText), nameof(SettingsState.LightIntensity)],
		[nameof(SettingsState.PlayerLeds)] = [],
		[nameof(SettingsState.PlayerLedPattern)] = [],
		[nameof(SettingsState.PlayerLedBrightness)] = [],
		[nameof(SettingsState.LightMode)] = [],
		[nameof(SettingsState.BreathingPeriod)] = [],
		[nameof(SettingsState.BreathingMin)] = [],
		[nameof(SettingsState.BreathingMax)] = [],
		[nameof(SettingsState.RainbowSpeed)] = [],
		[nameof(SettingsState.Tuning)] = [],
		[nameof(SettingsState.Remap)] = [],
		[nameof(SettingsState.Gyro)] = [],
	};

	private static readonly HashSet<string> Derived =
		[nameof(SettingsState.LightColor), nameof(SettingsState.BrightnessText), nameof(SettingsState.LightIntensity)];

	private readonly IControllerService _service;
	private readonly SettingsState _settings;
	// The profile edited in the profile book (null: SettingsState), and its values as last announced.
	private string? _profileId;
	private ProfileValues? _seen;
	private string _key = string.Empty;

	public EditTarget(IControllerService service, SettingsState settings)
	{
		_service = service;
		_settings = settings;
		Follow(announce: false);
		settings.PropertyChanged += OnSettingsChanged;
		settings.ProfilesChanged += () => RunOnUi(OnProfilesChanged);
		settings.ControllerProfilesChanged += () => RunOnUi(OnProfilesChanged);
		settings.KnownControllersChanged += () => RunOnUi(RaiseEditing);
		service.StateChanged += (_, _) => RunOnUi(() => Follow(announce: true));
	}

	public SettingsState Settings => _settings;

	// The edits go to a profile of the selected controller's own (not the global settings).
	public bool IsOwnProfile => _profileId != null;

	// The profile edited in the profile book, or null for the global settings.
	public string? ProfileId => _profileId;

	// "Editing: ..." under the page's controller selector: shown with several controllers, or while the one controller runs
	// a profile of its own (so a single controller on the global settings looks as it always did).
	public bool ShowsEditing => _service.Controllers.Count > 1 || OwnProfileOfSelected != null;

	// "Editing:", the profile's name (semibold on the page) and whom the edits reach.
	public string EditingLabel => Text.ControllerEditingLabel();

	public string EditingName => SelectedOwnProfile is { } profile ? SettingsState.DisplayName(profile) : Text.ControllerGlobalProfile();

	public string EditingScope => SelectedOwnProfile is not { } profile ? Text.ControllerEditingGlobalScope()
		: profile.Id == _settings.Profiles.ActiveId || _service.SelectedController is not { } selected ? Text.ControllerEditingSharedScope()
		: Text.ControllerEditingOwnScope(_settings.ControllerName(selected));

	public string EditingText => $"{EditingLabel} {EditingName} {EditingScope}";

	// The sidebar card's profile line: the profile the selected controller runs (its own, or the active global one).
	public string ProfileLine => SelectedOwnProfile is { } profile ? Text.ProfileLabel() + " · " + SettingsState.DisplayName(profile) : _settings.ActiveProfileLine;

	private ControllerProfile? SelectedOwnProfile => OwnProfileOfSelected is { } own ? _settings.Profiles.Find(own) : null;

	private void RaiseEditing()
	{
		OnPropertyChanged(nameof(EditingName));
		OnPropertyChanged(nameof(EditingScope));
		OnPropertyChanged(nameof(EditingText));
		OnPropertyChanged(nameof(ProfileLine));
	}

	public bool LightFromGame
	{
		get => IsOwnProfile ? Values.LightFromGame : _settings.LightFromGame;
		set => Edit(v => v with { LightFromGame = value }, () => _settings.LightFromGame = value, nameof(LightFromGame));
	}

	public uint LightbarColour
	{
		get => IsOwnProfile ? Values.LightbarColour : _settings.LightbarColour;
		set => Edit(v => v with { LightbarColour = value }, () => _settings.LightbarColour = value, nameof(LightbarColour));
	}

	public double Brightness
	{
		get => IsOwnProfile ? Values.Brightness : _settings.Brightness;
		set => Edit(v => v with { Brightness = value }, () => _settings.Brightness = value, nameof(Brightness));
	}

	public string BrightnessText => Text.PercentValue(Math.Round(Brightness));

	public Color LightColor => Color.FromRgb((byte)(LightbarColour >> 16), (byte)(LightbarColour >> 8), (byte)LightbarColour);

	public double LightIntensity => 0.15 + 0.85 * Math.Clamp(Brightness / 100.0, 0, 1);

	// The switch and the pattern keep each other in step, as SettingsState's do: Off is the switch off, the switch on
	// brings back player 1.
	public bool PlayerLeds
	{
		get => IsOwnProfile ? Values.PlayerLeds : _settings.PlayerLeds;
		set => Edit(v => v with
		{
			PlayerLeds = value,
			PlayerLedPattern = !value ? PlayerLedPattern.Off : PatternOf(v) == PlayerLedPattern.Off ? PlayerLedPattern.One : PatternOf(v)
		}, () => _settings.PlayerLeds = value, nameof(PlayerLeds), nameof(PlayerLedPattern));
	}

	public PlayerLedPattern PlayerLedPattern
	{
		get => IsOwnProfile ? PatternOf(Values) : _settings.PlayerLedPattern;
		set => Edit(v => v with { PlayerLedPattern = value, PlayerLeds = value != PlayerLedPattern.Off }, () => _settings.PlayerLedPattern = value,
			nameof(PlayerLedPattern), nameof(PlayerLeds));
	}

	public LedBrightness PlayerLedBrightness
	{
		get => IsOwnProfile ? Values.PlayerLedBrightness : _settings.PlayerLedBrightness;
		set => Edit(v => v with { PlayerLedBrightness = value }, () => _settings.PlayerLedBrightness = value, nameof(PlayerLedBrightness));
	}

	public LightMode LightMode
	{
		get => IsOwnProfile ? (Enum.IsDefined(Values.LightMode) ? Values.LightMode : LightMode.Static) : _settings.LightMode;
		set => Edit(v => v with { LightMode = value }, () => _settings.LightMode = value, nameof(LightMode));
	}

	public double BreathingPeriod
	{
		get => IsOwnProfile ? Values.BreathingPeriod : _settings.BreathingPeriod;
		set => Edit(v => v with { BreathingPeriod = value }, () => _settings.BreathingPeriod = value, nameof(BreathingPeriod));
	}

	public double BreathingMin
	{
		get => IsOwnProfile ? Values.BreathingMin : _settings.BreathingMin;
		set => Edit(v => v with { BreathingMin = value }, () => _settings.BreathingMin = value, nameof(BreathingMin));
	}

	public double BreathingMax
	{
		get => IsOwnProfile ? Values.BreathingMax : _settings.BreathingMax;
		set => Edit(v => v with { BreathingMax = value }, () => _settings.BreathingMax = value, nameof(BreathingMax));
	}

	public double RainbowSpeed
	{
		get => IsOwnProfile ? Values.RainbowSpeed : _settings.RainbowSpeed;
		set => Edit(v => v with { RainbowSpeed = value }, () => _settings.RainbowSpeed = value, nameof(RainbowSpeed));
	}

	public InputTuning Tuning
	{
		get => IsOwnProfile ? Values.Tuning ?? InputTuning.Default : _settings.Tuning;
		set => Edit(v => v with { Tuning = value }, () => _settings.Tuning = value, nameof(Tuning));
	}

	public RemapSettings Remap
	{
		get => IsOwnProfile ? Values.Remap ?? RemapSettings.Default : _settings.Remap;
		set => Edit(v => v with { Remap = value }, () => _settings.Remap = value, nameof(Remap));
	}

	public GyroSettings Gyro
	{
		get => IsOwnProfile ? Values.Gyro ?? GyroSettings.Default : _settings.Gyro;
		set => Edit(v => v with { Gyro = value }, () => _settings.Gyro = value, nameof(Gyro));
	}

	// The light the selected controller gets from these settings (the Light page's preview).
	public LightSettings Light => (IsOwnProfile ? _settings.SettingsFor(Values) : _settings.ToSettings()).Light;

	private ProfileValues Values => _seen ?? _settings.CaptureValues();

	private string? OwnProfileOfSelected => _service.SelectedController is { } s ? _settings.ControllerProfileId(s.Id) : null;

	private static PlayerLedPattern PatternOf(ProfileValues v) => v.PlayerLedPattern ?? (v.PlayerLeds ? PlayerLedPattern.One : PlayerLedPattern.Off);

	private void Edit(Func<ProfileValues, ProfileValues> change, Action global, params string[] names)
	{
		if (_profileId == null)
		{
			global();
			return;
		}
		ProfileValues before = Values;
		ProfileValues after = change(before);
		if (after == before)
		{
			return;
		}
		// Announced before the book raises its change, so that change finds nothing new.
		_seen = after;
		_settings.Profiles.Update(_profileId, after);
		foreach (string name in names)
		{
			Raise(name);
		}
	}

	// Picks up the selected controller and its profile; a different target announces every setting.
	private void Follow(bool announce)
	{
		string? own = OwnProfileOfSelected;
		ControllerProfile? profile = own == null || own == _settings.Profiles.ActiveId ? null : _settings.Profiles.Find(own);
		string key = $"{_service.SelectedController?.Id}|{profile?.Id}|{_service.Controllers.Count}|{_settings.Profiles.ActiveId}|{(SelectedOwnProfile is { } shown ? shown.Id + ":" + SettingsState.DisplayName(shown) : "")}";
		if (key == _key)
		{
			return;
		}
		bool targetChanged = profile?.Id != _profileId;
		_key = key;
		_profileId = profile?.Id;
		_seen = profile?.Values;
		if (!announce)
		{
			return;
		}
		OnPropertyChanged(nameof(IsOwnProfile));
		OnPropertyChanged(nameof(ProfileId));
		OnPropertyChanged(nameof(ShowsEditing));
		RaiseEditing();
		if (targetChanged)
		{
			foreach (string name in Edited.Keys)
			{
				Raise(name);
			}
		}
	}

	// A profile changed (in the book, another page, a profile removed or activated): the edited one's new values.
	private void OnProfilesChanged()
	{
		Follow(announce: true);
		if (_profileId == null || _settings.Profiles.Find(_profileId) is not { } profile || profile.Values == _seen)
		{
			return;
		}
		ProfileValues before = _seen ?? profile.Values;
		_seen = profile.Values;
		foreach (string name in Edited.Keys)
		{
			if (!Equals(ValueOf(before, name), ValueOf(profile.Values, name)))
			{
				Raise(name);
			}
		}
	}

	private static object? ValueOf(ProfileValues v, string name) => name switch
	{
		nameof(LightFromGame) => v.LightFromGame,
		nameof(LightbarColour) => v.LightbarColour,
		nameof(Brightness) => v.Brightness,
		nameof(PlayerLeds) => v.PlayerLeds,
		nameof(PlayerLedPattern) => PatternOf(v),
		nameof(PlayerLedBrightness) => v.PlayerLedBrightness,
		nameof(LightMode) => v.LightMode,
		nameof(BreathingPeriod) => v.BreathingPeriod,
		nameof(BreathingMin) => v.BreathingMin,
		nameof(BreathingMax) => v.BreathingMax,
		nameof(RainbowSpeed) => v.RainbowSpeed,
		nameof(Tuning) => v.Tuning,
		nameof(Remap) => v.Remap,
		nameof(Gyro) => v.Gyro,
		_ => null
	};

	private void Raise(string name)
	{
		OnPropertyChanged(name);
		foreach (string also in Edited.TryGetValue(name, out string[]? more) ? more : [])
		{
			OnPropertyChanged(also);
		}
	}

	// SettingsState changed: passed on, except a global profile setting while the selected controller runs its own.
	private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
	{
		string? name = e.PropertyName;
		if (_profileId != null && name != null && (Edited.ContainsKey(name) || Derived.Contains(name)))
		{
			return;
		}
		OnPropertyChanged(e);
		if (name == nameof(SettingsState.ActiveProfileLine))
		{
			OnPropertyChanged(nameof(ProfileLine));
		}
	}

	protected override void OnLanguageChanged()
	{
		OnPropertyChanged(nameof(EditingLabel));
		RaiseEditing();
		OnPropertyChanged(nameof(BrightnessText));
	}
}
