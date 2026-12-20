using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyStats.Helpers;
using KeyStats.Services;
using KeyStats.ViewModels;

namespace KeyStats.Views.Controls;

public partial class StatsChartControl : System.Windows.Controls.UserControl
{
    private const double YAxisLabelFontSize = 10;
    private const double YAxisLabelGap = 4;
    private const double HoverYAxisLabelGap = 2;
    private const double HoverYAxisLabelPadding = 2;

    public static readonly DependencyProperty ChartDataProperty =
        DependencyProperty.Register(nameof(ChartData), typeof(IEnumerable), typeof(StatsChartControl),
            new PropertyMetadata(null, OnChartDataChanged));

    public static readonly DependencyProperty ChartStyleProperty =
        DependencyProperty.Register(nameof(ChartStyle), typeof(int), typeof(StatsChartControl),
            new PropertyMetadata(0, OnPropertyChanged));

    public static readonly DependencyProperty SelectedMetricIndexProperty =
        DependencyProperty.Register(nameof(SelectedMetricIndex), typeof(int), typeof(StatsChartControl),
            new PropertyMetadata(0, OnPropertyChanged));

    public IEnumerable? ChartData
    {
        get => (IEnumerable?)GetValue(ChartDataProperty);
        set => SetValue(ChartDataProperty, value);
    }

    public int ChartStyle
    {
        get => (int)GetValue(ChartStyleProperty);
        set => SetValue(ChartStyleProperty, value);
    }

    public int SelectedMetricIndex
    {
        get => (int)GetValue(SelectedMetricIndexProperty);
        set => SetValue(SelectedMetricIndexProperty, value);
    }

    private SolidColorBrush _lineBrush = new(Color.FromRgb(0, 120, 212));
    private SolidColorBrush _fillBrush = new(Color.FromArgb(50, 0, 120, 212));
    private SolidColorBrush _gridBrush = new(Color.FromArgb(60, 128, 128, 128));
    private SolidColorBrush _axisBrush = new(Color.FromArgb(100, 128, 128, 128));
    private SolidColorBrush _textBrush = new(SystemColors.GrayTextColor);
    private SolidColorBrush _highlightBrush = new(Color.FromRgb(255, 100, 50));

    // Stores data point positions for mouse hover hit-testing
    private List<PointData> _dataPoints = new();

    // Hover labels (wrapped in Border to occlude the static axis labels)
    private Border? _hoverYContainer;
    private Border? _hoverXContainer;
    private SolidColorBrush _hoverBgBrush = new(Color.FromArgb(230, 248, 248, 248));
    private readonly List<UIElement> _hoverMarkerElements = new();

    // Plot area parameters (used for hover hit-testing)
    private double _plotLeft;
    private double _plotTop;
    private double _plotWidth;
    private double _plotHeight;

    public StatsChartControl()
    {
        InitializeComponent();
        UpdateBrushesFromTheme();
        SizeChanged += OnSizeChanged;

        // Wire up mouse move handlers for hover detection
        ChartCanvas.MouseMove += OnCanvasMouseMove;
        ChartCanvas.MouseLeave += OnCanvasMouseLeave;

        ThemeManager.Instance.ThemeChanged += OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        UpdateBrushesFromTheme();
        DrawChart();
    }

    private void UpdateBrushesFromTheme()
    {
        var isDark = ThemeManager.Instance.IsDarkTheme;

        var res = Application.Current?.Resources;
        if (res?["ChartLineBrush"] is SolidColorBrush chartLine)
            _lineBrush = chartLine;

        _fillBrush = isDark
            ? new SolidColorBrush(Color.FromArgb(50, 0, 120, 212))
            : new SolidColorBrush(Color.FromArgb(50, 0, 120, 212));

        _gridBrush = isDark
            ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(60, 128, 128, 128));

        _axisBrush = isDark
            ? new SolidColorBrush(Color.FromArgb(60, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(100, 128, 128, 128));

        _textBrush = isDark
            ? new SolidColorBrush(Color.FromRgb(170, 170, 170))
            : new SolidColorBrush(SystemColors.GrayTextColor);

        _highlightBrush = new SolidColorBrush(Color.FromRgb(255, 100, 50));

        _hoverBgBrush = isDark
            ? new SolidColorBrush(Color.FromArgb(230, 45, 45, 45))
            : new SolidColorBrush(Color.FromArgb(230, 248, 248, 248));
    }

    private static void OnChartDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatsChartControl control)
        {
            // Unsubscribe from the old collection's change events
            if (e.OldValue is INotifyCollectionChanged oldCollection)
            {
                oldCollection.CollectionChanged -= control.OnChartDataCollectionChanged;
            }

            // Subscribe to the new collection's change events
            if (e.NewValue is INotifyCollectionChanged newCollection)
            {
                newCollection.CollectionChanged += control.OnChartDataCollectionChanged;
            }

            control.DrawChart();
        }
    }

    private void OnChartDataCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Redraw the chart when the underlying collection changes
        DrawChart();
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatsChartControl control)
        {
            control.DrawChart();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawChart();
    }

    private void DrawChart()
    {
        ChartCanvas.Children.Clear();
        _dataPoints.Clear();
        _hoverMarkerElements.Clear();
        _hoverYContainer = null;
        _hoverXContainer = null;

        var data = ChartData?.Cast<ChartDataPoint>().ToList();
        if (data == null || data.Count == 0)
        {
            DrawEmptyState();
            return;
        }

        var width = ChartCanvas.ActualWidth;
        var height = ChartCanvas.ActualHeight;

        if (width <= 0 || height <= 0) return;

        var maxValue = data.Max(d => d.Value);
        if (maxValue <= 0) maxValue = 1;

        var yAxisValues = new[] { 0.0, maxValue / 2, maxValue };
        var leftPadding = MeasureLeftPadding(yAxisValues, data);

        const double rightPadding = 10;
        const double topPadding = 10;
        const double bottomPadding = 20;

        _plotLeft = leftPadding;
        _plotTop = topPadding;
        _plotWidth = width - leftPadding - rightPadding;
        _plotHeight = height - topPadding - bottomPadding;

        if (_plotWidth <= 0 || _plotHeight <= 0) return;

        // Draw grid
        DrawGrid(_plotLeft, _plotTop, _plotWidth, _plotHeight);

        // Draw axes
        DrawAxes(_plotLeft, _plotTop, _plotWidth, _plotHeight);

        // Draw axis labels
        DrawAxisLabels(_plotLeft, _plotTop, _plotWidth, _plotHeight, yAxisValues, data);

        // Draw chart
        if (ChartStyle == 0)
        {
            DrawLineChart(data, _plotLeft, _plotTop, _plotWidth, _plotHeight, maxValue);
        }
        else
        {
            DrawBarChart(data, _plotLeft, _plotTop, _plotWidth, _plotHeight, maxValue);
        }
    }

    private void DrawEmptyState()
    {
        var text = new TextBlock
        {
            Text = "No data available",
            Foreground = _textBrush,
            FontSize = 12
        };
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(text, (ChartCanvas.ActualWidth - text.DesiredSize.Width) / 2);
        Canvas.SetTop(text, (ChartCanvas.ActualHeight - text.DesiredSize.Height) / 2);
        ChartCanvas.Children.Add(text);
    }

    private void DrawGrid(double left, double top, double width, double height)
    {
        for (int i = 1; i <= 3; i++)
        {
            var y = top + height - (height * i / 4);
            var line = new Line
            {
                X1 = left,
                Y1 = y,
                X2 = left + width,
                Y2 = y,
                Stroke = _gridBrush,
                StrokeThickness = 1
            };
            ChartCanvas.Children.Add(line);
        }
    }

    private void DrawAxes(double left, double top, double width, double height)
    {
        // Y axis
        var yAxis = new Line
        {
            X1 = left,
            Y1 = top,
            X2 = left,
            Y2 = top + height,
            Stroke = _axisBrush,
            StrokeThickness = 1
        };
        ChartCanvas.Children.Add(yAxis);

        // X axis
        var xAxis = new Line
        {
            X1 = left,
            Y1 = top + height,
            X2 = left + width,
            Y2 = top + height,
            Stroke = _axisBrush,
            StrokeThickness = 1
        };
        ChartCanvas.Children.Add(xAxis);
    }

    private double MeasureLeftPadding(double[] yAxisValues, List<ChartDataPoint> data)
    {
        // Measure on the canvas so the probe inherits the rendered text settings and DPI.
        var label = CreateLabel(string.Empty, _textBrush, YAxisLabelFontSize);
        ChartCanvas.Children.Add(label);
        var availableSize = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double requiredWidth = 0;

        foreach (var value in yAxisValues)
        {
            label.Text = FormatValue(value);
            label.Measure(availableSize);
            requiredWidth = Math.Max(requiredWidth, label.DesiredSize.Width + YAxisLabelGap);
        }

        // A smaller value can have a wider label when formatting switches units.
        label.FontWeight = FontWeights.Bold;
        foreach (var point in data)
        {
            label.Text = FormatValue(point.Value);
            label.Measure(availableSize);
            requiredWidth = Math.Max(requiredWidth,
                label.DesiredSize.Width + 2 * HoverYAxisLabelPadding + HoverYAxisLabelGap);
        }

        ChartCanvas.Children.Remove(label);
        return Math.Max(36, requiredWidth + 4);
    }

    private void DrawAxisLabels(double left, double top, double width, double height, double[] yAxisValues, List<ChartDataPoint> data)
    {
        // Y-axis labels
        for (int i = 0; i < yAxisValues.Length; i++)
        {
            var y = top + height - (height * i / 2);
            var label = CreateLabel(FormatValue(yAxisValues[i]), _textBrush, YAxisLabelFontSize);
            ChartCanvas.Children.Add(label);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, left - label.DesiredSize.Width - YAxisLabelGap);
            Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
        }

        // X-axis labels
        if (data.Count <= 1) return;

        var step = data.Count <= 7 ? 2 : Math.Max(1, data.Count / 5);
        for (int i = 0; i < data.Count; i += step)
        {
            var x = ChartStyle == 0
                ? left + (width * i / (data.Count - 1))
                : left + (width * (i + 0.5) / data.Count);

            var text = data[i].Date.ToString("M/d");
            var label = CreateLabel(text, _textBrush, 10);
            ChartCanvas.Children.Add(label);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var labelLeft = Math.Max(0, Math.Min(
                x - label.DesiredSize.Width / 2,
                ChartCanvas.ActualWidth - label.DesiredSize.Width));
            Canvas.SetLeft(label, labelLeft);
            Canvas.SetTop(label, top + height + 4);
        }

        // Always show last label
        if (data.Count > 1)
        {
            var lastIndex = data.Count - 1;
            if (lastIndex % step != 0)
            {
                var x = ChartStyle == 0
                    ? left + width
                    : left + (width * (lastIndex + 0.5) / data.Count);

                var text = data[lastIndex].Date.ToString("M/d");
                var label = CreateLabel(text, _textBrush, 10);
                ChartCanvas.Children.Add(label);
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var labelLeft = Math.Max(0, Math.Min(
                    x - label.DesiredSize.Width / 2,
                    ChartCanvas.ActualWidth - label.DesiredSize.Width));
                Canvas.SetLeft(label, labelLeft);
                Canvas.SetTop(label, top + height + 4);
            }
        }
    }

    private void DrawLineChart(
        List<ChartDataPoint> data,
        double left,
        double top,
        double width,
        double height,
        double maxValue)
    {
        if (data.Count == 0) return;

        const double strokeThickness = 2;
        const double dotRadius = 2.5;
        var points = new PointCollection();
        var pointList = new List<Point>();

        for (int i = 0; i < data.Count; i++)
        {
            var x = data.Count == 1
                ? left + width / 2
                : left + (width * i / (data.Count - 1));
            var y = top + height - (height * data[i].Value / maxValue);
            var point = new Point(x, y);
            points.Add(point);
            pointList.Add(point);

            // Record the data point for later hover hit-testing
            _dataPoints.Add(new PointData
            {
                DataPoint = data[i],
                Position = point,
                Index = i
            });
        }

        // Draw line
        var polyline = new Polyline
        {
            Points = points,
            Stroke = _lineBrush,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round
        };
        ChartCanvas.Children.Add(polyline);

        // Draw dots
        foreach (var point in pointList)
        {
            var dot = new Ellipse
            {
                Width = dotRadius * 2,
                Height = dotRadius * 2,
                Fill = _lineBrush
            };
            Canvas.SetLeft(dot, point.X - dotRadius);
            Canvas.SetTop(dot, point.Y - dotRadius);
            ChartCanvas.Children.Add(dot);
        }
    }

    private void DrawBarChart(
        List<ChartDataPoint> data,
        double left,
        double top,
        double width,
        double height,
        double maxValue)
    {
        var stepX = width / data.Count;
        var barWidth = Math.Min(width * 0.6 / data.Count, 22);

        for (int i = 0; i < data.Count; i++)
        {
            var barHeight = height * data[i].Value / maxValue;
            var x = left + (i * stepX) + (stepX - barWidth) / 2;
            var y = top + height - barHeight;

            var bar = new Rectangle
            {
                Width = barWidth,
                Height = Math.Max(0, barHeight),
                Fill = _lineBrush,
                RadiusX = 2,
                RadiusY = 2
            };
            Canvas.SetLeft(bar, x);
            Canvas.SetTop(bar, y);
            ChartCanvas.Children.Add(bar);

            // Record the data point at the bar center for hover hit-testing
            var centerX = x + barWidth / 2;
            var centerY = y;
            _dataPoints.Add(new PointData
            {
                DataPoint = data[i],
                Position = new Point(centerX, centerY),
                Index = i
            });
        }
    }

    private TextBlock CreateLabel(string text, System.Windows.Media.Brush foreground, double fontSize)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = foreground,
            FontSize = fontSize
        };
    }

    private string FormatValue(double value)
    {
        // Pick the formatter that matches the currently selected metric
        var metric = SelectedMetricIndex switch
        {
            0 => StatsManager.HistoryMetric.Clicks,
            1 => StatsManager.HistoryMetric.KeyPresses,
            2 => StatsManager.HistoryMetric.MouseDistance,
            3 => StatsManager.HistoryMetric.ScrollDistance,
            _ => StatsManager.HistoryMetric.Clicks
        };

        return StatsManager.Instance.FormatHistoryValue(metric, value);
    }

    private void OnCanvasMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var position = e.GetPosition(ChartCanvas);

        // Only hit-test inside the actual plot area
        if (position.X < _plotLeft || position.X > _plotLeft + _plotWidth ||
            position.Y < _plotTop || position.Y > _plotTop + _plotHeight)
        {
            HideHoverLabels();
            return;
        }

        // Find the nearest data point by X distance only (any Y inside the plot area triggers hover)
        PointData? closestPoint = null;
        double minDistanceX = double.MaxValue;

        foreach (var pointData in _dataPoints)
        {
            double distanceX = Math.Abs(pointData.Position.X - position.X);
            if (distanceX < minDistanceX)
            {
                minDistanceX = distanceX;
                closestPoint = pointData;
            }
        }

        if (closestPoint != null)
        {
            ChartCanvas.Cursor = System.Windows.Input.Cursors.Hand;
            ShowHoverLabels(closestPoint);
        }
        else
        {
            ChartCanvas.Cursor = System.Windows.Input.Cursors.Arrow;
            HideHoverLabels();
        }
    }

    private void OnCanvasMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ChartCanvas.Cursor = System.Windows.Input.Cursors.Arrow;
        HideHoverLabels();
    }

    private void ShowHoverLabels(PointData pointData)
    {
        var plotBottom = _plotTop + _plotHeight;

        // Remove the previous hover labels
        if (_hoverYContainer != null)
            ChartCanvas.Children.Remove(_hoverYContainer);
        if (_hoverXContainer != null)
            ChartCanvas.Children.Remove(_hoverXContainer);
        RemoveHoverMarkers();
        DrawHoverMarkers(pointData);

        // Build the Y-axis hover label (value) with a background that covers the static label
        var yLabel = CreateLabel(FormatValue(pointData.DataPoint.Value), _highlightBrush, YAxisLabelFontSize);
        yLabel.FontWeight = FontWeights.Bold;
        _hoverYContainer = new Border
        {
            Background = _hoverBgBrush,
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(HoverYAxisLabelPadding, 0, HoverYAxisLabelPadding, 0),
            Child = yLabel
        };
        ChartCanvas.Children.Add(_hoverYContainer);
        _hoverYContainer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_hoverYContainer, _plotLeft - _hoverYContainer.DesiredSize.Width - HoverYAxisLabelGap);
        Canvas.SetTop(_hoverYContainer, pointData.Position.Y - _hoverYContainer.DesiredSize.Height / 2);

        // Build the X-axis hover label (date) with a background that covers the static label
        var xLabel = CreateLabel(pointData.DataPoint.Date.ToString("M/d"), _highlightBrush, 10);
        xLabel.FontWeight = FontWeights.Bold;
        _hoverXContainer = new Border
        {
            Background = _hoverBgBrush,
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(2, 0, 2, 0),
            Child = xLabel
        };
        ChartCanvas.Children.Add(_hoverXContainer);
        _hoverXContainer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var hoverXLeft = Math.Max(0, Math.Min(
            pointData.Position.X - _hoverXContainer.DesiredSize.Width / 2,
            ChartCanvas.ActualWidth - _hoverXContainer.DesiredSize.Width));
        Canvas.SetLeft(_hoverXContainer, hoverXLeft);
        Canvas.SetTop(_hoverXContainer, plotBottom + 2);
    }

    private void HideHoverLabels()
    {
        if (_hoverYContainer != null)
        {
            ChartCanvas.Children.Remove(_hoverYContainer);
            _hoverYContainer = null;
        }
        if (_hoverXContainer != null)
        {
            ChartCanvas.Children.Remove(_hoverXContainer);
            _hoverXContainer = null;
        }
        RemoveHoverMarkers();
    }

    private void DrawHoverMarkers(PointData pointData)
    {
        var x = pointData.Position.X;
        var y = pointData.Position.Y;

        var verticalLine = new Line
        {
            X1 = x,
            Y1 = _plotTop,
            X2 = x,
            Y2 = _plotTop + _plotHeight,
            Stroke = new SolidColorBrush(Color.FromArgb(55, _lineBrush.Color.R, _lineBrush.Color.G, _lineBrush.Color.B)),
            StrokeThickness = 1
        };
        var horizontalLine = new Line
        {
            X1 = _plotLeft,
            Y1 = y,
            X2 = _plotLeft + _plotWidth,
            Y2 = y,
            Stroke = new SolidColorBrush(Color.FromArgb(55, _lineBrush.Color.R, _lineBrush.Color.G, _lineBrush.Color.B)),
            StrokeThickness = 1
        };
        AddHoverMarker(verticalLine);
        AddHoverMarker(horizontalLine);

        AddHoverDot(x, y, _lineBrush, 5, 2);
    }

    private void AddHoverDot(double x, double y, System.Windows.Media.Brush fill, double radius, double strokeThickness)
    {
        var dot = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Fill = fill,
            Stroke = strokeThickness > 0 ? Brushes.White : null,
            StrokeThickness = strokeThickness
        };
        Canvas.SetLeft(dot, x - radius);
        Canvas.SetTop(dot, y - radius);
        AddHoverMarker(dot);
    }

    private void AddHoverMarker(UIElement element)
    {
        ChartCanvas.Children.Add(element);
        _hoverMarkerElements.Add(element);
    }

    private void RemoveHoverMarkers()
    {
        foreach (var element in _hoverMarkerElements)
        {
            ChartCanvas.Children.Remove(element);
        }
        _hoverMarkerElements.Clear();
    }

    private class PointData
    {
        public ChartDataPoint DataPoint { get; set; } = null!;
        public Point Position { get; set; }
        public int Index { get; set; }
    }
}
