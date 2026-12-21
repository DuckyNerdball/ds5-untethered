// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;

namespace Kopru.App.Controls;

// Fades the bottom edge of a scrolling list while more of it is below, so a row cut by the list's end reads as "there is
// more" rather than as a broken layout. The fade is an opacity mask on the list's content (not a gradient painted over it:
// the cards are translucent), so the scroll bar beside it stays whole; at the end of the list the mask goes away.
public static class ScrollFade
{
	// Height of the fade, in pixels.
	public const double FadeHeight = 28;

	public static readonly AttachedProperty<bool> BottomProperty =
		AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("Bottom", typeof(ScrollFade));

	static ScrollFade()
	{
		BottomProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
		{
			viewer.PropertyChanged -= OnViewerPropertyChanged;
			viewer.TemplateApplied -= OnTemplateApplied;
			if (e.NewValue is true)
			{
				viewer.PropertyChanged += OnViewerPropertyChanged;
				viewer.TemplateApplied += OnTemplateApplied;
			}
			Update(viewer);
		});
	}

	public static bool GetBottom(ScrollViewer viewer) => viewer.GetValue(BottomProperty);

	public static void SetBottom(ScrollViewer viewer, bool value) => viewer.SetValue(BottomProperty, value);

	// More content below the visible part (half a pixel of rounding is not "more").
	public static bool HasMoreBelow(ScrollViewer viewer) => viewer.Offset.Y + viewer.Viewport.Height < viewer.Extent.Height - 0.5;

	private static void OnTemplateApplied(object? sender, Avalonia.Controls.Primitives.TemplateAppliedEventArgs e)
	{
		if (sender is ScrollViewer viewer)
		{
			Update(viewer);
		}
	}

	private static void OnViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (sender is ScrollViewer viewer && (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ExtentProperty
			|| e.Property == ScrollViewer.ViewportProperty || e.Property == Visual.BoundsProperty))
		{
			Update(viewer);
		}
	}

	private static void Update(ScrollViewer viewer)
	{
		Visual target = viewer.Presenter as ScrollContentPresenter ?? (Visual)viewer;
		double height = target.Bounds.Height;
		if (!GetBottom(viewer) || height <= FadeHeight || !HasMoreBelow(viewer))
		{
			target.OpacityMask = null;
			return;
		}
		double start = 1 - FadeHeight / height;
		target.OpacityMask = new LinearGradientBrush
		{
			StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
			EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
			GradientStops =
			{
				new GradientStop(Colors.Black, 0),
				new GradientStop(Colors.Black, start),
				new GradientStop(Colors.Transparent, 1),
			},
		};
	}
}
