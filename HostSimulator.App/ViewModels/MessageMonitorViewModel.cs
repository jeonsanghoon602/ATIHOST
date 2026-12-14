using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using HostSimulator.App.Mvvm;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Shows sent and received SECS-II messages live. Messages arrive on communication threads, are
    /// buffered in a lock-free queue, and are flushed to the bound collection in batches on a timer so
    /// a burst of traffic cannot flood the dispatcher. The collection is capped so a long session keeps
    /// the UI responsive; older rows are dropped. The list is UI-virtualized in XAML.
    /// </summary>
    public sealed class MessageMonitorViewModel : ObservableObject
    {
        private const int MaxPending = 20000;
        private const int MaxPerFlush = 1000;

        private readonly ObservableMessageLogger _source;
        private readonly int _maxRows;
        private readonly ConcurrentQueue<MessageLogEntry> _pending = new ConcurrentQueue<MessageLogEntry>();
        private readonly DispatcherTimer _timer;
        private int _pendingCount;
        private long _droppedCount;
        private bool _isPaused;
        private bool _autoScroll = true;
        private MessageRow _selected;

        public MessageMonitorViewModel(ObservableMessageLogger source, Dispatcher dispatcher, int maxRows)
        {
            _source = source;
            _maxRows = maxRows < 1 ? 1 : maxRows;
            Messages = new ObservableCollection<MessageRow>();

            ClearCommand = new RelayCommand(Clear);
            TogglePauseCommand = new RelayCommand(() => IsPaused = !IsPaused);

            _source.MessageLogged += OnMessageLogged;

            _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _timer.Tick += (s, e) => Flush();
            _timer.Start();
        }

        public ObservableCollection<MessageRow> Messages { get; }

        public ICommand ClearCommand { get; }
        public ICommand TogglePauseCommand { get; }

        public bool IsPaused
        {
            get { return _isPaused; }
            set
            {
                if (SetProperty(ref _isPaused, value))
                    OnPropertyChanged(nameof(PauseLabel));
            }
        }

        public string PauseLabel => _isPaused ? "재개" : "일시정지";

        public bool AutoScroll
        {
            get { return _autoScroll; }
            set { SetProperty(ref _autoScroll, value); }
        }

        public MessageRow Selected
        {
            get { return _selected; }
            set { SetProperty(ref _selected, value); }
        }

        public string CountSummary => _droppedCount > 0
            ? $"{Messages.Count} / 최대 {_maxRows} (오래된 {_droppedCount}건 제외)"
            : $"{Messages.Count} / 최대 {_maxRows}";

        private void OnMessageLogged(object sender, MessageLogEntry entry)
        {
            // Runs on a communication thread: only enqueue here. The timer moves rows to the UI.
            if (System.Threading.Interlocked.Increment(ref _pendingCount) > MaxPending)
            {
                System.Threading.Interlocked.Decrement(ref _pendingCount);
                System.Threading.Interlocked.Increment(ref _droppedCount);
                return;
            }
            _pending.Enqueue(entry);
        }

        private void Flush()
        {
            if (_isPaused)
                return;

            var moved = 0;
            while (moved < MaxPerFlush && _pending.TryDequeue(out var entry))
            {
                System.Threading.Interlocked.Decrement(ref _pendingCount);
                Messages.Add(new MessageRow(entry));
                moved++;
            }

            if (moved == 0)
                return;

            var overflow = Messages.Count - _maxRows;
            for (var i = 0; i < overflow; i++)
            {
                Messages.RemoveAt(0);
                _droppedCount++;
            }

            OnPropertyChanged(nameof(CountSummary));
        }

        private void Clear()
        {
            Messages.Clear();
            _droppedCount = 0;
            OnPropertyChanged(nameof(CountSummary));
        }

        public void Detach()
        {
            _timer.Stop();
            _source.MessageLogged -= OnMessageLogged;
        }
    }
}
