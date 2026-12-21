// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Kopru.App.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Audio;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Quick Settings' System Volume row: the selected output's Windows volume, set from the slider, following the volume keys
// and a change of output, and the speaker icon as its mute switch.
public class QuickVolumeAppTests
{
	private static (MainWindowViewModel Vm, FakeControllerService Fake) Create(Action<FakeControllerService>? setup = null)
	{
		var fake = new FakeControllerService(animate: false);
		setup?.Invoke(fake);
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })));
		Settle();
		return (vm, fake);
	}

	private static void Settle()
	{
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		Dispatcher.UIThread.RunJobs();
	}

	[AvaloniaFact]
	public void Slider_ShowsAndSetsTheSelectedOutputsVolume()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		Assert.True(a.HasOutputVolume);
		Assert.Equal(40, a.OutputVolume);
		Assert.Equal(Text.PercentValue(40), a.OutputVolumeText);
		a.OutputVolume = 73.4;
		Settle();
		Assert.Equal(73, a.OutputVolume);
		Assert.Equal(0.73f, fake.AudioEndpoints.GetVolume("speaker")!.Value, 3);
		// The other outputs keep theirs.
		Assert.Equal(0.4f, fake.AudioEndpoints.GetVolume("headset"));
	}

	[AvaloniaFact]
	public void Slider_FollowsTheVolumeKeys_AndAnotherOutput()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		var seen = new List<string?>();
		a.PropertyChanged += (_, e) => seen.Add(e.PropertyName);
		fake.AudioEndpoints.VolumeElsewhere("speaker", 0.18f);
		fake.AudioDevices!.RefreshMute();
		Settle();
		Assert.Equal(18, a.OutputVolume);
		Assert.Contains(nameof(AudioDevicesViewModel.OutputVolume), seen);
		fake.AudioEndpoints.VolumeElsewhere("headset", 0.9f);
		a.SelectedOutput = a.Outputs.Single(i => i.Id == "headset");
		Settle();
		Assert.Equal(90, a.OutputVolume);
	}

	[AvaloniaFact]
	public void SpeakerIcon_MutesAndUnmutes_AndFollowsWindows()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		Assert.False(a.OutputMuted);
		Assert.Equal(Text.SystemVolumeMute(), a.VolumeMuteTip);
		a.ToggleOutputMuteCommand.Execute(null);
		Settle();
		Assert.True(a.OutputMuted);
		Assert.True(fake.AudioEndpoints.GetMute("speaker"));
		Assert.Equal(Text.SystemVolumeUnmute(), a.VolumeMuteTip);
		// Unmuted in Windows' own mixer.
		fake.AudioEndpoints.MuteElsewhere("speaker", false);
		fake.AudioDevices!.RefreshMute();
		Settle();
		Assert.False(a.OutputMuted);
		// The microphone's switch is its own.
		Assert.False(fake.AudioEndpoints.GetMute("pad-mic"));
	}

	// Muted, the row says so beyond the crossed icon: the slider faded, the value in the secondary text colour, the icon amber;
	// unmuted, all back.
	[AvaloniaFact]
	public void Muted_FadesTheSlider_GreysTheValue_AndTintsTheIcon()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
		window.Show();
		Settle();
		Grid row = window.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "QuickVolumeRow");
		Slider slider = row.GetVisualDescendants().OfType<Slider>().Single();
		TextBlock value = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("value"));
		IBrush? normalValue = value.Foreground;
		Assert.Equal(1, slider.Opacity);
		fake.AudioEndpoints.MuteElsewhere("speaker", true);
		fake.AudioDevices!.RefreshMute();
		Settle();
		Assert.Contains("muted", row.Classes);
		Assert.InRange(slider.Opacity, 0.3, 0.4);
		Assert.Equal(Brush(window, "TextSecondaryBrush"), Color(value.Foreground));
		Button muteButton = row.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "QuickVolumeMute");
		Kopru.App.Controls.IconSlot icon = muteButton.GetVisualDescendants().OfType<Kopru.App.Controls.IconSlot>().Single(i => i.IsEffectivelyVisible);
		Assert.Equal(Brush(window, "IndicatorWaitBrush"), Color(icon.Stroke));
		fake.AudioEndpoints.MuteElsewhere("speaker", false);
		fake.AudioDevices!.RefreshMute();
		Settle();
		Assert.DoesNotContain("muted", row.Classes);
		Assert.Equal(1, slider.Opacity);
		Assert.Equal(Color(normalValue), Color(value.Foreground));
		window.Close();
	}

	private static Avalonia.Media.Color? Color(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

	private static Avalonia.Media.Color? Brush(Window window, string key) => window.TryFindResource(key, out object? r) ? Color(r as IBrush) : null;

	[AvaloniaFact]
	public void WithoutWindowsDevices_TheRowIsDisabled()
	{
		(MainWindowViewModel vm, _) = Create(f => f.NoAudioDevices = true);
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		Assert.False(a.HasOutputVolume);
		a.OutputVolume = 80;
		a.ToggleOutputMuteCommand.Execute(null);
		Assert.Equal(0, a.OutputVolume);
		Assert.False(a.OutputMuted);
	}

	[AvaloniaFact]
	public void Rows_AreTheLiveCardsBottom_WithTheMixerButtonBeside_AndThePickersUnder()
	{
		(MainWindowViewModel vm, _) = Create();
		var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
		window.Show();
		Settle();
		Grid row = Named<Grid>(window, "QuickVolumeRow");
		Grid micRow = Named<Grid>(window, "QuickMicRow");
		Button mute = Named<Button>(window, "QuickVolumeMute");
		Button micMute = Named<Button>(window, "QuickMicMute");
		Button mixer = Named<Button>(window, "MixerButton");
		ComboBox output = Named<ComboBox>(window, "QuickOutputPicker");
		ComboBox input = Named<ComboBox>(window, "QuickInputPicker");
		Assert.True(row.IsEffectivelyVisible && row.IsEnabled);
		Assert.True(micRow.IsEffectivelyVisible && micRow.IsEnabled);
		Assert.Same(vm.Overview.Quick.Audio.ToggleOutputMuteCommand, mute.Command);
		Assert.Same(vm.Overview.Quick.Audio.ToggleInputMuteCommand, micMute.Command);
		// The sliders are named for screen readers and their tooltips.
		Slider slider = row.GetLogicalDescendants().OfType<Slider>().Single();
		Assert.Equal(Text.SystemVolume(), Avalonia.Automation.AutomationProperties.GetName(slider));
		Assert.Equal(Text.SystemVolume(), ToolTip.GetTip(slider));
		Slider micSlider = micRow.GetLogicalDescendants().OfType<Slider>().Single();
		Assert.Equal(Text.MicVolume(), Avalonia.Automation.AutomationProperties.GetName(micSlider));
		// The pickers show the selected devices; the mixer's tooltip names them too.
		Assert.Same(vm.Overview.Quick.Audio.SelectedOutput, output.SelectedItem);
		Assert.Same(vm.Overview.Quick.Audio.SelectedInput, input.SelectedItem);
		ToolTip.SetIsOpen(mixer, true);
		Settle();
		string[] tip = [.. ((StackPanel)ToolTip.GetTip(mixer)!).Children.OfType<TextBlock>().Select(t => t.Text ?? "")];
		ToolTip.SetIsOpen(mixer, false);
		Assert.Equal([Text.Mixer(), vm.Overview.Quick.Audio.SelectedOutput!.Name, vm.Overview.Quick.Audio.SelectedInput!.Name], tip);
		Border live = Named<Border>(window, "LiveCard");
		// Geometry (in the card's own units: the page is scaled at 960x640): the rows 34 px apart, the 28 px mute buttons, the mixer over both rows' height, the pickers under them.
		Rect r = Bounds(row, live);
		Rect m = Bounds(micRow, live);
		Rect p = Bounds(Named<Grid>(window, "QuickControllerRow"), live);
		// (960x640 is scaled to 0.85: in screen pixels the icons stay 28, the steps 24, the rows at least 32 apart.)
		double scale = UiScale.Factor(960, 640);
		Assert.Equal(0.85, scale, 3);
		Assert.Equal(38, p.Top - r.Top, 0.5);
		Assert.Equal(38, m.Top - p.Top, 0.5);
		Assert.Equal(new Size(33, 33), mute.Bounds.Size);
		Assert.Equal(new Size(33, 33), micMute.Bounds.Size);
		Assert.True(33 * scale >= 28 && 38 * scale >= 32);
		Rect b = Bounds(mixer, live);
		Assert.Equal(36, b.Width, 0.5);
		Assert.True(Math.Abs(r.Top - b.Top) < 0.5 && Math.Abs(m.Bottom - b.Bottom) < 0.5, $"the mixer button {b} spans the rows {r} .. {m}");
		Assert.True(b.Left >= r.Right && b.Left >= m.Right, "the mixer button is right of the rows");
		Rect o = Bounds(output, live), i = Bounds(input, live);
		Assert.True(o.Top >= b.Bottom && Math.Abs(o.Top - i.Top) < 0.5 && o.Right < i.Left, $"the pickers {o} {i} sit side by side under the rows");
		// The two sliders share one x and width.
		Assert.Equal(Bounds(slider, live).Left, Bounds(micSlider, live).Left, 0.5);
		Assert.Equal(Bounds(slider, live).Width, Bounds(micSlider, live).Width, 0.5);
		foreach (RepeatButton step in row.GetLogicalDescendants().Concat(micRow.GetLogicalDescendants()).OfType<RepeatButton>())
		{
			Assert.Equal(new Size(29, 29), step.Bounds.Size);
			Assert.True(29 * scale >= 24);
		}
		// All of it is the Sound part at the live card's bottom, under the live numbers; Quick Settings has none.
		Border sound = Named<Border>(window, "SoundSection");
		Border quick = window.GetLogicalDescendants().OfType<Border>().Single(c => c.Classes.Contains("quickCard"));
		foreach (Control c in new Control[] { row, micRow, mixer, output, input })
		{
			Assert.Contains(sound, c.GetLogicalAncestors());
			Assert.DoesNotContain(quick, c.GetLogicalAncestors());
		}
		Control numbers = Named<Grid>(window, "LiveLink");
		Assert.True(Bounds(sound, live).Top >= Bounds(numbers, live).Bottom);
		Assert.True(Bounds(micRow, live).Bottom <= live.Bounds.Height - live.Padding.Bottom + 0.5);
		window.Close();
	}

	// The - / + buttons step by Windows' volume key step (2 %), within 0..100, on both rows.
	[AvaloniaFact]
	public void Steps_MoveByTwo_WithinTheRange()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		a.OutputVolumeUpCommand.Execute(null);
		Settle();
		Assert.Equal(42, a.OutputVolume);
		Assert.Equal(0.42f, fake.AudioEndpoints.GetVolume("speaker")!.Value, 3);
		a.OutputVolumeDownCommand.Execute(null);
		a.OutputVolumeDownCommand.Execute(null);
		Settle();
		Assert.Equal(38, a.OutputVolume);
		a.OutputVolume = 99;
		a.OutputVolumeUpCommand.Execute(null);
		Assert.Equal(100, a.OutputVolume);
		a.OutputVolume = 1;
		a.OutputVolumeDownCommand.Execute(null);
		Assert.Equal(0, a.OutputVolume);
		a.InputVolumeUpCommand.Execute(null);
		Settle();
		Assert.Equal(42, a.InputVolume);
		Assert.Equal(0.42f, fake.AudioEndpoints.GetVolume("pad-mic")!.Value, 3);
		a.InputVolumeDownCommand.Execute(null);
		Settle();
		Assert.Equal(40, a.InputVolume);
	}

	// The microphone row: the selected microphone's Windows level, set from the slider, following Windows and a change of
	// microphone, its icon the mute switch.
	[AvaloniaFact]
	public void MicRow_SetsAndFollowsTheSelectedMicrophone_AndMutesIt()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		AudioDevicesViewModel a = vm.Overview.Quick.Audio;
		Assert.True(a.HasInputVolume);
		Assert.Equal(40, a.InputVolume);
		a.InputVolume = 66.6;
		Settle();
		Assert.Equal(67, a.InputVolume);
		Assert.Equal(0.67f, fake.AudioEndpoints.GetVolume("pad-mic")!.Value, 3);
		Assert.Equal(0.4f, fake.AudioEndpoints.GetVolume("webcam"));
		fake.AudioEndpoints.VolumeElsewhere("pad-mic", 0.2f);
		fake.AudioDevices!.RefreshMute();
		Settle();
		Assert.Equal(20, a.InputVolume);
		fake.AudioEndpoints.VolumeElsewhere("webcam", 0.9f);
		a.SelectedInput = a.Inputs.Single(i => i.Id == "webcam");
		Settle();
		Assert.Equal(90, a.InputVolume);
		Assert.Equal(Text.MicMute(), a.MicMuteTip);
		a.ToggleInputMuteCommand.Execute(null);
		Settle();
		Assert.True(a.InputMuted);
		Assert.True(fake.AudioEndpoints.GetMute("webcam"));
		Assert.Equal(Text.MicUnmute(), a.MicMuteTip);
		Assert.False(fake.AudioEndpoints.GetMute("speaker"));
	}

	// The microphone turned off in Settings: its row is faded to 40 % and off.
	[AvaloniaFact]
	public void MicOffInSettings_FadesAndDisablesTheMicRow()
	{
		(MainWindowViewModel vm, _) = Create();
		var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
		window.Show();
		Settle();
		vm.Settings.MicEnabled = true;
		Settle();
		Panel level = Named<Panel>(window, "QuickMicLevel");
		Assert.True(level.IsEnabled);
		Assert.Equal(1, level.Opacity);
		vm.Settings.MicEnabled = false;
		Settle();
		Assert.True(vm.Overview.Quick.MicFeatureOff);
		Assert.False(Named<Grid>(window, "QuickMicRow").IsEffectivelyEnabled);
		Assert.Equal(0.4, level.Opacity, 3);
		Assert.Equal(1, Named<Grid>(window, "QuickMicRow").Opacity);
		Assert.True(Named<Grid>(window, "QuickVolumeRow").IsEffectivelyEnabled);
		window.Close();
	}

	// The controller row: the app's own Speaker Volume (Settings > Audio's slider, steps of 5), its gamepad icon the Speaker
	// tile's switch; with headphones in the controller's jack it sets the Headphone Volume (headphones icon, its own name);
	// off with the tile in Low Power.
	[AvaloniaFact]
	public void ControllerRow_SetsTheSpeakerVolume_FollowsHeadphones_AndIsTheSpeakerSwitch()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
		window.Show();
		Settle();
		QuickSettingsViewModel q = vm.Overview.Quick;
		Grid row = Named<Grid>(window, "QuickControllerRow");
		Slider slider = row.GetLogicalDescendants().OfType<Slider>().Single();
		Assert.True(row.IsEffectivelyEnabled);
		Assert.Equal(vm.Settings.SpeakerVolume, slider.Value);
		Assert.Equal(Text.QuickControllerVolume(), Avalonia.Automation.AutomationProperties.GetName(slider));
		// The steps: 5, within 0..100, and the Settings value follows.
		vm.Settings.SpeakerVolume = 80;
		q.ControllerVolumeUpCommand.Execute(null);
		Assert.Equal(85, vm.Settings.SpeakerVolume);
		q.ControllerVolume = 99;
		Assert.Equal(100, vm.Settings.SpeakerVolume);
		q.ControllerVolumeUpCommand.Execute(null);
		Assert.Equal(100, vm.Settings.SpeakerVolume);
		q.ControllerVolume = 2;
		q.ControllerVolumeDownCommand.Execute(null);
		Assert.Equal(0, vm.Settings.SpeakerVolume);
		vm.Settings.SpeakerVolume = 60;
		Settle();
		Assert.Equal(60, slider.Value);
		Assert.Equal(Text.PercentValue(60), q.ControllerVolumeText);
		// The icon is the Speaker tile's switch.
		Button mute = Named<Button>(window, "QuickControllerMute");
		Assert.True(q.SpeakerOn);
		Assert.Equal(Text.QuickControllerSpeakerOff(), q.ControllerMuteTip);
		mute.Command!.Execute(null);
		Settle();
		Assert.False(vm.Settings.SpeakerEnabled);
		Assert.True(q.ControllerMuted);
		Assert.Contains("muted", row.Classes);
		Assert.Equal(Text.QuickControllerSpeakerOn(), q.ControllerMuteTip);
		Assert.Same(IconPaths.GamepadSoundMuted, mute.GetLogicalDescendants().OfType<IconSlot>().Single(i => i.IsEffectivelyVisible).Data);
		mute.Command.Execute(null);
		Settle();
		Assert.True(vm.Settings.SpeakerEnabled);
		Assert.Same(IconPaths.GamepadSound, mute.GetLogicalDescendants().OfType<IconSlot>().Single(i => i.IsEffectivelyVisible).Data);
		// Headphones in the jack: the row sets their volume, under their name and icon; out again, the speaker's.
		vm.Settings.HeadphoneVolume = 35;
		fake.HeadphonesPlugged = true;
		fake.RaiseStateChanged();
		Settle();
		Assert.True(q.ControllerHeadphones);
		Assert.Equal(35, slider.Value);
		Assert.Equal(Text.QuickControllerHeadphoneVolume(), Avalonia.Automation.AutomationProperties.GetName(slider));
		Assert.Same(IconPaths.Headphones, mute.GetLogicalDescendants().OfType<IconSlot>().Single(i => i.IsEffectivelyVisible).Data);
		q.ControllerVolumeUpCommand.Execute(null);
		Assert.Equal(40, vm.Settings.HeadphoneVolume);
		Assert.Equal(60, vm.Settings.SpeakerVolume);
		fake.HeadphonesPlugged = false;
		fake.RaiseStateChanged();
		Settle();
		Assert.Equal(60, slider.Value);
		// Low Power holds the speaker off: the row is off with the reason as its icon's tip.
		vm.Settings.LowPowerOn = true;
		Settle();
		Assert.False(row.IsEffectivelyEnabled);
		Assert.True(q.ControllerMuted);
		Assert.Equal(Text.QuickSpeakerOffLowPower(), q.ControllerMuteTip);
		Assert.True(vm.Settings.SpeakerEnabled);
		window.Close();
	}

	private static T Named<T>(Window window, string name) where T : Control =>
		window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

	private static Rect Bounds(Visual c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);
}
