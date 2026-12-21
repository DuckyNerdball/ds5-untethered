// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace Kopru.App.Controls;

// Two children side by side in halves with Spacing between them, as tall as the taller one: the left half is a whole DIP
// rounded down and the right one takes the rest, so the right edge is the panel's own (a Grid of two star columns rounded
// both halves of an odd width up and its right card ended a DIP past the edge above it).
public sealed class TwoColumnPanel : Panel
{
	public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<TwoColumnPanel, double>(nameof(Spacing), 12);

	static TwoColumnPanel() => AffectsMeasure<TwoColumnPanel>(SpacingProperty);

	public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

	private (double Left, double Right) Halves(double width)
	{
		double left = Math.Floor(Math.Max(0, width - Spacing) / 2);
		return (left, Math.Max(0, width - Spacing - left));
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		(double left, double right) = double.IsInfinity(availableSize.Width) ? (double.PositiveInfinity, double.PositiveInfinity) : Halves(availableSize.Width);
		double height = 0, width = 0;
		for (int i = 0; i < Children.Count && i < 2; i++)
		{
			Children[i].Measure(new Size(i == 0 ? left : right, availableSize.Height));
			height = Math.Max(height, Children[i].DesiredSize.Height);
			width += Children[i].DesiredSize.Width;
		}
		return new Size(double.IsInfinity(availableSize.Width) ? width + Spacing : availableSize.Width, height);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		(double left, double right) = Halves(finalSize.Width);
		if (Children.Count > 0)
		{
			Children[0].Arrange(new Rect(0, 0, left, finalSize.Height));
		}
		if (Children.Count > 1)
		{
			Children[1].Arrange(new Rect(left + Spacing, 0, right, finalSize.Height));
		}
		return finalSize;
	}
}
