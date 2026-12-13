using CommunityToolkit.Mvvm.ComponentModel;
using LogGenius.Core;

namespace LogGenius.Modules.Timeline
{
    public class TimelineScaleChoice
    {
        public float MillisecondPerPixel { get; set; }

        public float RulerMillisecondSpacing { get; set; }

        public int RulerCountPerTimeTextBlock { get; set; }

        public TimelineScaleChoice() { }

        public TimelineScaleChoice(float MillisecondPerPixel, float RulerMillisecondSpacing, int RulerCountPerTimeTextBlock)
        {
            this.MillisecondPerPixel = MillisecondPerPixel;
            this.RulerMillisecondSpacing = RulerMillisecondSpacing;
            this.RulerCountPerTimeTextBlock = RulerCountPerTimeTextBlock;
        }
    }

    public partial class TimelineModule : LogGenius.Core.Module<TimelineModule>
    {
        [ObservableProperty]
        private Timeline _Timeline = new();

        private static List<TimelineScaleChoice> FineScales() => new()
        {
            new(0.05f, 1, 5),
            new(0.1f, 1, 10),
            new(0.2f, 2, 10),
            new(0.5f, 5, 10),
        };

        [ObservableProperty]
        [Setting]
        private List<TimelineScaleChoice> _TimelineScaleChoices = FineScales().Concat(new TimelineScaleChoice[]
        {
            new(1, 20, 5),
            new(2, 20, 10),
            new(3, 50, 10),
            new(4, 50, 10),
            new(5, 50, 10),
            new(6, 100, 5),
            new(7, 100, 5),
            new(8, 100, 10),
            new(9, 100, 10),
            new(10, 100, 10),
            new(20, 500, 5),
            new(100, 1000, 10),
            new(200, 3000, 20),
            new(500, 6000, 10),
            new(1000, 12000, 20),
        }).ToList();

        [ObservableProperty]
        [Setting]
        bool _UsePathElementForLineChart = true;

        [ObservableProperty]
        [Setting]
        bool _UsePathElementForRecordPoint = false;

        public ChartMode[] Modes { get; } = Enum.GetValues<ChartMode>();
        partial void OnTimelineScaleChoicesChanged(List<TimelineScaleChoice> value)
        {
            // Existing installations persist the entire scale list.
            foreach (var choice in FineScales())
            {
                if (value.Any(x => x.MillisecondPerPixel == choice.MillisecondPerPixel)) continue;
                int index = value.FindIndex(x => x.MillisecondPerPixel > choice.MillisecondPerPixel);
                value.Insert(index < 0 ? value.Count : index, choice);
            }
        }

        // Keep persisted IDs stable while displaying periods in duration order.
        public record PeriodChoice(int Id, string Label);
        public PeriodChoice[] Periods { get; } = new PeriodChoice[] {
            new(0, "Auto"), new(9, "1 ms"), new(10, "2 ms"), new(11, "5 ms"),
            new(1, "10 ms"), new(2, "50 ms"), new(3, "100 ms"), new(4, "500 ms"),
            new(5, "1 s"), new(6, "5 s"), new(7, "10 s"), new(8, "1 min")
        };
        private static readonly int[] PeriodMs = { 0, 10, 50, 100, 500, 1000, 5000, 10000, 60000, 1, 2, 5 };

        [ObservableProperty, Setting]
        private ChartMode _Mode = ChartMode.Auto;

        [ObservableProperty, Setting]
        private int _PeriodIndex;

        [ObservableProperty, Setting]
        private bool _ReverseColors;

        internal int GetPeriod(double scale) =>
            PeriodIndex > 0 && PeriodIndex < PeriodMs.Length ? PeriodMs[PeriodIndex] :
            scale <= 1 ? 1 : (int)Math.Round(scale * Math.Min(10, scale));

        internal void Locate(PropertyRecord record) => Session.LocateEntry(record.Entry);

        public TimelineModule(Session Session) : base(Session)
        {
            Session.EntriesAdded += OnEntriesAdded;
            Session.EntriesCleared += OnEntriesCleared;
            Session.EntryCreated += OnEntryCreated;
        }

        ~TimelineModule()
        {
            Session.EntriesAdded -= OnEntriesAdded;
            Session.EntriesCleared -= OnEntriesCleared;
            Session.EntryCreated -= OnEntryCreated;
        }

        private void OnEntriesAdded(List<Entry> Entries)
        {
            foreach (var Entry in Entries)
            {
                var HeaderInfo = Entry.GetHeaderInfo();
                if (HeaderInfo == null)
                {
                    continue;
                }
                Timeline.UpdateCurrentTime(HeaderInfo.DateTime);
                var RecordLookups = Entry.GetTimelineRecords();
                if (RecordLookups == null || RecordLookups.Count == 0)
                {
                    continue;
                }
                Timeline.UpdateInitialTime(HeaderInfo.DateTime);
                foreach (var (Name, Records) in RecordLookups)
                {
                    foreach (var Record in Records)
                    {
                        Timeline.AddRecord(Name, HeaderInfo.DateTime, Record);
                    }
                }
            }
        }

        private void OnEntriesCleared()
        {
            Timeline = new();
        }

        private void OnEntryCreated(Entry Entry)
        {
            Entry.GetHeaderInfo();
            Entry.GetTimelineRecords();
        }
    }
}
