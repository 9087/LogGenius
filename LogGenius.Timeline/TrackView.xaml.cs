using LogGenius.Core;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LogGenius.Modules.Timeline
{
    public partial class TrackView : UserControl
    {
        public static readonly DependencyProperty TimelineProperty =
            DependencyProperty.Register(
                nameof(Timeline),
                typeof(Timeline),
                typeof(TrackView),
                new PropertyMetadata(null, OnTimelineChanged));

        public Timeline? Timeline
        {
            get => (Timeline)GetValue(TimelineProperty);
            set => SetValue(TimelineProperty, value);
        }

        private static void OnTimelineChanged(DependencyObject Object, DependencyPropertyChangedEventArgs EventArgs)
        {
            if (Object is TrackView TrackView)
            {
                if (EventArgs.OldValue is Timeline OldTimeline)
                {
                    OldTimeline.PropertyChanged -= TrackView.OnTimelinePropertyChanged;
                }
                if (TrackView.IsLoaded && EventArgs.NewValue is Timeline NewTimeline)
                {
                    NewTimeline.PropertyChanged += TrackView.OnTimelinePropertyChanged;
                }
            }
        }

        private void OnTimelinePropertyChanged(object? Sender, System.ComponentModel.PropertyChangedEventArgs EventArgs)
        {
            if (EventArgs.PropertyName is nameof(Timeline.MillisecondPerPixel) or nameof(Timeline.InitialTime))
            {
                UpdateCurves();
            }
        }

        public static readonly DependencyProperty TrackProperty =
            DependencyProperty.Register(
                nameof(Track),
                typeof(Track),
                typeof(TrackView),
                new PropertyMetadata(null, OnTrackChanged));

        public Track? Track
        {
            get => (Track)GetValue(TrackProperty);
            set => SetValue(TrackProperty, value);
        }

        private static void OnTrackChanged(DependencyObject Object, DependencyPropertyChangedEventArgs EventArgs)
        {
            if (Object is TrackView TrackView)
            {
                if (EventArgs.OldValue is Track OldTrack)
                {
                    OldTrack.RecordAdded -= TrackView.OnTrackRecordAdded;
                }
                TrackView.UpdateCurves();
                if (TrackView.IsLoaded && EventArgs.NewValue is Track NewTrack)
                {
                    NewTrack.RecordAdded += TrackView.OnTrackRecordAdded;
                }
            }
        }

        public static readonly DependencyProperty OffsetProperty =
            DependencyProperty.Register(
                nameof(Offset),
                typeof(double),
                typeof(TrackView),
                new PropertyMetadata((double)0, OnOffsetChanged));

        public double Offset
        {
            get => (double)GetValue(OffsetProperty);
            set => SetValue(OffsetProperty, value);
        }

        private static void OnOffsetChanged(DependencyObject Object, DependencyPropertyChangedEventArgs EventArgs)
        {
            if (Object is TrackView TrackView)
            {
                TrackView.UpdateCurves();
            }
        }

        public static readonly DependencyProperty HeaderWidthProperty =
            DependencyProperty.Register(
                nameof(HeaderWidth),
                typeof(double),
                typeof(TrackView),
                new PropertyMetadata(100.0, OnHeaderWidthChanged));

        public double? HeaderWidth
        {
            get => (double)GetValue(HeaderWidthProperty);
            set => SetValue(HeaderWidthProperty, value);
        }

        private static void OnHeaderWidthChanged(DependencyObject Object, DependencyPropertyChangedEventArgs EventArgs)
        {
        }

        public static readonly DependencyProperty HeaderHeightProperty =
            DependencyProperty.Register(
                nameof(HeaderHeight),
                typeof(double),
                typeof(TrackView),
                new PropertyMetadata(60.0, OnHeaderHeightChanged));

        public double HeaderHeight
        {
            get => (double)GetValue(HeaderHeightProperty);
            set => SetValue(HeaderHeightProperty, value);
        }

        private static void OnHeaderHeightChanged(DependencyObject Object, DependencyPropertyChangedEventArgs EventArgs)
        {
        }

        public static readonly DependencyProperty MinHeaderHeightProperty =
            DependencyProperty.Register(
                nameof(MinHeaderHeight),
                typeof(double),
                typeof(TrackView),
                new PropertyMetadata(30.0));

        public double MinHeaderHeight
        {
            get => (double)GetValue(MinHeaderHeightProperty);
            set => SetValue(MinHeaderHeightProperty, value);
        }

        public static readonly DependencyProperty MaxHeaderHeightProperty =
            DependencyProperty.Register(
                nameof(MaxHeaderHeight),
                typeof(double),
                typeof(TrackView),
                new PropertyMetadata(800.0));

        public double MaxHeaderHeight
        {
            get => (double)GetValue(MaxHeaderHeightProperty);
            set => SetValue(MaxHeaderHeightProperty, value);
        }

        private Style? RecordMarkButtonStyle;

        public TrackView()
        {
            InitializeComponent();
            RecordMarkButtonStyle = TryFindResource("RecordMarkButtonStyle") as Style;

            UpdateCurvesDebouncer = Debouncer.Create(() => { UpdateCurvesInternal(); });
            PART_Canvas.SizeChanged += (_, _) => UpdateCurves();
            Loaded += (_, _) =>
            {
                TimelineModule.Instance.PropertyChanged += OnChartOptionsChanged;
                if (Track != null) Track.RecordAdded += OnTrackRecordAdded;
                if (Timeline != null) Timeline.PropertyChanged += OnTimelinePropertyChanged;
                UpdateCurves();
            };
            Unloaded += (_, _) =>
            {
                TimelineModule.Instance.PropertyChanged -= OnChartOptionsChanged;
                if (Track != null) Track.RecordAdded -= OnTrackRecordAdded;
                if (Timeline != null) Timeline.PropertyChanged -= OnTimelinePropertyChanged;
            };
        }

        private readonly CandleLayer candles = new();
        private CandleCache cache = new();

        private void OnChartOptionsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(TimelineModule.Mode) or nameof(TimelineModule.PeriodIndex)
                or nameof(TimelineModule.ReverseColors))
                UpdateCurves();
        }

        protected void OnTrackRecordAdded(PropertyRecord Record)
        {
            UpdateCurves();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo SizeInfo)
        {
            base.OnRenderSizeChanged(SizeInfo);
            UpdateCurves();
        }

        private int FindEarliestKeyFrameIndexAfterTime(DateTime Time, int StartIndex, int EndIndex)
        {
            if (StartIndex == EndIndex)
            {
                return StartIndex;
            }
            var MiddleIndex = (StartIndex + EndIndex) / 2;
            if (Track!.KeyFrames[MiddleIndex].DateTime < Time)
            {
                return FindEarliestKeyFrameIndexAfterTime(Time, MiddleIndex + 1, EndIndex);
            }
            else
            {
                return FindEarliestKeyFrameIndexAfterTime(Time, StartIndex, MiddleIndex);
            }
        }

        private int FindEarliestKeyFrameIndexAfterTime(DateTime Time)
        {
            if (Track == null || Track.KeyFrames.Count == 0)
            {
                return -1;
            }
            return FindEarliestKeyFrameIndexAfterTime(Time, 0, Track.KeyFrames.Count - 1);
        }

        private Debouncer UpdateCurvesDebouncer;

        private void UpdateCurves()
        {
            if (IsLoaded)
                UpdateCurvesDebouncer.Schedule();
        }

        private List<Button> ButtonCache = new();

        // Keep extrema and endpoints in their original order inside each screen pixel.
        private static void ReduceBucket(List<(double X, PropertyRecord Record)> points, int start)
        {
            int last = points.Count - 1;
            if (last - start < 4)
                return;
            int min = start, max = start;
            for (int i = start + 1; i <= last; i++)
            {
                if (points[i].Record.Value < points[min].Record.Value) min = i;
                if (points[i].Record.Value > points[max].Record.Value) max = i;
            }
            int write = start + 1;
            for (int i = start + 1; i <= last; i++)
                if (i == min || i == max || i == last)
                    points[write++] = points[i];
            points.RemoveRange(write, points.Count - write);
        }

        private void UpdateCurvesInternal()
        {
            if (!IsLoaded) return;
            if (Track == null || Track.KeyFrames.Count == 0 || this.Timeline?.InitialTime == null)
            {
                PART_Canvas.Children.Clear();
                cache = new();
                PART_ButtonCacheCanvas.Children.Clear();
                ButtonCache.Clear();
                return;
            }
            var Timeline = (Timeline)this.Timeline!;
            var Identity = (PropertyIdentity)Track.Identity!;
            var Lower = (double)Identity.Lower!;
            var Upper = (double)Identity.Upper!;
            var ValueLength = Upper - Lower;
            var ZeroTime = Timeline.GetTimeByHorizontal(0, Offset)!.Value;

            var EarliestKeyFrameIndex = FindEarliestKeyFrameIndexAfterTime(ZeroTime);
            if (EarliestKeyFrameIndex < 0)
            {
                return;
            }

            double GetVerticalByValue(double Value)
            {
                float PaddingTop = 10;
                float PaddingBottom = 10;
                if (ValueLength == 0)
                {
                    return PART_Canvas.ActualHeight / 2;
                }
                return (1 - (Value - Lower) / ValueLength) * (this.PART_Canvas.ActualHeight - PaddingTop - PaddingBottom) + PaddingTop;
            }

            var options = TimelineModule.Instance;
            int period = options.GetPeriod(Timeline.MillisecondPerPixel);
            double width = PART_Canvas.ActualWidth;
            var leftTime = Timeline.GetTimeByHorizontal(0, Offset)!.Value;
            var rightTime = Timeline.GetTimeByHorizontal(width, Offset)!.Value;
            bool useCandles = options.Mode == ChartMode.Candlestick;
            if (options.Mode == ChartMode.Auto)
            {
                int start = CandleCache.LowerBound(Track, leftTime.Ticks);
                int stop = CandleCache.LowerBound(Track, rightTime.Ticks + 1);
                int samples = 0;
                double occupied = stop > start
                    ? (Track.KeyFrames[stop - 1].DateTime - Track.KeyFrames[start].DateTime).TotalMilliseconds
                    : 0;
                double threshold = Math.Max(1, occupied / period * 2);
                for (int i = start; i < stop && samples <= threshold; i++)
                    samples += Track.KeyFrames[i].Records.Count;
                useCandles = samples > threshold;
            }
            ChartSummary.Text = useCandles ? $"K · {period} ms" : "Line";
            ChartSummary.Visibility = PART_Canvas.ActualHeight >= 48 ? Visibility.Visible : Visibility.Collapsed;
            ScaleHigh.Text = Upper.ToString("G5");
            ScaleLow.Text = Lower.ToString("G5");
            ScaleHigh.Visibility = ScaleLow.Visibility = PART_Canvas.ActualHeight >= 76
                ? Visibility.Visible : Visibility.Collapsed;
            if (useCandles)
            {
                PART_ButtonCacheCanvas.Visibility = Visibility.Collapsed;
                if (candles.Parent == null)
                {
                    PART_Canvas.Children.Clear();
                    PART_Canvas.Children.Add(candles);
                }
                candles.Width = width;
                candles.Height = PART_Canvas.ActualHeight;
                // Include neighbors so scrolling across an edge preserves the opening value and gaps.
                long margin = (CandleLayer.MaxMissing + 1L) * period * TimeSpan.TicksPerMillisecond;
                var from = new DateTime(Math.Max(0, leftTime.Ticks - margin));
                var to = new DateTime(Math.Min(DateTime.MaxValue.Ticks, rightTime.Ticks + margin));
                candles.SetData(cache.Read(Track, from, to, period).Values, Identity.Name,
                    Timeline, Offset, period, width, GetVerticalByValue, options.ReverseColors);
                return;
            }
            PART_ButtonCacheCanvas.Visibility = Visibility.Visible;
            PART_Canvas.Children.Clear();

            int VisibleFirstIndex = Math.Max(0, EarliestKeyFrameIndex - 1);
            int end = FindEarliestKeyFrameIndexAfterTime(rightTime);
            var points = new List<(double X, PropertyRecord Record)>();
            int bucket = 0;
            double pixel = double.NaN;
            for (int i = VisibleFirstIndex; i <= end; i++)
            {
                var frame = Track.KeyFrames[i];
                double x = Timeline.GetHorizontalByTime(frame.DateTime, Offset);
                if (Math.Floor(x) != pixel)
                {
                    ReduceBucket(points, bucket);
                    bucket = points.Count;
                    pixel = Math.Floor(x);
                }
                foreach (var record in frame.Records)
                    points.Add((x, record));
            }
            ReduceBucket(points, bucket);

            var usePath = TimelineModule.Instance.UsePathElementForLineChart;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                Point previous = default;
                for (int i = 0; i < points.Count; i++)
                {
                    var point = new Point(points[i].X, GetVerticalByValue(points[i].Record.Value));
                    if (i == 0)
                        context.BeginFigure(point, false, false);
                    else if (usePath)
                        context.LineTo(point, true, false);
                    else
                        PART_Canvas.Children.Add(new Line
                        {
                            X1 = previous.X, Y1 = previous.Y, X2 = point.X, Y2 = point.Y,
                            Stroke = Brushes.Gray, StrokeThickness = 2
                        });
                    previous = point;
                }
            }
            if (usePath)
            {
                geometry.Freeze();
                PART_Canvas.Children.Add(new Path
                {
                    Data = geometry, Stroke = Brushes.Gray, StrokeThickness = 2,
                    StrokeLineJoin = PenLineJoin.Round
                });
            }

            bool UsePathElementForRecordPoint = TimelineModule.Instance.UsePathElementForRecordPoint;
            {
                var GeometryGroup = UsePathElementForRecordPoint ? new GeometryGroup() : null;
                int ButtonCacheIndex = 0;
                foreach (var (X, CurrentRecord) in points)
                {
                    if (X < -5 || X > PART_Canvas.ActualWidth + 5)
                        continue;
                    var Y = GetVerticalByValue(CurrentRecord.Value);
                    if (UsePathElementForRecordPoint)
                    {
                        GeometryGroup!.Children.Add(new EllipseGeometry(new Point(X, Y), 4, 4));
                    }
                    else
                    {
                        Button? Button = null;
                        if (ButtonCacheIndex >= ButtonCache.Count)
                        {
                            Debug.Assert(ButtonCacheIndex == ButtonCache.Count);
                            Button = new Button()
                            {
                                Style = RecordMarkButtonStyle,
                                DataContext = CurrentRecord,
                            };
                            ButtonCache.Add(Button);
                            PART_ButtonCacheCanvas.Children.Add(Button);
                        }
                        else
                        {
                            Button = ButtonCache[ButtonCacheIndex];
                            Button.DataContext = CurrentRecord;
                        }
                        Button.Visibility = Visibility.Visible;
                        ButtonCacheIndex++;
                        Button.RenderTransform = new TranslateTransform
                        {
                            X = X - Button.Width * 0.5,
                            Y = Y - Button.Height * 0.5,
                        };
                    }
                }
                for (int Index = ButtonCacheIndex; Index < ButtonCache.Count; Index++)
                {
                    var Button = ButtonCache[Index];
                    Button.Visibility = Visibility.Collapsed;
                    Button.DataContext = null;
                }
                if (UsePathElementForRecordPoint)
                {
                    var Path = new Path
                    {
                        Data = GeometryGroup,
                        Fill = Brushes.LightGray,
                        Stroke = Brushes.Gray,
                        StrokeThickness = 2,
                    };
                    PART_Canvas.Children.Add(Path);
                }
            }
        }

        private void OnVerticalThumbDragDelta(object Sender, System.Windows.Controls.Primitives.DragDeltaEventArgs EventArgs)
        {
            HeaderHeight = Math.Clamp(HeaderHeight + EventArgs.VerticalChange, MinHeaderHeight, MaxHeaderHeight);
            EventArgs.Handled = true;
        }

        private void OnVerticalThumbMouseDoubleClicked(object Sender, System.Windows.Input.MouseButtonEventArgs EventArgs)
        {
            if (Track != null)
            {
                Track.HeaderHeight = Track.MaxHeaderHeight;
            }
        }
    }
}
