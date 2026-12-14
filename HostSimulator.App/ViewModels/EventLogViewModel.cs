using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using HostSimulator.App.Mvvm;
using HostSimulator.Infrastructure.Logging;
using Microsoft.Win32;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Shows application log lines (state-change reasons, errors, info) live, with a case-insensitive
    /// search filter and a save-to-file action. Lines arrive on background threads, are buffered, and
    /// flushed on a timer; the list is capped to keep the UI responsive.
    /// </summary>
    public sealed class EventLogViewModel : ObservableObject
    {
        private const int MaxPending = 20000;
        private const int MaxPerFlush = 1000;

        private readonly ObservableLogger _source;
        private readonly int _maxRows;
        private readonly ConcurrentQueue<LogLine> _pending = new ConcurrentQueue<LogLine>();
        private readonly DispatcherTimer _timer;
        private readonly ICollectionView _view;
        private int _pendingCount;
        private string _filterText = "";
        private bool _autoScroll = true;

        public EventLogViewModel(ObservableLogger source, Dispatcher dispatcher, int maxRows)
        {
            _source = source;
            _maxRows = maxRows < 1 ? 1 : maxRows;
            Lines = new ObservableCollection<LogLine>();

            _view = CollectionViewSource.GetDefaultView(Lines);
            _view.Filter = MatchesFilter;

            ClearCommand = new RelayCommand(() => Lines.Clear());
            SaveCommand = new RelayCommand(Save, () => Lines.Count > 0);

            _source.Logged += OnLogged;

            _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            _timer.Tick += (s, e) => Flush();
            _timer.Start();
        }

        public ObservableCollection<LogLine> Lines { get; }
        public ICollectionView View => _view;

        public ICommand ClearCommand { get; }
        public ICommand SaveCommand { get; }

        public string FilterText
        {
            get { return _filterText; }
            set
            {
                if (SetProperty(ref _filterText, value))
                    _view.Refresh();
            }
        }

        public bool AutoScroll
        {
            get { return _autoScroll; }
            set { SetProperty(ref _autoScroll, value); }
        }

        private bool MatchesFilter(object item)
        {
            if (string.IsNullOrEmpty(_filterText))
                return true;
            var line = item as LogLine;
            if (line == null)
                return false;
            return line.Message.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) >= 0
                || line.Level.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnLogged(object sender, LogLine line)
        {
            if (System.Threading.Interlocked.Increment(ref _pendingCount) > MaxPending)
            {
                System.Threading.Interlocked.Decrement(ref _pendingCount);
                return;
            }
            _pending.Enqueue(line);
        }

        private void Flush()
        {
            var moved = 0;
            while (moved < MaxPerFlush && _pending.TryDequeue(out var line))
            {
                System.Threading.Interlocked.Decrement(ref _pendingCount);
                Lines.Add(line);
                moved++;
            }

            if (moved == 0)
                return;

            var overflow = Lines.Count - _maxRows;
            for (var i = 0; i < overflow; i++)
                Lines.RemoveAt(0);
        }

        private void Save()
        {
            var dialog = new SaveFileDialog
            {
                Title = "로그 저장",
                Filter = "로그 파일 (*.log)|*.log|텍스트 (*.txt)|*.txt|모든 파일 (*.*)|*.*",
                FileName = $"eventlog-{DateTime.Now:yyyyMMdd-HHmmss}.log"
            };
            if (dialog.ShowDialog() != true)
                return;

            var builder = new StringBuilder();
            foreach (var item in _view.Cast<LogLine>())
                builder.AppendLine(item.ToString());

            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(false));
        }

        public void Detach()
        {
            _timer.Stop();
            _source.Logged -= OnLogged;
        }
    }
}
