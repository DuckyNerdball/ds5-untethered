// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace Kopru.App.Controls;

// Stacks its children top to bottom in equal heights with Spacing between them, filling the height it is given: the first
// starts on its top edge, the last ends on its bottom edge (the Overview's other controllers beside the selected one's
// card). The edges are whole DIPs and the last child takes what rounding leaves, so the stack never ends past the bottom
// (a UniformGrid with item margins rounded each cell up and ended a DIP low).
public sealed class FillStackPanel : Panel
{
	public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<FillStackPanel, double>(nameof(Spacing), 8);

	static FillStackPanel() => AffectsMeasure<FillStackPanel>(SpacingProperty);

	public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

	protected override Size MeasureOverride(Size availableSize)
	{
		List<Control> shown = [.. Children.Where(c => c.IsVisible)];
		if (shown.Count == 0)
		{
			return default;
		}
		double gaps = Spacing * (shown.Count - 1);
		double each = double.IsInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, (availableSize.Height - gaps) / shown.Count);
		double width = 0, height = 0;
		foreach (Control c in shown)
		{
			c.Measure(new Size(availableSize.Width, each));
			width = Math.Max(width, c.DesiredSize.Width);
			height = Math.Max(height, c.DesiredSize.Height);
		}
		return new Size(width, height * shown.Count + gaps);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		List<Control> shown = [.. Children.Where(c => c.IsVisible)];
		if (shown.Count == 0)
		{
			return finalSize;
		}
		double each = Math.Floor(Math.Max(0, (finalSize.Height - Spacing * (shown.Count - 1)) / shown.Count));
		double y = 0;
		for (int i = 0; i < shown.Count; i++)
		{
			double height = i == shown.Count - 1 ? Math.Max(0, finalSize.Height - y) : each;
			shown[i].Arrange(new Rect(0, y, finalSize.Width, height));
			y += height + Spacing;
		}
		return finalSize;
	}
}
