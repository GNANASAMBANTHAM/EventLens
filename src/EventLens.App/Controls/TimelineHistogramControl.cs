using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EventLens.Core.Models;

namespace EventLens.App.Controls;

public sealed class TimelineHistogramControl : FrameworkElement
{
    public static readonly DependencyProperty BucketsProperty =
        DependencyProperty.Register(
            nameof(Buckets),
            typeof(IReadOnlyList<TimelineBucket>),
            typeof(TimelineHistogramControl),
            new FrameworkPropertyMetadata(Array.Empty<TimelineBucket>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<TimelineBucket> Buckets
    {
        get => (IReadOnlyList<TimelineBucket>)GetValue(BucketsProperty);
        set => SetValue(BucketsProperty, value);
    }

    public event Action<DateTime, DateTime>? RangeSelected;

    private int _hoverIndex = -1;
    private bool _isDragging;
    private int _dragStartIndex = -1;
    private int _dragEndIndex = -1;
    private ToolTip? _hoverTip;

    public TimelineHistogramControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        MouseMove += OnMouseMove;
        MouseLeave += OnMouseLeave;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        var bgBrush = TryFindBrush("BgSurfaceBrush", Brushes.Transparent);
        var gridPen = new Pen(TryFindBrush("BorderSubtleBrush", Brushes.Gray), 1);
        var textBrush = TryFindBrush("TextMutedBrush", Brushes.Gray);
        var infoBrush = TryFindBrush("SevInfoBarBrush", Brushes.DeepSkyBlue);
        var warnBrush = TryFindBrush("SevWarnBarBrush", Brushes.Orange);
        var errBrush = TryFindBrush("SevErrBarBrush", Brushes.Red);
        var critBrush = TryFindBrush("SevCritBarBrush", Brushes.Crimson);
        var auditFailBrush = TryFindBrush("SevAuditFailBarBrush", Brushes.HotPink);
        var hoverBrush = new SolidColorBrush(Color.FromArgb(30, 59, 130, 246));
        var selectBrush = new SolidColorBrush(Color.FromArgb(55, 59, 130, 246));
        var selectBorder = new Pen(TryFindBrush("AccentPrimaryBrush", Brushes.DodgerBlue), 1);

        dc.DrawRectangle(bgBrush, null, new Rect(0, 0, w, h));

        const double leftPad = 8;
        const double rightPad = 8;
        const double topPad = 8;
        const double bottomPad = 18;
        double plotW = Math.Max(1, w - leftPad - rightPad);
        double plotH = Math.Max(1, h - topPad - bottomPad);

        // Subtle horizontal baseline & mid gridline
        dc.DrawLine(gridPen, new Point(leftPad, topPad + plotH), new Point(leftPad + plotW, topPad + plotH));
        dc.DrawLine(gridPen, new Point(leftPad, topPad + plotH * 0.5), new Point(leftPad + plotW, topPad + plotH * 0.5));

        var buckets = Buckets;
        if (buckets is null || buckets.Count == 0)
        {
            var emptyText = MakeText("No timeline data for current filter", 11, textBrush);
            dc.DrawText(emptyText, new Point(leftPad + 6, topPad + (plotH - emptyText.Height) / 2));
            return;
        }

        int maxCount = Math.Max(1, buckets.Max(b => b.TotalCount));
        double slotW = plotW / buckets.Count;
        double barW = Math.Max(2, slotW - 2);

        for (int i = 0; i < buckets.Count; i++)
        {
            var bucket = buckets[i];
            double x = leftPad + i * slotW + (slotW - barW) / 2;

            bool inDrag = _isDragging &&
                          i >= Math.Min(_dragStartIndex, _dragEndIndex) &&
                          i <= Math.Max(_dragStartIndex, _dragEndIndex);

            if (inDrag)
            {
                dc.DrawRectangle(selectBrush, null, new Rect(leftPad + i * slotW, topPad, slotW, plotH));
            }
            else if (i == _hoverIndex)
            {
                dc.DrawRectangle(hoverBrush, null, new Rect(leftPad + i * slotW, topPad, slotW, plotH));
            }

            if (bucket.TotalCount == 0)
            {
                continue;
            }

            double yCursor = topPad + plotH;

            yCursor = DrawSegment(dc, infoBrush, x, barW, yCursor, bucket.InfoCount, maxCount, plotH);
            yCursor = DrawSegment(dc, warnBrush, x, barW, yCursor, bucket.WarningCount, maxCount, plotH);
            yCursor = DrawSegment(dc, auditFailBrush, x, barW, yCursor, bucket.AuditFailureCount, maxCount, plotH);
            yCursor = DrawSegment(dc, errBrush, x, barW, yCursor, bucket.ErrorCount, maxCount, plotH);
            DrawSegment(dc, critBrush, x, barW, yCursor, bucket.CriticalCount, maxCount, plotH);
        }

        if (_isDragging && _dragStartIndex >= 0 && _dragEndIndex >= 0)
        {
            int s = Math.Min(_dragStartIndex, _dragEndIndex);
            int e = Math.Max(_dragStartIndex, _dragEndIndex);
            double rx = leftPad + s * slotW;
            double rw = (e - s + 1) * slotW;
            dc.DrawRectangle(null, selectBorder, new Rect(rx, topPad, rw, plotH));
        }

        // Time axis labels: start, middle, end
        var firstLocal = buckets[0].StartUtc.ToLocalTime();
        var midLocal = buckets[buckets.Count / 2].StartUtc.ToLocalTime();
        var lastLocal = buckets[^1].EndUtc.ToLocalTime();
        string fmt = (lastLocal - firstLocal).TotalHours > 36 ? "MMM dd HH:mm" : "HH:mm:ss";

        var startTxt = MakeText(firstLocal.ToString(fmt, CultureInfo.InvariantCulture), 10, textBrush);
        var midTxt = MakeText(midLocal.ToString(fmt, CultureInfo.InvariantCulture), 10, textBrush);
        var endTxt = MakeText(lastLocal.ToString(fmt, CultureInfo.InvariantCulture), 10, textBrush);

        dc.DrawText(startTxt, new Point(leftPad, topPad + plotH + 2));
        dc.DrawText(midTxt, new Point(leftPad + (plotW - midTxt.Width) / 2, topPad + plotH + 2));
        dc.DrawText(endTxt, new Point(Math.Max(leftPad, leftPad + plotW - endTxt.Width), topPad + plotH + 2));
    }

    private static double DrawSegment(
        DrawingContext dc,
        Brush brush,
        double x,
        double barW,
        double yBottom,
        int count,
        int maxCount,
        double plotH)
    {
        if (count <= 0)
        {
            return yBottom;
        }

        double segH = Math.Max(1.5, (double)count / maxCount * (plotH - 2));
        double yTop = Math.Max(8, yBottom - segH);
        dc.DrawRectangle(brush, null, new Rect(x, yTop, barW, yBottom - yTop));
        return yTop;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        int idx = HitTestBucket(e.GetPosition(this).X);
        if (idx != _hoverIndex || _isDragging)
        {
            _hoverIndex = idx;
            if (_isDragging && idx >= 0)
            {
                _dragEndIndex = idx;
            }
            InvalidateVisual();
            UpdateTooltip(idx);
        }
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverIndex = -1;
        if (_hoverTip is not null)
        {
            _hoverTip.IsOpen = false;
        }
        InvalidateVisual();
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        int idx = HitTestBucket(e.GetPosition(this).X);
        if (idx < 0 || Buckets.Count == 0)
        {
            return;
        }

        _isDragging = true;
        _dragStartIndex = idx;
        _dragEndIndex = idx;
        CaptureMouse();
        InvalidateVisual();
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();

        if (Buckets.Count > 0 && _dragStartIndex >= 0 && _dragEndIndex >= 0)
        {
            int s = Math.Clamp(Math.Min(_dragStartIndex, _dragEndIndex), 0, Buckets.Count - 1);
            int end = Math.Clamp(Math.Max(_dragStartIndex, _dragEndIndex), 0, Buckets.Count - 1);
            RangeSelected?.Invoke(Buckets[s].StartUtc, Buckets[end].EndUtc);
        }

        _dragStartIndex = -1;
        _dragEndIndex = -1;
        InvalidateVisual();
    }

    private int HitTestBucket(double x)
    {
        var buckets = Buckets;
        if (buckets is null || buckets.Count == 0 || ActualWidth <= 16)
        {
            return -1;
        }

        double plotW = ActualWidth - 16;
        double rel = (x - 8) / plotW;
        if (rel < 0 || rel > 1)
        {
            return -1;
        }

        return Math.Clamp((int)(rel * buckets.Count), 0, buckets.Count - 1);
    }

    private void UpdateTooltip(int index)
    {
        if (index < 0 || Buckets is null || index >= Buckets.Count)
        {
            if (_hoverTip is not null)
            {
                _hoverTip.IsOpen = false;
            }
            return;
        }

        var b = Buckets[index];
        var start = b.StartUtc.ToLocalTime();
        var end = b.EndUtc.ToLocalTime();
        string msg = $"{start:MMM dd HH:mm:ss} – {end:HH:mm:ss}\n" +
                     $"Total: {b.TotalCount}  |  Crit: {b.CriticalCount}  Err: {b.ErrorCount}  Warn: {b.WarningCount}  Info: {b.InfoCount}" +
                     (b.AuditFailureCount > 0 ? $"  Audit-: {b.AuditFailureCount}" : string.Empty) +
                     "\n(Click or drag to zoom time range)";

        _hoverTip ??= new ToolTip
        {
            Placement = PlacementMode.Mouse,
            HorizontalOffset = 12,
            VerticalOffset = 12
        };

        _hoverTip.Content = msg;
        _hoverTip.IsOpen = true;
    }

    private Brush TryFindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private FormattedText MakeText(string text, double size, Brush brush) =>
        new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI Variable Text, Segoe UI"),
            size,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
