using System;
using System.Windows;
using System.Windows.Media;

namespace KeyStats.Views.Controls;

/// <summary>
/// Lightweight vector progress stroke that draws clockwise from top-center along either
/// a pill/capsule perimeter (used around taskbar capsules) or a circle (used on flyout cards).
/// </summary>
public sealed class BatteryRingProgress : FrameworkElement
{
    public static readonly DependencyProperty RatioProperty = DependencyProperty.Register(
        nameof(Ratio),
        typeof(double),
        typeof(BatteryRingProgress),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(BatteryRingProgress),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressBrushProperty = DependencyProperty.Register(
        nameof(ProgressBrush),
        typeof(Brush),
        typeof(BatteryRingProgress),
        new FrameworkPropertyMetadata(Brushes.LimeGreen, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(Brush),
        typeof(BatteryRingProgress),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsCapsuleProperty = DependencyProperty.Register(
        nameof(IsCapsule),
        typeof(bool),
        typeof(BatteryRingProgress),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public Brush ProgressBrush
    {
        get => (Brush)GetValue(ProgressBrushProperty);
        set => SetValue(ProgressBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public bool IsCapsule
    {
        get => (bool)GetValue(IsCapsuleProperty);
        set => SetValue(IsCapsuleProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        double t = Math.Max(0.5, StrokeThickness);
        if (w <= t + 1 || h <= t + 1) return;

        double clamped = Math.Max(0.0, Math.Min(1.0, double.IsNaN(Ratio) ? 0.0 : Ratio));
        double halfT = t * 0.5;
        double innerW = w - t;
        double innerH = h - t;

        if (IsCapsule)
        {
            RenderCapsule(dc, halfT, innerW, innerH, t, clamped);
        }
        else
        {
            RenderCircle(dc, w, h, t, clamped);
        }
    }

    private void RenderCircle(DrawingContext dc, double w, double h, double t, double ratio)
    {
        double radius = Math.Min(w, h) * 0.5 - t * 0.5;
        if (radius <= 0.5) return;

        var center = new Point(w * 0.5, h * 0.5);

        if (TrackBrush != null && TrackBrush != Brushes.Transparent)
        {
            var trackPen = new Pen(TrackBrush, t);
            trackPen.Freeze();
            dc.DrawEllipse(null, trackPen, center, radius, radius);
        }

        if (ratio <= 0.001 || ProgressBrush == null) return;

        var progPen = new Pen(ProgressBrush, t)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        progPen.Freeze();

        if (ratio >= 0.999)
        {
            dc.DrawEllipse(null, progPen, center, radius, radius);
            return;
        }

        double angleRad = ratio * Math.PI * 2.0;
        var startPt = new Point(center.X, center.Y - radius);
        var endPt = new Point(
            center.X + radius * Math.Sin(angleRad),
            center.Y - radius * Math.Cos(angleRad));

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPt,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: ratio > 0.5,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, progPen, geo);
    }

    private void RenderCapsule(DrawingContext dc, double halfT, double innerW, double innerH, double t, double ratio)
    {
        double r = Math.Min(innerW, innerH) * 0.5;
        if (r <= 0.5) return;

        var fullRect = new Rect(halfT, halfT, innerW, innerH);
        if (TrackBrush != null && TrackBrush != Brushes.Transparent)
        {
            var trackPen = new Pen(TrackBrush, t);
            trackPen.Freeze();
            dc.DrawRoundedRectangle(null, trackPen, fullRect, r, r);
        }

        if (ratio <= 0.001 || ProgressBrush == null) return;

        var progPen = new Pen(ProgressBrush, t)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        progPen.Freeze();

        if (ratio >= 0.999)
        {
            dc.DrawRoundedRectangle(null, progPen, fullRect, r, r);
            return;
        }

        // Build full clockwise stadium path starting at top-center, then draw the first ratio*perimeter via dash.
        double straight = Math.Max(0.0, innerW - 2.0 * r);
        double perimeter = 2.0 * straight + 2.0 * Math.PI * r;
        double dashLenInPenUnits = (perimeter * ratio) / t;
        double gapLenInPenUnits = (perimeter * 2.0) / t;

        var dashedPen = new Pen(ProgressBrush, t)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            DashCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
            DashStyle = new DashStyle(new[] { dashLenInPenUnits, gapLenInPenUnits }, 0.0)
        };
        dashedPen.Freeze();

        double left = halfT;
        double top = halfT;
        double right = halfT + innerW;
        double bottom = halfT + innerH;
        double midX = (left + right) * 0.5;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(midX, top), isFilled: false, isClosed: false);
            // Top-right straight half
            ctx.LineTo(new Point(right - r, top), isStroked: true, isSmoothJoin: true);
            // Right semicircle
            ctx.ArcTo(
                new Point(right - r, bottom),
                new Size(r, r),
                0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
            // Bottom straight
            ctx.LineTo(new Point(left + r, bottom), isStroked: true, isSmoothJoin: true);
            // Left semicircle
            ctx.ArcTo(
                new Point(left + r, top),
                new Size(r, r),
                0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
            // Top-left straight half back to top-center
            ctx.LineTo(new Point(midX, top), isStroked: true, isSmoothJoin: true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, dashedPen, geo);
    }
}
