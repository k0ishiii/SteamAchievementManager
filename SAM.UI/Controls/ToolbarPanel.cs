/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace SAM.UI.Controls
{
    /// <summary>
    /// Lays a toolbar's groups out on one line while they fit, and moves whole groups onto
    /// further lines when they do not, so no control is ever cut off.
    /// </summary>
    /// <remarks>
    /// <para>The toolbars were single grid rows. When a window was narrower than the row, its
    /// star columns ran out of room: the search box shrank below its minimum width and then
    /// vanished, and the groups at the end slid past the window's edge.</para>
    /// <para>Children keep their order. A line breaks before the first child that no longer
    /// fits; a child wider than the whole panel gets a line of its own.</para>
    /// <para>A child marked <see cref="FillsProperty"/>, a search box, never gets less than its
    /// <c>MinWidth</c>. The spare width of its line is shared the way a grid shares it between
    /// star columns: equally between each filling child and, when the line has an end group, the
    /// gap before that group, with a filling child stopping at its <c>MaxWidth</c>. So wherever
    /// the old rows had room, the layout is the one they drew.</para>
    /// <para>A child marked <see cref="AlignsToEndProperty"/> starts its line's end group: it and
    /// every child after it on that line sit against the far edge. Mark each group that belongs
    /// at the end, so a group that wraps onto a line of its own stays at that edge too.</para>
    /// </remarks>
    public class ToolbarPanel : Panel
    {
        private const double _Tolerance = 0.5;

        public static readonly DependencyProperty LineSpacingProperty = DependencyProperty.Register(
            nameof(LineSpacing),
            typeof(double),
            typeof(ToolbarPanel),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty FillsProperty = DependencyProperty.RegisterAttached(
            "Fills",
            typeof(bool),
            typeof(ToolbarPanel),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

        /// <remarks>
        /// Affects the parent's measure, not only its arrange: the end group takes a share of the
        /// spare width, and so decides the width a filling child is measured at.
        /// </remarks>
        public static readonly DependencyProperty AlignsToEndProperty = DependencyProperty.RegisterAttached(
            "AlignsToEnd",
            typeof(bool),
            typeof(ToolbarPanel),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

        /// <summary>The vertical space between two lines.</summary>
        public double LineSpacing
        {
            get => (double)this.GetValue(LineSpacingProperty);
            set => this.SetValue(LineSpacingProperty, value);
        }

        public static bool GetFills(UIElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(FillsProperty);
        }

        public static void SetFills(UIElement element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(FillsProperty, value);
        }

        public static bool GetAlignsToEnd(UIElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(AlignsToEndProperty);
        }

        public static void SetAlignsToEnd(UIElement element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(AlignsToEndProperty, value);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var children = this.VisibleChildren();
            foreach (var child in children)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            }

            var lines = BreakLines(children, availableSize.Width);
            var width = 0.0;
            var height = 0.0;
            foreach (var line in lines)
            {
                var widths = SlotWidths(line, availableSize.Width);

                // A filling child is measured again at the width it will be arranged at. Measured
                // without a limit, a search box holding a long text asks for all of it, and an
                // element arranged in less room than it asked for is cut off rather than shrunk.
                for (var i = 0; i < line.Count; i++)
                {
                    if (IsFilling(line[i]) == true)
                    {
                        line[i].Measure(new Size(widths[i], availableSize.Height));
                    }
                }

                width = Math.Max(width, Sum(widths, 0, widths.Length));
                height += LineHeight(line);
            }
            height += Math.Max(0, lines.Count - 1) * this.LineSpacing;

            // A toolbar spans the width it is given, so it is arranged at the width it was
            // measured at and a filling child is never arranged narrower than it was measured.
            if (double.IsInfinity(availableSize.Width) == false)
            {
                width = Math.Max(width, availableSize.Width);
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var children = this.VisibleChildren();
            var y = 0.0;
            foreach (var line in BreakLines(children, finalSize.Width))
            {
                var widths = SlotWidths(line, finalSize.Width);
                var height = LineHeight(line);
                var endStart = EndGroupStart(line);

                var x = 0.0;
                for (var i = 0; i < endStart; i++)
                {
                    line[i].Arrange(new Rect(x, y, widths[i], height));
                    x += widths[i];
                }

                x = Math.Max(x, finalSize.Width - Sum(widths, endStart, line.Count - endStart));
                for (var i = endStart; i < line.Count; i++)
                {
                    line[i].Arrange(new Rect(x, y, widths[i], height));
                    x += widths[i];
                }

                y += height + this.LineSpacing;
            }
            return finalSize;
        }

        /// <summary>The children that take part in the layout; collapsed ones take no room.</summary>
        private List<UIElement> VisibleChildren()
        {
            var children = new List<UIElement>(this.InternalChildren.Count);
            foreach (UIElement child in this.InternalChildren)
            {
                if (child != null && child.Visibility != Visibility.Collapsed)
                {
                    children.Add(child);
                }
            }
            return children;
        }

        private static bool IsFilling(UIElement child)
        {
            return GetFills(child) == true && child is FrameworkElement;
        }

        private static double Margins(FrameworkElement element)
        {
            return element.Margin.Left + element.Margin.Right;
        }

        /// <summary>The least width a child can be given whole.</summary>
        private static double Basis(UIElement child)
        {
            return IsFilling(child) == true && child is FrameworkElement element
                ? element.MinWidth + Margins(element)
                : child.DesiredSize.Width;
        }

        private static List<List<UIElement>> BreakLines(List<UIElement> children, double width)
        {
            var lines = new List<List<UIElement>>();
            var line = new List<UIElement>();
            var used = 0.0;
            foreach (var child in children)
            {
                var basis = Basis(child);
                if (line.Count > 0 && used + basis > width + _Tolerance)
                {
                    lines.Add(line);
                    line = new List<UIElement>();
                    used = 0.0;
                }
                line.Add(child);
                used += basis;
            }
            if (line.Count > 0)
            {
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>The index of the first child of the line's end group, or its count if none.</summary>
        private static int EndGroupStart(List<UIElement> line)
        {
            for (var i = 0; i < line.Count; i++)
            {
                if (GetAlignsToEnd(line[i]) == true)
                {
                    return i;
                }
            }
            return line.Count;
        }

        /// <summary>The width each child of the line is arranged in, margins included.</summary>
        private static double[] SlotWidths(List<UIElement> line, double width)
        {
            var widths = new double[line.Count];
            var fixedWidth = 0.0;
            var fillers = 0;
            for (var i = 0; i < line.Count; i++)
            {
                if (IsFilling(line[i]) == true)
                {
                    fillers++;
                }
                else
                {
                    widths[i] = line[i].DesiredSize.Width;
                    fixedWidth += widths[i];
                }
            }
            if (fillers == 0)
            {
                return widths;
            }

            var shares = fillers + (EndGroupStart(line) < line.Count ? 1 : 0);
            for (var i = 0; i < line.Count; i++)
            {
                if (IsFilling(line[i]) == false)
                {
                    continue;
                }
                var element = (FrameworkElement)line[i];
                var least = element.MinWidth + Margins(element);
                var most = element.MaxWidth + Margins(element);

                // Measured without a limit there is no spare width to share, only the minimum.
                var share = double.IsInfinity(width) == true ? least : (width - fixedWidth) / shares;
                widths[i] = Math.Max(least, Math.Min(most, share));
            }
            return widths;
        }

        private static double LineHeight(List<UIElement> line)
        {
            var height = 0.0;
            foreach (var child in line)
            {
                height = Math.Max(height, child.DesiredSize.Height);
            }
            return height;
        }

        private static double Sum(double[] values, int start, int count)
        {
            var sum = 0.0;
            for (var i = start; i < start + count; i++)
            {
                sum += values[i];
            }
            return sum;
        }
    }
}
