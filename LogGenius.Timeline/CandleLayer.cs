using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LogGenius.Modules.Timeline;

internal sealed class CandleLayer : FrameworkElement
{
    // Bridge at most two missing periods. The aggregate itself always contains real samples only.
    internal const int MaxMissing = 2;
    private readonly record struct Display(Candle Source, PropertyRecord? Previous)
    {
        internal double Open => Previous?.Value ?? Source.Open;
        internal double Close => Source.Close;
        internal PropertyRecord High => Previous != null && Previous.Value > Source.High.Value ? Previous : Source.High;
        internal PropertyRecord Low => Previous != null && Previous.Value < Source.Low.Value ? Previous : Source.Low;
    }

    private readonly List<(double From, double To, double Y)> gaps = new();
    private readonly record struct Bar(Display Data, double X, double Width, double High, double Low, double Open, double Close);
    private readonly List<Bar> bars = new();
    private readonly ToolTip tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, IsHitTestVisible = false };
    private int period;
    private string name = "";
    private bool reverse;
    private int selected = -1;
    private static readonly Pen Rising = MakePen(Color.FromRgb(222, 74, 81));
    private static readonly Pen Falling = MakePen(Color.FromRgb(12, 157, 120));
    private static readonly Pen Flat = MakePen(Colors.SlateGray);

    private static Pen MakePen(Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 1.2);
        pen.Freeze();
        return pen;
    }

    internal CandleLayer()
    {
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        tip.PlacementTarget = this;
        Unloaded += (_, _) => HideTip();
    }

    internal void SetData(IEnumerable<Candle> candles, string label, Timeline timeline, double offset,
        int milliseconds, double width, Func<double, double> y, bool reverseColors)
    {
        period = milliseconds;
        name = label;
        reverse = reverseColors;
        bars.Clear();
        gaps.Clear();
        Candle? previous = null;
        double span = period / (double)timeline.MillisecondPerPixel;
        foreach (var candle in candles)
        {
            double x = timeline.GetHorizontalByTime(candle.Start, offset);
            double left = Math.Max(0, x), right = Math.Min(width, x + span);
            PropertyRecord? anchor = null;
            if (previous != null)
            {
                int missing = (int)((candle.Start - previous.Start).TotalMilliseconds / period) - 1;
                if (missing >= 0 && missing <= MaxMissing)
                {
                    anchor = previous.Last;
                    if (missing > 0 && x > 0 && x - span * missing < width)
                        gaps.Add((Math.Max(0, x - span * missing), Math.Min(width, x), y(anchor.Value)));
                }
            }
            previous = candle;
            if (right <= left) continue;
            var data = new Display(candle, anchor);
            bars.Add(new Bar(data, (left + right) / 2, right - left,
                y(data.High.Value), y(data.Low.Value), y(data.Open), y(data.Close)));
        }
        selected = -1;
        if (IsMouseOver) ShowTip(Mouse.GetPosition(this));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        foreach (var gap in gaps)
            dc.DrawLine(Flat, new Point(gap.From, gap.Y), new Point(gap.To, gap.Y));
        foreach (var bar in bars)
        {
            var pen = bar.Data.Open == bar.Data.Close ? Flat :
                (bar.Data.Close > bar.Data.Open) != reverse ? Rising : Falling;
            dc.DrawLine(pen, new Point(bar.X, bar.High), new Point(bar.X, bar.Low));
            double height = Math.Max(1.5, Math.Abs(bar.Open - bar.Close));
            dc.DrawRectangle(pen.Brush, null, new Rect(bar.X - bar.Width / 2,
                (bar.Open + bar.Close - height) / 2, bar.Width, height));
        }
    }

    private int Hit(double x)
    {
        int lo = 0, hi = bars.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (bars[mid].X < x) lo = mid + 1;
            else hi = mid;
        }
        if (lo > 0 && (lo == bars.Count || x - bars[lo - 1].X <= bars[lo].X - x)) lo--;
        return lo < bars.Count && Math.Abs(bars[lo].X - x) <= bars[lo].Width / 2 ? lo : -1;
    }

    private void HideTip()
    {
        selected = -1;
        tip.IsOpen = false;
    }

    private void ShowTip(Point point)
    {
        int index = Hit(point.X);
        if (index < 0) { HideTip(); return; }
        if (selected == index && tip.IsOpen) return;
        selected = index;
        var c = bars[index].Data;
        tip.Content = $"{name}   {c.Source.Start:HH:mm:ss.fff} – {c.Source.Start.AddMilliseconds(period):HH:mm:ss.fff}\n" +
            $"Open  {c.Open:G6}     Close  {c.Close:G6}\n" +
            $"High  {c.High.Value:G6}     Line {c.High.Entry.Line}\nLow   {c.Low.Value:G6}     Line {c.Low.Entry.Line}\n" +
            $"Mean  {c.Source.Average:G6}     Δ  {c.Close - c.Open:G6}     N  {c.Source.Count}\n" +
            (c.Previous == null ? "" : $"Open from line {c.Previous.Entry.Line} · First sample {c.Source.Open:G6}\n") +
            "Double-click near high or low to locate · Right-click for both";
        tip.IsOpen = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => ShowTip(e.GetPosition(this));
    protected override void OnMouseLeave(MouseEventArgs e) => HideTip();

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        int index = Hit(point.X);
        if (index < 0) return;
        var bar = bars[index];
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            HideTip();
            TimelineModule.Instance.Locate(Math.Abs(point.Y - bar.High) <= Math.Abs(point.Y - bar.Low)
                ? bar.Data.High : bar.Data.Low);
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            HideTip();
            var menu = new ContextMenu { PlacementTarget = this };
            void Add(string title, PropertyRecord record)
            {
                var item = new MenuItem { Header = $"{title}   {record.Value:G6}   ·   Line {record.Entry.Line}" };
                item.Click += (_, _) => TimelineModule.Instance.Locate(record);
                menu.Items.Add(item);
            }
            Add("Go to high", bar.Data.High);
            Add("Go to low", bar.Data.Low);
            menu.IsOpen = true;
            e.Handled = true;
        }
    }
}
