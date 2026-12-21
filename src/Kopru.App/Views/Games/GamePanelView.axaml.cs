// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.Core.Localization;

namespace Kopru.App.Views;

// A game's settings in the Games page's pop-up (see GamePanelView.axaml): the header, the segmented switch and the three
// segments in one host. The host is as tall as the tallest segment (measured again when the width, the language or what
// the segments show changes), so switching segments never changes the pop-up's size. Ctrl+Tab and Ctrl+Shift+Tab switch
// segments anywhere in the pop-up; the keyboard then stays on the switch.
public partial class GamePanelView : UserControl
{
	// From this width Triggers shows its two cards side by side (and nothing scrolls); below it they stack and the segments
	// scroll. Vibration keeps its drawing and its rows side by side at every width.
	public const double TwoColumnWidth = 640;
	public const double ColumnGap = 12;
	// The one-column segments (Game, Sound And Light) and the default profile's offer: this wide at most, from the left.
	public const double SingleColumnWidth = 520;

	private GamePanelViewModel? _model;
	private bool _heightQueued;
	private bool _arranged;

	public GamePanelView()
	{
		InitializeComponent();
		SizeChanged += (_, e) =>
		{
			Arrange(e.NewSize.Width >= TwoColumnWidth, e.NewSize.Width);
			QueueHeight();
		};
		Arrange(false, 0);
		DataContextChanged += (_, _) => Follow(DataContext as GamePanelViewModel);
		AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
		// Longer or shorter words: the segments are measured again (only while the pop-up is in a window).
		AttachedToVisualTree += (_, _) => Localizer.LanguageChanged += OnLanguageChanged;
		DetachedFromVisualTree += (_, _) => Localizer.LanguageChanged -= OnLanguageChanged;
	}

	private void OnLanguageChanged(Language language) => Dispatcher.UIThread.Post(QueueHeight);

	public bool IsTwoColumns { get; private set; }

	// Puts the keyboard on Close, so Esc reaches the page and Tab starts in the panel.
	public void FocusClose() => ClosePanelButton.Focus();

	private void Follow(GamePanelViewModel? model)
	{
		if (_model != null)
		{
			_model.NamingStarted -= FocusName;
			_model.PropertyChanged -= OnModelChanged;
			_model.Feel.PropertyChanged -= OnModelChanged;
			_model.AudioHaptics.PropertyChanged -= OnModelChanged;
		}
		_model = model;
		if (_model != null)
		{
			_model.NamingStarted += FocusName;
			_model.PropertyChanged += OnModelChanged;
			_model.Feel.PropertyChanged += OnModelChanged;
			_model.AudioHaptics.PropertyChanged += OnModelChanged;
		}
		QueueHeight();
	}

	// What a segment shows may have changed (the game, its profile, a row shown or hidden, a wrapped status line).
	private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		ArrangeTriggers();
		QueueHeight();
	}

	// The profile name field opened: the keyboard goes to it with the name selected, so typing replaces it.
	private void FocusName() => Dispatcher.UIThread.Post(() =>
	{
		ProfileNameBox.Focus();
		ProfileNameBox.SelectAll();
	}, DispatcherPriority.Loaded);

	// Ctrl+Tab / Ctrl+Shift+Tab: the next or previous segment; the keyboard goes to the switch.
	private void OnKeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Key != Key.Tab || !e.KeyModifiers.HasFlag(KeyModifiers.Control) || _model == null)
		{
			return;
		}
		_model.StepSegment(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
		FocusTabs();
		e.Handled = true;
	}

	// The keyboard on the switch's selected segment.
	public void FocusTabs()
	{
		if (PanelTabs.ContainerFromIndex(PanelTabs.SelectedIndex) is { } item)
		{
			item.Focus(NavigationMethod.Directional);
		}
		else
		{
			PanelTabs.Focus();
		}
	}

	// Triggers in two columns side by side or stacked; the Game segment and the default profile's offer up to
	// SingleColumnWidth wide; the picture's size; scrolling (and room for its bar) only where the columns stack.
	private void Arrange(bool wide, double width)
	{
		if (IsTwoColumns != wide || !_arranged)
		{
			_arranged = true;
			IsTwoColumns = wide;
			ArrangeTriggers();
			PanelScroll.VerticalScrollBarVisibility = wide ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
			SegmentHost.Margin = wide ? default : new Thickness(0, 0, NarrowScrollRoom, 0);
		}
		double single = Math.Max(0, Math.Min(SingleColumnWidth, width - SegmentHost.Margin.Left - SegmentHost.Margin.Right));
		IEnumerable<Layoutable> singles = Array.Empty<Layoutable>()
			.Concat(VibrationSegment.Children.Concat(TriggersSegment.Children).OfType<ContentControl>().Where(c => c.Classes.Contains("single")));
		foreach (Layoutable part in singles)
		{
			part.Width = width > 0 ? single : double.NaN;
		}
	}

	// Triggers: in the Trigger Rumble card the fallback effect takes the strength's place when the game's effects do not
	// show, else (the profile editor) a row of its own under it.
	private void ArrangeTriggers()
	{
		int row = _model?.ShowsGameEffects ?? true ? 1 : 0;
		Grid.SetRow(RumbleFallbackLabel, row);
		Grid.SetRow(RumbleFallbackControls, row);
	}

	// Rumble Feel: its choices beside the label in the control column, or (a word too long for its share of that column)
	// under the label at the row's full width, like the Cable card; never a smaller font. Decided from the control
	// column's width alone, so the stacked picker's wider cells never switch it back.
	public bool FeelPickerStacked => Grid.GetRow(PanelFeelPicker) == 1;

	private void ArrangeStackedPickers()
	{
		ArrangeStacked(PanelFeelRow, PanelFeelPicker);
		ArrangeWidePicker(PanelBandRow, PanelBandPicker);
	}

	// The width a segmented picker needs for its longest choice in every cell (uniform cells), and the control column's.
	private (double Needed, double Column)? PickerWidths(ListBox picker)
	{
		List<ListBoxItem> items = picker.GetVisualDescendants().OfType<ListBoxItem>().ToList();
		if (items.Count == 0 || this.FindResource("PanelControlWidth") is not double column)
		{
			return null;
		}
		double widest = 0;
		foreach (ListBoxItem item in items)
		{
			if (item.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault() is { } text)
			{
				widest = Math.Max(widest, NaturalWidth(text) + item.Padding.Left + item.Padding.Right);
			}
		}
		double chrome = picker.Padding.Left + picker.Padding.Right + picker.BorderThickness.Left + picker.BorderThickness.Right;
		return (Math.Ceiling(widest * items.Count + chrome), column);
	}

	private static double NaturalWidth(TextBlock text)
	{
		var probe = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily, FontWeight = text.FontWeight };
		probe.Measure(Size.Infinity);
		return probe.DesiredSize.Width;
	}

	// Sound Range: never stacked (no room for another row in its column); wider than the control column, to the left,
	// while its label keeps its own width beside it, and only past that its words are shortened (full word as tooltip).
	public bool BandPickerWidened => this.FindResource("PanelControlWidth") is double column && PanelBandPicker.Width > column + 0.5;

	private void ArrangeWidePicker(Grid row, ListBox picker)
	{
		if (PickerWidths(picker) is not (double needed, double column) || row.Bounds.Width <= 0)
		{
			return;
		}
		double label = row.Children.OfType<TextBlock>().FirstOrDefault() is { } text ? NaturalWidth(text) : 0;
		double room = Math.Max(column, row.Bounds.Width - label - row.ColumnSpacing);
		double width = Math.Clamp(needed, column, room);
		if (Math.Abs(picker.Width - width) >= 0.5)
		{
			picker.Width = width;
		}
	}

	private void ArrangeStacked(Grid row, ListBox picker)
	{
		if (PickerWidths(picker) is not (double needed, double column))
		{
			return;
		}
		bool tooLong = needed > column;
		if (tooLong == (Grid.GetRow(picker) == 1))
		{
			return;
		}
		Grid.SetRow(picker, tooLong ? 1 : 0);
		Grid.SetColumn(picker, tooLong ? 0 : 1);
		Grid.SetColumnSpan(picker, tooLong ? 2 : 1);
		picker.Width = tooLong ? double.NaN : column;
		picker.HorizontalAlignment = tooLong ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
		row.RowSpacing = tooLong ? 6 : 0;
	}

	// Room right of the segments for the scroll bar, where they stack and scroll.
	public const double NarrowScrollRoom = 12;

	// The Vibration card keeps the height of its tallest view (each shown for the measure only, with its "In Use" chip
	// outside the profile editor, as any of them can be the one in use), so picking another view or a change of what is in
	// use never moves the card's edge.
	private void UpdateVibrationRoom(double hostWidth)
	{
		Control[] views = [PanelGameEffects, PanelRumbleAndAudio];
		Dictionary<Control, bool> shown = views.ToDictionary(v => v, v => v.IsVisible);
		bool withChip = _model?.IsProfileEditor != true;
		double tallest = 0;
		VibrationViewsHost.MinHeight = 0;
		void Measure()
		{
			foreach (Layoutable part in VibrationCard.GetVisualDescendants().OfType<Layoutable>())
			{
				part.InvalidateMeasure();
			}
			VibrationCard.InvalidateMeasure();
			// A little narrower than it will be: a line that only just fits when measured can wrap once arranged.
			VibrationCard.Measure(new Size(Math.Max(0, hostWidth - 2), double.PositiveInfinity));
		}
		foreach (Control view in views)
		{
			foreach (Control other in views)
			{
				other.SetCurrentValue(IsVisibleProperty, other == view);
			}
			// The first measure of a view never shown builds its parts (the chip's template among them).
			Measure();
			List<Control> chips = withChip ? view.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "PanelActiveChip").ToList() : [];
			Dictionary<Control, bool> chipShown = chips.ToDictionary(c => c, c => c.IsVisible);
			foreach (Control chip in chips)
			{
				chip.SetCurrentValue(IsVisibleProperty, true);
			}
			Measure();
			tallest = Math.Max(tallest, VibrationViewsHost.DesiredSize.Height);
			foreach (Control chip in chips)
			{
				chip.SetCurrentValue(IsVisibleProperty, chipShown[chip]);
			}
		}
		foreach (Control view in views)
		{
			view.SetCurrentValue(IsVisibleProperty, shown[view]);
		}
		VibrationViewsHost.MinHeight = Math.Ceiling(tallest);
	}
	private void QueueHeight()
	{
		if (_heightQueued)
		{
			return;
		}
		_heightQueued = true;
		Dispatcher.UIThread.Post(() =>
		{
			_heightQueued = false;
			UpdateHostHeight();
		}, DispatcherPriority.Loaded);
	}

	// The host's MinHeight: the tallest segment at the host's width (each measured shown, the hidden ones only for the
	// measure), so every segment gets the same height.
	public void UpdateHostHeight()
	{
		double width = SegmentHost.Bounds.Width;
		if (width <= 0 || !IsEffectivelyVisible && _model?.IsOpen != true)
		{
			return;
		}
		ArrangeStackedPickers();
		double tallest = 0;
		foreach (Control segment in new Control[] { GameSegment, VibrationSegment, TriggersSegment })
		{
			bool shown = segment.IsVisible;
			if (!shown)
			{
				segment.SetCurrentValue(IsVisibleProperty, true);
			}
			if (segment == TriggersSegment)
			{
				UpdateCustomTriggerRoom(width);
			}
			if (segment == VibrationSegment)
			{
				UpdateVibrationRoom(width);
			}
			// Twice: the first measure of a segment never shown builds its parts (templates, list items), the second one
			// measures them as they will be.
			for (int pass = 0; pass < 2; pass++)
			{
				foreach (Layoutable part in segment.GetVisualDescendants().OfType<Layoutable>())
				{
					part.InvalidateMeasure();
				}
				segment.InvalidateMeasure();
				segment.Measure(new Size(width, double.PositiveInfinity));
			}
			tallest = Math.Max(tallest, segment.DesiredSize.Height);
			if (!shown)
			{
				segment.SetCurrentValue(IsVisibleProperty, false);
			}
		}
		tallest = Math.Ceiling(tallest);
		if (Math.Abs(SegmentHost.MinHeight - tallest) >= 1)
		{
			SegmentHost.MinHeight = tallest;
		}
	}

	// The trigger cards keep the room of their tallest state: four rows on both triggers (Weapon or Vibration), measured
	// with those rows shown for the measure only. The cards then show just their rows; the rest stays at the bottom, so
	// the footer under them never moves.
	private void UpdateCustomTriggerRoom(double hostWidth)
	{
		double width = hostWidth;
		List<Grid> rows = PanelCustomTrigger.GetLogicalDescendants().OfType<Grid>()
			.Where(g => g.Classes.Contains("resistance") || g.Classes.Contains("weapon") || g.Classes.Contains("vibration") || g.Classes.Contains("force")).ToList();
		Dictionary<Grid, bool> shown = rows.ToDictionary(r => r, r => r.IsVisible);
		double tallest = 0;
		PanelCustomTrigger.MinHeight = 0;
		foreach (string kind in new[] { "weapon", "vibration" })
		{
			foreach (Grid row in rows)
			{
				row.SetCurrentValue(IsVisibleProperty, row.Classes.Contains(kind) || row.Classes.Contains("force"));
			}
			for (int pass = 0; pass < 2; pass++)
			{
				foreach (Layoutable part in PanelCustomTrigger.GetVisualDescendants().OfType<Layoutable>())
				{
					part.InvalidateMeasure();
				}
				PanelCustomTrigger.InvalidateMeasure();
				PanelCustomTrigger.Measure(new Size(Math.Max(0, width), double.PositiveInfinity));
			}
			tallest = Math.Max(tallest, PanelCustomTrigger.DesiredSize.Height);
		}
		foreach (Grid row in rows)
		{
			row.SetCurrentValue(IsVisibleProperty, shown[row]);
		}
		PanelCustomTrigger.MinHeight = Math.Ceiling(tallest);
	}
}
