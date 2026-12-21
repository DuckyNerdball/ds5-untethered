// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.Core.Bridge;
using Kopru.Core.Lighting;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

public sealed class LightChoice<T>(T value, Func<string> name) : LabelledChoice(name)
{
	public T Value { get; } = value;
}

// Light page: the Use The Game's Light switch on top, then the user's own light (effect mode and its settings, player
// LEDs) and the live preview of it (the light bar animates on the
// controller drawing; the view ticks AdvancePreview about 30 times a second while it is shown and the mode moves).
public sealed partial class LightViewModel
{
	private readonly Stopwatch _previewClock = Stopwatch.StartNew();

	public IReadOnlyList<LightChoice<LightMode>> Modes { get; } =
	[
		new(LightMode.Static, () => Text.LightModeStatic()),
		new(LightMode.Breathing, () => Text.LightModeBreathing()),
		new(LightMode.Rainbow, () => Text.LightModeRainbow()),
		new(LightMode.Battery, () => Text.LightModeBattery()),
	];

	public IReadOnlyList<LightChoice<PlayerLedPattern>> Patterns { get; } =
	[
		new(PlayerLedPattern.Off, () => Text.PlayerLedsOff()),
		new(PlayerLedPattern.One, () => "1"),
		new(PlayerLedPattern.Two, () => "2"),
		new(PlayerLedPattern.Three, () => "3"),
		new(PlayerLedPattern.Four, () => "4"),
		new(PlayerLedPattern.All, () => Text.PlayerLedsAll()),
	];

	public IReadOnlyList<LightChoice<LedBrightness>> LedLevels { get; } =
	[
		new(LedBrightness.Low, () => Text.LedBrightnessLow()),
		new(LedBrightness.Medium, () => Text.LedBrightnessMedium()),
		new(LedBrightness.High, () => Text.LedBrightnessHigh()),
	];

	public string ModeLabel => Text.LightModeLabel();
	public string ModeHint => Target.LightMode switch
	{
		LightMode.Breathing => Text.LightModeBreathingHint(),
		LightMode.Rainbow => Text.LightModeRainbowHint(),
		LightMode.Battery => Text.LightModeBatteryHint(),
		_ => Text.LightModeStaticHint()
	};
	public string BreathingPeriodLabel => Text.BreathingPeriodLabel();
	public string BreathingMinLabel => Text.BreathingMinLabel();
	public string BreathingMaxLabel => Text.BreathingMaxLabel();
	public string RainbowSpeedLabel => Text.RainbowSpeedLabel();
	public string BreathingPeriodText => Text.SecondsValue(Target.BreathingPeriod);
	public string BreathingMinText => Text.PercentValue(Math.Round(Target.BreathingMin));
	public string BreathingMaxText => Text.PercentValue(Math.Round(Target.BreathingMax));
	public string RainbowSpeedText => Text.SpeedValue(Target.RainbowSpeed);
	public string PatternHint => Text.PlayerLedsPatternHint();
	public string LedBrightnessLabel => Text.LedBrightnessLabel();

	// The page's top switch: the game's light over the user's own (the one place for it).
	public string GameLightLabel => Text.LightFromGame();
	public string GameLightHint => Text.LightFromGameHint();
	public string OwnLightLabel => Text.LightOwnGroup();

	// Why the switch does nothing now (empty while it works): Low Power darkens the light, an Xbox 360 pad takes no
	// colour from games.
	public string GameLightOffReason => Settings.GameLightWorks ? string.Empty
		: Settings.LowPowerOn ? Text.LightOffLowPower() : Text.GameLightOffXbox();
	public bool HasGameLightOffReason => GameLightOffReason.Length > 0;

	// Which settings show: the colour for static and breathing; battery and rainbow pick their own (the "Game" mode is gone:
	// the game's light is the Use The Game's Light switch).
	public bool ShowsColour => Target.LightMode is LightMode.Static or LightMode.Breathing;
	public bool ShowsBreathing => Target.LightMode == LightMode.Breathing;
	public bool ShowsRainbow => Target.LightMode == LightMode.Rainbow;

	public LightChoice<LightMode>? SelectedMode
	{
		get => Modes.FirstOrDefault(m => m.Value == Target.LightMode);
		set
		{
			if (value != null)
			{
				Target.LightMode = value.Value;
			}
		}
	}

	public LightChoice<PlayerLedPattern>? SelectedPattern
	{
		get => Patterns.FirstOrDefault(m => m.Value == Target.PlayerLedPattern);
		set
		{
			if (value != null)
			{
				Target.PlayerLedPattern = value.Value;
			}
		}
	}

	// The player LED pattern and their brightness as segmented choices (SelectedIndex); -1 from the view selects nothing
	// and changes nothing.
	public int PatternIndex
	{
		get => IndexOf(Patterns, Target.PlayerLedPattern);
		set
		{
			if (value >= 0 && value < Patterns.Count)
			{
				Target.PlayerLedPattern = Patterns[value].Value;
			}
		}
	}

	public int LedLevelIndex
	{
		get => IndexOf(LedLevels, Target.PlayerLedBrightness);
		set
		{
			if (value >= 0 && value < LedLevels.Count)
			{
				Target.PlayerLedBrightness = LedLevels[value].Value;
			}
		}
	}

	private static int IndexOf<T>(IReadOnlyList<LightChoice<T>> choices, T value)
	{
		for (int i = 0; i < choices.Count; i++)
		{
			if (EqualityComparer<T>.Default.Equals(choices[i].Value, value))
			{
				return i;
			}
		}
		return -1;
	}

	public LightChoice<LedBrightness>? SelectedLedLevel
	{
		get => LedLevels.FirstOrDefault(m => m.Value == Target.PlayerLedBrightness);
		set
		{
			if (value != null)
			{
				Target.PlayerLedBrightness = value.Value;
			}
		}
	}

	// Live preview.
	[ObservableProperty]
	private Color _previewColor;

	// What the selected controller shows: controllers 2-4 show their number (BridgeManager.LightForSlot).
	public int PreviewPlayerMask => LightAnimator.PatternMask(ShownPattern);

	private int SelectedSlot => _service.SelectedController?.Slot ?? 1;

	private PlayerLedPattern ShownPattern => BridgeManager.LightForSlot(Target.Light, SelectedSlot).Options.PlayerPattern;

	// The pattern chosen is not what this controller shows (it is player 2-4): a line under the pattern says why.
	public bool ShowsPlayerSlotHint => ShownPattern != Target.PlayerLedPattern;
	public string PlayerSlotHint => Text.LightPlayerSlotHint(SelectedSlot);

	public bool IsPreviewAnimated => LightAnimator.IsAnimated(Target.Light, PreviewBattery);

	// The light bar's colour in the preview at time t (brightness shows through LightIntensity).
	public void UpdatePreview(TimeSpan t)
	{
		LightSettings light = Target.Light with { Brightness = 1 };
		Rgb c = LightAnimator.ColourAt(light, t, PreviewBattery);
		PreviewColor = Color.FromRgb(c.R, c.G, c.B);
	}

	public void AdvancePreview()
	{
		if (IsPreviewAnimated)
		{
			UpdatePreview(_previewClock.Elapsed);
		}
	}

	private BatteryStatus? PreviewBattery => _service.HasBattery
		? new BatteryStatus((int)Math.Round(_service.BatteryPercent), _service.IsCharging ? ChargeState.Charging : ChargeState.Discharging)
		: null;

	private void InitEffects()
	{
		UpdatePreview(TimeSpan.Zero);
		Target.PropertyChanged += OnSettingsChanged;
	}

	private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case nameof(SettingsState.LightMode):
				OnPropertyChanged(nameof(SelectedMode));
				OnPropertyChanged(nameof(ModeHint));
				OnPropertyChanged(nameof(ShowsColour));
				OnPropertyChanged(nameof(ShowsBreathing));
				OnPropertyChanged(nameof(ShowsRainbow));
				break;
			case nameof(SettingsState.PlayerLedPattern):
				OnPropertyChanged(nameof(SelectedPattern));
				OnPropertyChanged(nameof(PatternIndex));
				OnPropertyChanged(nameof(PreviewPlayerMask));
				break;
			case nameof(SettingsState.PlayerLedBrightness):
				OnPropertyChanged(nameof(SelectedLedLevel));
				OnPropertyChanged(nameof(LedLevelIndex));
				break;
			case nameof(SettingsState.BreathingPeriod):
				OnPropertyChanged(nameof(BreathingPeriodText));
				break;
			case nameof(SettingsState.BreathingMin):
				OnPropertyChanged(nameof(BreathingMinText));
				break;
			case nameof(SettingsState.BreathingMax):
				OnPropertyChanged(nameof(BreathingMaxText));
				break;
			case nameof(SettingsState.RainbowSpeed):
				OnPropertyChanged(nameof(RainbowSpeedText));
				break;
			case nameof(SettingsState.GameLightWorks):
			case nameof(SettingsState.LowPowerOn):
				OnPropertyChanged(nameof(GameLightOffReason));
				OnPropertyChanged(nameof(HasGameLightOffReason));
				break;
		}
		// Also after the selected controller changed (its slot).
		OnPropertyChanged(nameof(PreviewPlayerMask));
		OnPropertyChanged(nameof(ShowsPlayerSlotHint));
		OnPropertyChanged(nameof(PlayerSlotHint));
		OnPropertyChanged(nameof(IsPreviewAnimated));
		UpdatePreview(_previewClock.Elapsed);
	}
}
