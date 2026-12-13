using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace LogGenius.Modules.Timeline
{
    public partial class Track : ObservableObject
    {
        [ObservableProperty]
        private ObservableCollection<KeyFrame> _KeyFrames = new();

        public Action<PropertyRecord>? RecordAdded { get; set; }

        public PropertyIdentity Identity { get; }

        [ObservableProperty]
        private double _HeaderHeight = 110.0;

        public double MinHeaderHeight => 30.0;

        public double MaxHeaderHeight => 300.0;

        public Track(PropertyIdentity Identity)
        {
            this.Identity = Identity;
        }

        internal int Revision { get; private set; }

        public void AddRecord(DateTime DateTime, PropertyRecord Record)
        {
            var LastKeyFrame = KeyFrames.LastOrDefault();
            if (LastKeyFrame != null && DateTime < LastKeyFrame.DateTime)
            {
                // A late timestamp invalidates cached buckets, but keeps equal timestamps in log order.
                int index = CandleCache.LowerBound(this, DateTime.Ticks);
                if (KeyFrames[index].DateTime != DateTime)
                    KeyFrames.Insert(index, new KeyFrame(DateTime));
                LastKeyFrame = KeyFrames[index];
                Revision++;
            }
            else if (LastKeyFrame == null || LastKeyFrame.DateTime != DateTime)
            {
                KeyFrames.Add(LastKeyFrame = new(DateTime));
            }
            LastKeyFrame.AddRecord(Record);
            RecordAdded?.Invoke(Record);
        }
    }
}
