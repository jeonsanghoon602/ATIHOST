using System.Windows.Input;
using HostSimulator.App.Mvvm;
using HostSimulator.Domain;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// State shared across the panels: the profile the user selected and whether a scenario is
    /// running. Changing either re-queries all commands so, for example, manual Connect is disabled
    /// while a scenario owns the connection.
    /// </summary>
    public sealed class SessionContext : ObservableObject
    {
        private EquipmentProfile _selectedProfile;
        private bool _isScenarioRunning;

        public EquipmentProfile SelectedProfile
        {
            get { return _selectedProfile; }
            set
            {
                if (SetProperty(ref _selectedProfile, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsScenarioRunning
        {
            get { return _isScenarioRunning; }
            set
            {
                if (SetProperty(ref _isScenarioRunning, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }
    }
}
