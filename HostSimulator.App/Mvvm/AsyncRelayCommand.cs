using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace HostSimulator.App.Mvvm
{
    /// <summary>
    /// An <see cref="ICommand"/> that runs an async handler without blocking the UI thread and
    /// disables itself while the handler is running, so one action cannot be started twice.
    /// </summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        private readonly Func<Task> _execute;
        private readonly Func<bool> _canExecute;
        private bool _isRunning;

        public AsyncRelayCommand(Func<Task> execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public bool IsRunning
        {
            get { return _isRunning; }
            private set
            {
                if (_isRunning == value) return;
                _isRunning = value;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter)
        {
            return !_isRunning && (_canExecute == null || _canExecute());
        }

        public async void Execute(object parameter)
        {
            if (!CanExecute(parameter))
                return;

            IsRunning = true;
            try
            {
                await _execute().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // A command must never crash the app; surface the error and keep running.
                MessageBox.Show(ex.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsRunning = false;
            }
        }
    }
}
