// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Reactive;
using Avalonia.VisualTree;

namespace Kopru.App.Views;

public partial class OverviewView : UserControl
{
	// The mixer's app list: six 30 px rows 4 px apart; more scroll inside it.
	public const double MixerListHeight = 6 * 30 + 5 * 4;

	// Under this height (layout units, after the UI scale) the page is short: see the view's shortSpace styles.
	public const double ShortHeight = 760;

	public OverviewView()
	{
		InitializeComponent();
		this.GetObservable(BoundsProperty).Subscribe(new AnonymousObserver<Rect>(b =>
		{
			SetShort(b.Height > 0 && b.Height < ShortHeight);
			SetLevelSizes();
		}));
		// Open, the mixer follows apps that start or stop playing; closed, it reads nothing.
		if (MixerButton.Flyout is { } flyout)
		{
			flyout.Opened += (_, _) =>
			{
				(DataContext as ViewModels.OverviewViewModel)?.Quick.Mixer.Watch(true);
				FitMixer();
			};
			flyout.Closed += (_, _) => (DataContext as ViewModels.OverviewViewModel)?.Quick.Mixer.Watch(false);
		}
	}

	// A short page: the styles cap the drawing and hide the chart's footer (also under a link notice); the Link
	// view's top gap (row 0) goes down to 3 and the one over the footer (row 4) away (row definitions take no styles). The gap over the chart stays 6, so the
	// scale's value keeps clear of the verdict word above it.
	private void SetShort(bool isShort)
	{
		if (Classes.Contains("shortSpace") == isShort)
		{
			return;
		}
		Classes.Set("shortSpace", isShort);
		// (The controllers' row 12 over the cards and 6 under the header instead of 16 and 12.)
		CardsGrid.RowSpacing = isShort ? 12 : 16;
		CardsGrid.Margin = new Thickness(0, isShort ? 6 : 12, 0, 0);
		RowDefinitions rows = LiveLink.RowDefinitions;
		rows[0].MinHeight = isShort ? 3 : 6;
		// (No footer line on a short page: no gap over it either, the chart ends on the live part's bottom.)
		rows[4].MinHeight = isShort ? 0 : 6;
		rows[4].Height = isShort ? new GridLength(0) : GridLength.Star;
	}

	// The Sound part's controls in screen pixels, also in a window scaled below 1 (960x640 is 0.85): the rows' icons 28, at
	// least 32 apart (34 at full size), the - / + steps 24, 8 from the rows to the pickers; the Link chart's plot at least 40
	// (its row adds the 6 px band for the scale's value).
	public const double LevelIcon = 28, LevelPitch = 34, LevelLeastPitch = 32, StepSize = 24, PickerGap = 8, LeastPlot = 40, ScaleBand = 6;

	private double _levelScale;

	private void SetLevelSizes()
	{
		double scale = TopLevel.GetTopLevel(this) is { } top ? Math.Min(1, UiScale.Factor(top.ClientSize.Width, top.ClientSize.Height)) : 1;
		if (scale == _levelScale)
		{
			return;
		}
		_levelScale = scale;
		double icon = Math.Ceiling(LevelIcon / scale), step = Math.Ceiling(StepSize / scale);
		double pitch = Math.Max(LevelPitch, Math.Ceiling(LevelLeastPitch / scale));
		foreach (RowDefinition row in LevelRows.RowDefinitions)
		{
			row.Height = new GridLength(icon);
		}
		LevelRows.RowSpacing = pitch - icon;
		foreach (Grid row in new[] { QuickVolumeRow, QuickControllerRow, QuickMicRow })
		{
			// (Scaled down, the columns 2 apart instead of 4 so the slider keeps its length.)
			row.ColumnSpacing = scale < 1 ? 2 : 4;
			foreach (Control c in row.Children)
			{
				if (c is RepeatButton)
				{
					c.Width = c.Height = step;
				}
				else if (c is Button)
				{
					c.Width = c.Height = icon;
				}
			}
		}
		SoundPickers.Margin = new Thickness(0, Math.Ceiling(PickerGap / scale), 0, 0);
		LiveLink.RowDefinitions[3].MinHeight = ScaleBand + Math.Ceiling(LeastPlot / scale);
	}

	// The mixer reaches from beside its button to the quick settings card's inner right edge, so none of the card's values
	// show past it (at least MixerMinWidth wide).
	public const double MixerMinWidth = 340;

	private void FitMixer()
	{
		if (MixerPanel.GetVisualAncestors().OfType<FlyoutPresenter>().FirstOrDefault() is not { } box)
		{
			return;
		}
		// The page and the flyout share the window's UI scale: the gap from the button's right edge to the card's inner right edge
		// in the window's units, back in layout units, less the flyout's offset and the presenter's padding and border.
		if (TopLevel.GetTopLevel(this) is not { } top
			|| MixerButton.TranslatePoint(new Point(MixerButton.Bounds.Width, 0), top) is not { } buttonRight
			|| MixerButton.TranslatePoint(default, top) is not { } buttonLeft
			|| QuickCard.TranslatePoint(new Point(QuickCard.Bounds.Width - QuickCard.Padding.Right, 0), top) is not { } innerRight
			|| MixerButton.Bounds.Width <= 0)
		{
			return;
		}
		double scale = (buttonRight.X - buttonLeft.X) / MixerButton.Bounds.Width;
		double offset = MixerButton.Flyout is PopupFlyoutBase f ? f.HorizontalOffset : 0;
		double chrome = box.Padding.Left + box.Padding.Right + box.BorderThickness.Left + box.BorderThickness.Right;
		MixerPanel.Width = Math.Max(MixerMinWidth, (innerRight.X - buttonRight.X) / scale - offset - chrome);
	}
}
