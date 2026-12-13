using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace LogGenius.Core
{
    public class EntryObservableCollection : ObservableCollection<Entry>
    {
        public class BatchOperation : IDisposable
        {
            private EntryObservableCollection Collection;

            public BatchOperation(EntryObservableCollection Collection)
            {
                Debug.Assert(Collection._BatchOperation == null);
                this.Collection = Collection;
                this.Collection._BatchOperation = this;
            }

            public void Dispose()
            {
                this.Collection.EndBatchOperation();
            }
        }

        protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs EventArgs)
        {
            if (_BatchOperation != null)
            {
                return;
            }
            base.OnCollectionChanged(EventArgs);
        }

        public BatchOperation BeginBatchOperation()
        {
            if (_BatchOperation != null)
            {
                throw new InvalidOperationException();
            }
            return new BatchOperation(this);
        }

        protected virtual void EndBatchOperation()
        {
            base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            this._BatchOperation = null;
        }

        private BatchOperation? _BatchOperation = null;
    }

    public partial class Session : ObservableObject
    {
        [ObservableProperty]
        protected EntryObservableCollection _Entries = new();

        public int Interval => CoreModule.Instance.UpdateInterval;

        public int BufferSize => CoreModule.Instance.UpdateBufferSize;

        private StreamReader? Reader { get; set; } = null;

        public event Action<Entry>? EntryLocationRequested;

        public void LocateEntry(Entry entry)
        {
            if (entry.Line > 0 && entry.Line <= Entries.Count && Entries[(int)entry.Line - 1] == entry)
                EntryLocationRequested?.Invoke(entry);
        }

        public Action? EntriesRefreshed { get; set; }

        public event Action<int, double>? BatchMeasured;
        private long parsedLines;
        public long ParsedLines => Interlocked.Read(ref parsedLines);
        public int PendingCount
        {
            get
            {
                lock (PendingEntriesLock)
                    return PendingBatches.Count * BatchSize + PendingEntries.Count;
            }
        }

        public Action<List<Entry>>? EntriesAdded { get; set; }

        public Action? EntriesCleared { get; set; }

        private Task? UpdatingTask = null;

        private CancellationTokenSource? UpdatingTaskCancellationTokenSource;

        public Action<Entry>? EntryCreated { get; set; }

        [ObservableProperty]
        private string? _FilePath = null;

        #region Coalesce / Backpressure

        private const int BatchSize = 4096;
        private const int BacklogLimit = 8 * BatchSize;
        private readonly Queue<List<Entry>> PendingBatches = new();
        private List<Entry> PendingEntries = new();
        private bool WindowActive = true;

        private TimeSpan FlushInterval => TimeSpan.FromMilliseconds(WindowActive
            ? CoreModule.Instance.FlushIntervalActive : CoreModule.Instance.FlushIntervalInactive);

        private readonly object PendingEntriesLock = new();

        private long Generation;
        private long DisplayGeneration;
        private Entry? PendingPreview;
        private Entry? VisiblePreview;

        private volatile bool IsFlushScheduled = false;

        private DispatcherTimer? FlushTimer;

        #endregion

        public Session()
        {
            FlushTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(50),
            };
            FlushTimer.Tick += OnFlushTimerTick;
        }

        public Session(string FilePath) : this()
        {
            OpenFile(FilePath);
        }

        public bool IsFileOpened => this.UpdatingTask != null && this.Reader != null && FilePath != null;

        [RelayCommand]
        public void OpenFileFromDialog()
        {
            var Dialog = new OpenFileDialog();
            Dialog.Title = "Open File...";
            Dialog.Multiselect = false;
            var Result = Dialog.ShowDialog();
            if (Result == null || (!(bool)Result))
            {
                return;
            }
            OpenFile(Dialog.FileName);
        }

        [RelayCommand]
        public void OpenFile(string FilePath)
        {
            if (IsFileOpened)
            {
                CloseFile();
            }
            if (FilePath == null)
            {
                throw new ArgumentNullException(nameof(FilePath));
            }
            if (!File.Exists(FilePath))
            {
                throw new FileNotFoundException(nameof(FilePath));
            }
            ClearEntries();
            try
            {
                this.FilePath = FilePath;
                var Stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                this.Reader = new StreamReader(Stream, leaveOpen: true);
                this.UpdatingTaskCancellationTokenSource = new();
                var token = UpdatingTaskCancellationTokenSource.Token;
                this.UpdatingTask = Task.Run(() => Update(token));
            }
            catch (Exception)
            {
                this.CloseFile();
                throw;
            }
            CoreModule.Instance.RaiseOnFileOpened(Path.GetFullPath(FilePath));
            OnPropertyChanged(nameof(IsFileOpened));
        }

        [RelayCommand]
        public void CloseFile()
        {
            UpdatingTaskCancellationTokenSource?.Cancel();
            try
            {
                UpdatingTask?.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (UpdatingTaskCancellationTokenSource?.IsCancellationRequested == true)
            {
                // Normal shutdown during a read or polling delay.
            }
            finally
            {
                UpdatingTask = null;
                UpdatingTaskCancellationTokenSource?.Dispose();
                UpdatingTaskCancellationTokenSource = null;
                Reader?.BaseStream.Dispose();
                Reader?.Dispose();
                Reader = null;
                ClearEntries();
                FilePath = null;
            }
            OnPropertyChanged(nameof(IsFileOpened));
        }

        private void PushBackEntriesInMainThread(List<Entry> Entries, Entry? preview)
        {
            using (
                var _ = Entries.Count >= CoreModule.Instance.BatchOperationThreshold
                    ? new EntryObservableCollection.BatchOperation(this.Entries)
                    : null
            )
            {
                if (VisiblePreview != null)
                    this.Entries.RemoveAt(this.Entries.Count - 1);
                VisiblePreview = preview;
                for (int I = 0; I < Entries.Count; I++)
                {
                    Entries[I].Line = (uint)this.Entries.Count + 1;
                    this.Entries.Add(Entries[I]);
                }
                if (preview != null)
                {
                    preview.Line = (uint)this.Entries.Count + 1;
                    this.Entries.Add(preview);
                }
            }
            OnPropertyChanged(nameof(this.Entries));
            if (Entries.Count > 0)
                EntriesAdded?.Invoke(Entries);
            EntriesRefreshed?.Invoke();
        }

        protected void ClearEntriesInMainThread()
        {
            VisiblePreview = null;
            Entries.Clear();
            OnPropertyChanged(nameof(this.Entries));
            EntriesCleared?.Invoke();
            EntriesRefreshed?.Invoke();
        }

        #region Coalesce / Backpressure

        /// <summary>
        /// Enqueues entries into the pending buffer (called on background thread).
        /// A flush timer periodically drains the buffer to the UI in bulk,
        /// avoiding a backlog of Dispatcher.InvokeAsync operations when the
        /// window is backgrounded for a long time.
        /// </summary>
        private void PushBackEntries(List<Entry> Entries, bool partial = false, bool debug = false)
        {
            if (Entries.Count == 0)
            {
                return;
            }

            // EntryCreated callbacks still run on the background thread (non-blocking to UI)
            foreach (var Entry in Entries)
            {
                EntryCreated?.Invoke(Entry);
            }

            lock (PendingEntriesLock)
            {
                // Keep the unfinished tail out of committed timeline records.
                if (!debug)
                {
                    PendingPreview = partial ? Entries[^1] : null;
                    if (partial)
                        Entries.RemoveAt(Entries.Count - 1);
                }
                Interlocked.Add(ref parsedLines, Entries.Count);
                for (int offset = 0; offset < Entries.Count;)
                {
                    int count = Math.Min(BatchSize - PendingEntries.Count, Entries.Count - offset);
                    for (int i = 0; i < count; i++)
                        PendingEntries.Add(Entries[offset++]);
                    if (PendingEntries.Count == BatchSize)
                    {
                        PendingBatches.Enqueue(PendingEntries);
                        PendingEntries = new();
                    }
                }
                if (!IsFlushScheduled)
                {
                    IsFlushScheduled = true;
                    FlushTimer?.Dispatcher.InvokeAsync(ScheduleFlush);
                }
            }
        }

        /// <summary>
        /// Called by EntriesWindow to notify whether the window is active.
        /// Increases flush frequency when active, decreases when inactive to
        /// reduce UI thread pressure. Immediately flushes all pending entries
        /// when the window is re-activated.
        /// </summary>
        public void SetWindowActive(bool isActive)
        {
            WindowActive = isActive;
            if (FlushTimer != null)
                FlushTimer.Interval = FlushInterval;
            if (isActive)
            {
                // Window re-activated, immediately flush all pending entries
                FlushPendingEntries();
            }
        }

        private void ScheduleFlush()
        {
            if (!IsFlushScheduled)
            {
                return;
            }
            if (FlushTimer != null && !FlushTimer.IsEnabled)
            {
                FlushTimer.Interval = FlushInterval;
                FlushTimer.Start();
            }
        }

        private void OnFlushTimerTick(object? sender, EventArgs e)
        {
            FlushPendingEntries();

            lock (PendingEntriesLock)
            {
                if (PendingBatches.Count > 0 && FlushTimer != null)
                {
                    // Yield between full batches so input and rendering can run.
                    FlushTimer.Interval = TimeSpan.FromMilliseconds(1);
                }
                else if (PendingEntries.Count == 0 && PendingPreview == VisiblePreview)
                {
                    FlushTimer?.Stop();
                    IsFlushScheduled = false;
                }
                else if (FlushTimer != null)
                    FlushTimer.Interval = FlushInterval;
            }
        }

        /// <summary>
        /// Transfers ownership of one pending batch on the UI thread
        /// when the timer ticks or the window becomes active.
        /// </summary>
        private void FlushPendingEntries()
        {
            List<Entry> entriesToPush;
            Entry? preview;
            long generation;
            lock (PendingEntriesLock)
            {
                if (DisplayGeneration != Generation ||
                    (PendingBatches.Count == 0 && PendingEntries.Count == 0 && PendingPreview == VisiblePreview))
                {
                    return;
                }
                generation = Generation;
                if (PendingBatches.Count > 0)
                    entriesToPush = PendingBatches.Dequeue();
                else
                {
                    entriesToPush = PendingEntries;
                    PendingEntries = new();
                }
                preview = PendingBatches.Count == 0 && PendingEntries.Count == 0 ? PendingPreview : null;
            }

            // The timer and activation callbacks already run on the UI thread.
            if (generation == Interlocked.Read(ref Generation))
            {
                var measure = BatchMeasured;
                long start = measure == null ? 0 : Stopwatch.GetTimestamp();
                PushBackEntriesInMainThread(entriesToPush, preview);
                measure?.Invoke(entriesToPush.Count, (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency);
            }
        }

        #endregion

        private void ClearEntries()
        {
            lock (PendingEntriesLock)
            {
                long generation = Interlocked.Increment(ref Generation);
                PendingBatches.Clear();
                PendingEntries.Clear();
                PendingPreview = null;
                IsFlushScheduled = false;
                FlushTimer?.Dispatcher.InvokeAsync(() =>
                {
                    if (generation != Interlocked.Read(ref Generation))
                        return;
                    DisplayGeneration = generation;
                    FlushTimer.Stop();
                    ClearEntriesInMainThread();
                });
            }
        }

        private async Task Update(CancellationToken UpdatingTaskCancellationToken)
        {
            Debug.Assert(this.Reader != null);
            Memory<char> Buffer = new(new char[this.BufferSize]);
            long TotalLength = 0;
            EntryGenerator Generator = new();
            while (!UpdatingTaskCancellationToken.IsCancellationRequested)
            {
                if (TotalLength > this.Reader.BaseStream.Length)
                {
                    ClearEntries();
                    Generator.Clear();
                    var stream = Reader.BaseStream;
                    Reader.Dispose();
                    stream.Position = 0;
                    Reader = new StreamReader(stream, leaveOpen: true);
                    // Recreate the decoder and repeat BOM detection after truncation.
                }
                TotalLength = this.Reader.BaseStream.Length;
                if (!Reader.EndOfStream)
                {
                    // Leave unread data on disk when the UI falls behind.
                    bool throttled;
                    lock (PendingEntriesLock)
                        throttled = PendingBatches.Count * BatchSize >= BacklogLimit;
                    if (throttled)
                    {
                        await Task.Delay(10, UpdatingTaskCancellationToken);
                        continue;
                    }
                    int Length = await Reader.ReadAsync(Buffer, UpdatingTaskCancellationToken);
                    bool preview = Reader.EndOfStream;
                    var entries = Generator.Push(Buffer, Length, preview);
                    PushBackEntries(entries, partial: preview && !Generator.LastFinished);
                }
                else
                {
                    await Task.Delay(Interval, UpdatingTaskCancellationToken);
                }
                await TryGenerateDebugEntries(UpdatingTaskCancellationToken);
            }
        }

        private object IsDebugEntriesRequestedLock = new();
        private bool IsDebugEntriesRequested = false;

        [RelayCommand]
        public void RequestDebugEntries()
        {
            lock(IsDebugEntriesRequestedLock)
            {
                if (!IsDebugEntriesRequested)
                {
                    IsDebugEntriesRequested = true;
                }
            }
        }

        private async Task TryGenerateDebugEntries(CancellationToken token)
        {
            lock (IsDebugEntriesRequestedLock)
            {
                if (!IsDebugEntriesRequested)
                {
                    return;
                }
                IsDebugEntriesRequested = false;
            }
            int FrameRate = 60;
            int Seconds = 20;
            int EntryCountPerOneFrame = 10;
            for (int FrameIndex = 0; FrameIndex < FrameRate * Seconds; FrameIndex++)
            {
                List<Entry> Entries = new();
                for (int Index = 0; Index < EntryCountPerOneFrame; Index++)
                {
                    var Text = $"{DateTime.Now.ToString("[yyyy.MM.dd-hh.mm.ss:fff][0] ") + "{A=" + Index + "}"}";
                    Entries.Add(new Entry(Text));
                }
                PushBackEntries(Entries, debug: true);
                await Task.Delay(1000 / FrameRate, token);
            }
        }
    }
}
