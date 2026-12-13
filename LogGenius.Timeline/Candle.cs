namespace LogGenius.Modules.Timeline;

public enum ChartMode { Auto, Line, Candlestick }

internal sealed class Candle
{
    internal DateTime Start { get; }
    internal PropertyRecord High { get; private set; } = null!;
    internal PropertyRecord Low { get; private set; } = null!;
    internal double Open { get; private set; }
    internal PropertyRecord Last { get; private set; } = null!;
    internal double Close => Last.Value;
    internal double Average { get; private set; }
    internal int Count { get; private set; }

    internal Candle(DateTime start) => Start = start;

    internal void Add(PropertyRecord record)
    {
        if (Count == 0) Open = record.Value;
        if (Count == 0 || record.Value > High.Value) High = record;
        if (Count == 0 || record.Value < Low.Value) Low = record;
        Last = record;
        Average += (Close - Average) / ++Count;
    }
}

// Each view retains only the nonempty buckets intersecting its last viewport.
internal sealed class CandleCache
{
    private Track? source;
    private long period;
    private int revision;
    private Dictionary<long, Candle> visible = new();
    private int lastFrame = -1, lastRecord;

    internal static int LowerBound(Track track, long ticks)
    {
        int lo = 0, hi = track.KeyFrames.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (track.KeyFrames[mid].DateTime.Ticks < ticks) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    internal IReadOnlyDictionary<long, Candle> Read(Track track, DateTime left, DateTime right, int milliseconds)
    {
        long ticks = milliseconds * TimeSpan.TicksPerMillisecond;
        if (track != source || ticks != period || revision != track.Revision)
        {
            visible.Clear();
            source = track;
            revision = track.Revision;
            period = ticks;
            lastFrame = -1;
        }

        // Align to clock time, independent of the scroll position. Include whole edge buckets.
        long start = left.Ticks / ticks * ticks;
        long stop = (right.Ticks / ticks + 1) * ticks;
        var next = new Dictionary<long, Candle>();
        var frames = track.KeyFrames;
        int i = LowerBound(track, start);
        while (i < frames.Count && frames[i].DateTime.Ticks < stop)
        {
            long key = frames[i].DateTime.Ticks / ticks * ticks;
            int end = LowerBound(track, key + ticks);
            int firstRecord = 0;
            if (visible.TryGetValue(key, out var candle))
            {
                // Appends can extend the last keyframe even without a new timestamp.
                if (lastFrame >= i && lastFrame < end)
                {
                    i = lastFrame;
                    firstRecord = lastRecord;
                }
                else i = end;
            }
            else candle = new Candle(new DateTime(key));

            for (; i < end; i++)
            {
                var records = frames[i].Records;
                for (int j = firstRecord; j < records.Count; j++)
                    candle.Add(records[j]);
                firstRecord = 0;
            }
            next.Add(key, candle);
        }
        lastFrame = frames.Count - 1;
        lastRecord = lastFrame < 0 ? 0 : frames[lastFrame].Records.Count;
        return visible = next;
    }
}
