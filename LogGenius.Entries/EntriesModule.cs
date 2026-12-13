using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogGenius.Core;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace LogGenius.Modules.Entries
{
    public partial class EntriesModule : LogGenius.Core.Module<EntriesModule>
    {
        public CollectionViewSource FullEntriesViewSource { get; } = new();

        public CollectionViewSource FilteredEntriesViewSource { get; } = new();

        [ObservableProperty]
        [Setting]
        protected string _FilterPattern = string.Empty;

        [ObservableProperty]
        [Setting]
        private bool _IsCaseSensitive = false;

        [ObservableProperty]
        [Setting]
        private bool _IsRegex = false;

        [ObservableProperty]
        [Setting]
        private ObservableCollection<EntryStyle> _EntryStyles = new();

        [ObservableProperty]
        [Setting]
        private int _MaximumFilteringHighlightTextLength = 256;

        public EntriesModule(Session Session) : base(Session)
        {
            FullEntriesViewSource.Source = Session.Entries;
            FilteredEntriesViewSource.Source = Session.Entries;
            FilteredEntriesViewSource.Filter += OnFiltering;
            Session.EntriesCleared += OnEntriesCleared;
            Session.EntryCreated += OnEntryCreated;
            Session.EntryLocationRequested += LocateEntry;
            EntryMatchingState = new(FilterPattern, IsCaseSensitive, IsRegex);
        }

        private void LocateEntry(Entry entry)
        {
            var manager = LogGenius.Core.Manager.Instance;
            manager.OpenWindow<EntriesWindow>();
            if (manager.GetWindowItem<EntriesWindow>()?.Window is EntriesWindow window)
                window.LocateEntry(entry);
        }

        ~EntriesModule()
        {
            Session.EntriesCleared -= OnEntriesCleared;
            Session.EntryCreated -= OnEntryCreated;
            Session.EntryLocationRequested -= LocateEntry;
        }

        private void OnEntriesCleared()
        {
            results = Array.Empty<bool>();
            lastSnapshotEntry = null;
            if (search != null)
                ApplyFilter(true);
            CancelExcluding();
        }

        private CancellationTokenSource? search;
        private volatile EntryMatchingState EntryMatchingState;
        private bool[] results = Array.Empty<bool>();
        private Entry? lastSnapshotEntry;

        protected override void OnPropertyChanged(PropertyChangedEventArgs args)
        {
            base.OnPropertyChanged(args);
            if (args.PropertyName is nameof(FilterPattern) or nameof(IsCaseSensitive) or nameof(IsRegex))
                ApplyFilter(args.PropertyName != nameof(FilterPattern));
        }

        internal void ApplyFilter(bool immediate)
        {
            // Startup and hosts pumping DispatcherFrame may have no synchronization context.
            if (SynchronizationContext.Current is not DispatcherSynchronizationContext)
            {
                FilteredEntriesViewSource.Dispatcher.InvokeAsync(() => RunFilter(immediate));
                return;
            }
            RunFilter(immediate);
        }

        private async void RunFilter(bool immediate)
        {
            search?.Cancel();
            using var request = new CancellationTokenSource();
            search = request;
            try
            {
                var token = request.Token;
                if (!immediate && !string.IsNullOrEmpty(FilterPattern))
                    await Task.Delay(IsRegex ? 275 : 175, token);
                var state = new EntryMatchingState(FilterPattern, IsCaseSensitive, IsRegex);
                var snapshot = string.IsNullOrEmpty(FilterPattern) ? Array.Empty<Entry>() : Session.Entries.ToArray();
                var matches = new bool[snapshot.Length];
                if (snapshot.Length > 0)
                {
                    await Task.Run(() =>
                    {
                        for (int i = 0; i < snapshot.Length; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            matches[i] = state.Matches(snapshot[i].Text);
                            if (state.TimedOut)
                                break;
                        }
                    }, token);
                }
                token.ThrowIfCancellationRequested();
                results = matches;
                lastSnapshotEntry = snapshot.LastOrDefault();
                EntryMatchingState = state;
                OnPropertyChanged(nameof(AppliedPattern));
                OnPropertyChanged(nameof(FilterLabel));
                FilteredEntriesViewSource.View.Refresh();
                if (state.TimedOut)
                    Serilog.Log.Warning("Filtering paused after a regex timeout. Edit the expression to retry.");
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally
            {
                if (search == request)
                    search = null;
            }
        }

        public string FilterLabel => EntryMatchingState?.TimedOut == true ? "Regex timeout" : "Text Filter:";
        public string AppliedPattern => EntryMatchingState?.FilterPattern ?? string.Empty;

        private void OnFiltering(object sender, FilterEventArgs e)
        {
            if (e.Item is Entry Entry)
            {
                if (ExcludingIndex != null)
                {
                    if (Entry.Line <= ExcludingIndex)
                    {
                        e.Accepted = false;
                        return;
                    }
                }
                // Only the unfinished last row can be replaced after a snapshot.
                var state = EntryMatchingState;
                int index = (int)Entry.Line - 1;
                e.Accepted = !state.TimedOut && !string.IsNullOrEmpty(state.FilterPattern) &&
                    (index >= 0 && (index < results.Length - 1 ||
                        (index == results.Length - 1 && Entry == lastSnapshotEntry))
                    ? results[index] : Entry.GetOrAddMetaData<EntryMatchingMetaData>().Test(Entry, state));
            }
            else
            {
                e.Accepted = false;
            }
        }

        [ObservableProperty]
        public EntryStyle? _CurrentEntryStyle = null;

        [ObservableProperty]
        public EntryStyle _EditableEntryStyle = new();

        public bool IsEditableEntryStyleAvailable => !string.IsNullOrEmpty(EditableEntryStyle.FilterPattern);

        public bool IsEditableEntryStyleAbleToBeAdded => IsEditableEntryStyleAvailable;

        public bool IsEditableEntryStyleAbleToBeApplied => CurrentEntryStyle != null && IsEditableEntryStyleAvailable;

        public bool IsCurrentEntryStyleAbleToBeDeleted => CurrentEntryStyle != null;

        public bool IsCurrentEntryStyleAbleToBeMovedUp => CurrentEntryStyle != null && EntryStyles.IndexOf(CurrentEntryStyle) > 0;

        public bool IsCurrentEntryStyleAbleToBeMovedDown => CurrentEntryStyle != null && EntryStyles.IndexOf(CurrentEntryStyle) >= 0 && EntryStyles.IndexOf(CurrentEntryStyle) < EntryStyles.Count - 1;

        [RelayCommand]
        void EntryStylesSelectionChanged()
        {
            AddEntryStyleCommand.NotifyCanExecuteChanged();
            ApplyEntryStyleCommand.NotifyCanExecuteChanged();
            DeleteCurrentEntryStyleCommand.NotifyCanExecuteChanged();
            MoveUpCurrentEntryStyleCommand.NotifyCanExecuteChanged();
            MoveDownCurrentEntryStyleCommand.NotifyCanExecuteChanged();
            if (CurrentEntryStyle != null)
            {
                EditableEntryStyle = SpawnEntryStyle(CurrentEntryStyle);
            }
        }

        [RelayCommand]
        void FilterPatternTextChanged()
        {
            AddEntryStyleCommand.NotifyCanExecuteChanged();
            ApplyEntryStyleCommand.NotifyCanExecuteChanged();
            DeleteCurrentEntryStyleCommand.NotifyCanExecuteChanged();
            MoveUpCurrentEntryStyleCommand.NotifyCanExecuteChanged();
            MoveDownCurrentEntryStyleCommand.NotifyCanExecuteChanged();
        }

        static public EntryStyle SpawnEntryStyle(EntryStyle Source)
        {
            var JsonSerializerOptions = new JsonSerializerOptions();
            JsonSerializerOptions.IgnoreReadOnlyFields = true;
            JsonSerializerOptions.IgnoreReadOnlyProperties = true;
            var JsonNode = JsonSerializer.SerializeToNode(Source, JsonSerializerOptions);
            return (EntryStyle)JsonSerializer.Deserialize(JsonNode, typeof(EntryStyle), JsonSerializerOptions)!;
        }

        [RelayCommand(CanExecute = nameof(IsEditableEntryStyleAbleToBeAdded))]
        public void AddEntryStyle()
        {
            var NewEntryStyle = SpawnEntryStyle(EditableEntryStyle);
            EntryStyles.Add(NewEntryStyle);
            CurrentEntryStyle = NewEntryStyle;
            EntryStylesSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(IsEditableEntryStyleAbleToBeApplied))]
        public void ApplyEntryStyle()
        {
            var Index = EntryStyles.IndexOf(CurrentEntryStyle!);
            var NewEntryStyle = SpawnEntryStyle(EditableEntryStyle);
            EntryStyles[Index] = NewEntryStyle;
            CurrentEntryStyle = NewEntryStyle;
            EntryStylesSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(IsCurrentEntryStyleAbleToBeDeleted))]
        public void DeleteCurrentEntryStyle()
        {
            var Index = EntryStyles.IndexOf(CurrentEntryStyle!);
            EntryStyles.Remove(CurrentEntryStyle!);
            if (Index <= EntryStyles.Count - 1)
            {
                CurrentEntryStyle = EntryStyles[Index];
            }
            else if (EntryStyles.Count > 0)
            {
                CurrentEntryStyle = EntryStyles[EntryStyles.Count - 1];
            }
            else
            {
                CurrentEntryStyle = null;
            }
            OnPropertyChanged(nameof(CurrentEntryStyle));
            EntryStylesSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(IsCurrentEntryStyleAbleToBeMovedUp))]
        public void MoveUpCurrentEntryStyle()
        {
            var Index = EntryStyles.IndexOf(CurrentEntryStyle!);
            EntryStyles.Move(Index, Index - 1);
            EntryStylesSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(IsCurrentEntryStyleAbleToBeMovedDown))]
        public void MoveDownCurrentEntryStyle()
        {
            var Index = EntryStyles.IndexOf(CurrentEntryStyle!);
            EntryStyles.Move(Index, Index + 1);
            EntryStylesSelectionChanged();
        }

        [RelayCommand]
        void ConfirmHighlightingSettingDialog()
        {
            CurrentEntryStyle = null;
            EditableEntryStyle = new();
            Manager.Instance.SaveSettings();
            FullEntriesViewSource.View.Refresh();
            FilteredEntriesViewSource.View.Refresh();
        }

        [ObservableProperty]
        [Setting]
        private ObservableCollection<string> _FilterPatternSuggestions = new();

        public void UpdateFilterPatternSuggestion(string FilterPattern)
        {
            if (string.IsNullOrWhiteSpace(FilterPattern))
            {
                return;
            }
            var Temporay = FilterPatternSuggestions.ToList();
            Temporay.Remove(FilterPattern);
            Temporay.Insert(0, FilterPattern);
            while (Temporay.Count > 10)
            {
                Temporay.RemoveAt(Temporay.Count - 1);
            }
            FilterPatternSuggestions = new(Temporay);
        }

        [RelayCommand]
        public void DeleteFilterPatternSuggestion(string FilterPattern)
        {
            var Temporay = FilterPatternSuggestions.ToList();
            Temporay.Remove(FilterPattern);
            FilterPatternSuggestions = new(Temporay);
        }

        [RelayCommand]
        void CopyEntriesByDataGrid(DataGrid DataGrid)
        {
            var StringBuilder = new StringBuilder();
            var SelectedItems = new List<Entry>();
            foreach (Entry SelectedItem in DataGrid.SelectedItems)
            {
                SelectedItems.Add(SelectedItem);
            }
            var Comparison = new Comparison<Entry>((Entry A, Entry B) => A.Line.CompareTo(B.Line));
            SelectedItems.Sort(Comparison);
            foreach (Entry SelectedItem in SelectedItems)
            {
                if (SelectedItem is Entry Entry)
                {
                    if (StringBuilder.Length != 0)
                    {
                        StringBuilder.Append(Environment.NewLine);
                    }
                    StringBuilder.Append(Entry.Text);
                }
            }
            Clipboard.SetText(StringBuilder.ToString());
        }

        [RelayCommand]
        void CopyEntriesByDataGridRow(DataGridRow DataGridRow)
        {
            var DataGrid = ModernWpf.VisualTree.FindAscendant<DataGrid>(DataGridRow);
            CopyEntriesByDataGrid(DataGrid);
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsExcluding))]
        private int? _ExcludingIndex = null;

        public bool IsExcluding => ExcludingIndex != null;

        [RelayCommand]
        public void ExcludeExisting()
        {
            if (ExcludingIndex != null)
            {
                return;
            }
            ReexcludeExisting();
        }

        [RelayCommand]
        public void ReexcludeExisting()
        {
            ExcludingIndex = Session.Entries.Count;
            FilteredEntriesViewSource.View.Refresh();
        }

        [RelayCommand]
        public void ExcludeFromEntry(Entry Entry)
        {
            ExcludingIndex = (int)Entry.Line;
            FilteredEntriesViewSource.View.Refresh();
        }

        [RelayCommand]
        public void ExcludeBeforeEntry(Entry Entry)
        {
            if (Entry.Line <= 1)
            {
                CancelExcluding();
                return;
            }
            ExcludingIndex = (int)Entry.Line - 1;
            FilteredEntriesViewSource.View.Refresh();
        }

        [RelayCommand]
        public void CancelExcluding()
        {
            ExcludingIndex = null;
            FilteredEntriesViewSource.View.Refresh();
        }

        private void OnEntryCreated(Entry entry)
        {
            var state = EntryMatchingState;
            if (!string.IsNullOrEmpty(state.FilterPattern))
            {
                bool wasPaused = state.TimedOut;
                entry.GetOrAddMetaData<EntryMatchingMetaData>().Test(entry, state);
                if (!wasPaused && state.TimedOut)
                    FilteredEntriesViewSource.Dispatcher.InvokeAsync(() =>
                    {
                        if (state != EntryMatchingState) return;
                        OnPropertyChanged(nameof(FilterLabel));
                        FilteredEntriesViewSource.View.Refresh();
                    });
            }
        }
    }
}
