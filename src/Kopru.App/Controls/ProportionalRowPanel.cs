// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Kopru.App.Controls;

// Lays out a single horizontal row of items (such as the Settings tab strip) sized to their content instead of equal
// UniformGrid cells, while still filling the row width:
// - When all items fit on one line, leftover horizontal space is distributed equally across items so the row fills
//   edge to edge without empty track space.
// - When the single-line total exceeds the available width, items receive proportional widths and are re-measured so
//   wrapping labels flow onto a second line cleanly.
// The edges fall on device pixels (with display scaling a whole DIP is not a whole pixel), and an item that fits gets at
// least its natural width: rounding the edges to whole DIPs gave an item at 150 % a third of a pixel less than its label
// needs, and the label lost its last letters.
public sealed class ProportionalRowPanel : Panel
{
	private double[] _naturalWidths = [];

	protected override Size MeasureOverride(Size availableSize)
	{
		List<Control> visible = VisibleChildren();
		if (visible.Count == 0)
		{
			_naturalWidths = [];
			return default;
		}

		double[] natural = new double[visible.Count];
		double sum = 0;
		double maxHeight = 0;
		for (int i = 0; i < visible.Count; i++)
		{
			visible[i].Measure(new Size(double.PositiveInfinity, availableSize.Height));
			natural[i] = visible[i].DesiredSize.Width;
			sum += natural[i];
			if (visible[i].DesiredSize.Height > maxHeight)
			{
				maxHeight = visible[i].DesiredSize.Height;
			}
		}
		_naturalWidths = natural;

		if (double.IsInfinity(availableSize.Width) || sum <= availableSize.Width + 0.5)
		{
			return new Size(sum, maxHeight);
		}

		// Row does not fit on one line: allocate proportional widths and re-measure so labels wrap cleanly.
		double wrappedHeight = 0;
		double[] widths = ComputeWidths(natural, sum, availableSize.Width, LayoutHelper.GetLayoutScale(this));
		for (int i = 0; i < visible.Count; i++)
		{
			visible[i].Measure(new Size(widths[i], availableSize.Height));
			if (visible[i].DesiredSize.Height > wrappedHeight)
			{
				wrappedHeight = visible[i].DesiredSize.Height;
			}
		}
		return new Size(availableSize.Width, wrappedHeight);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		List<Control> visible = VisibleChildren();
		if (visible.Count == 0)
		{
			return finalSize;
		}

		double[] natural = _naturalWidths.Length == visible.Count
			? _naturalWidths
			: visible.Select(c => c.DesiredSize.Width).ToArray();
		double sum = natural.Sum();
		double[] widths = ComputeWidths(natural, sum, finalSize.Width, LayoutHelper.GetLayoutScale(this));

		double x = 0;
		for (int i = 0; i < visible.Count; i++)
		{
			visible[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
			x += widths[i];
		}
		return finalSize;
	}

	internal static double[] ComputeWidths(double[] natural, double sum, double targetWidth, double scale = 1)
	{
		int count = natural.Length;
		double[] widths = new double[count];
		if (count == 0)
		{
			return widths;
		}

		if (sum <= 0.001)
		{
			double even = targetWidth / count;
			Array.Fill(widths, even);
			return widths;
		}

		if (sum <= targetWidth + 0.5)
		{
			// In device pixels: every item its natural width rounded up, the pixels left over shared out evenly (the first
			// items get one more while some remain), the last item ending on the row's edge.
			double[] pixels = natural.Select(n => Math.Ceiling(n * scale - 1e-6)).ToArray();
			double left = Math.Max(0, Math.Floor(targetWidth * scale + 1e-6) - pixels.Sum());
			double each = Math.Floor(left / count);
			double rest = left - each * count;
			double used = 0;
			for (int i = 0; i < count; i++)
			{
				double px = pixels[i] + each + (i < rest ? 1 : 0);
				double nextEdge = i == count - 1 ? Math.Max(targetWidth, used + px / scale) : used + px / scale;
				widths[i] = Math.Max(0, nextEdge - used);
				used = nextEdge;
			}
			return widths;
		}

		double share = targetWidth / sum;
		double assigned = 0;
		double exactScaled = 0;
		for (int i = 0; i < count; i++)
		{
			exactScaled += natural[i] * share;
			double nextEdge = i == count - 1 ? targetWidth : Math.Round(exactScaled * scale) / scale;
			widths[i] = Math.Max(0, nextEdge - assigned);
			assigned = nextEdge;
		}
		return widths;
	}

	private List<Control> VisibleChildren() => Children.Where(c => c.IsVisible).ToList();
}
