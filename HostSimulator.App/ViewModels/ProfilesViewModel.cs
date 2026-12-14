using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using HostSimulator.App.Mvvm;
using HostSimulator.Domain;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Lists Equipment Profiles from the JSON repository and lets the user select, edit, add, save and
    /// delete them. The selected profile is published to <see cref="SessionContext"/> for Connect and
    /// scenario runs. Saving validates through <see cref="EquipmentProfile"/> and reports any errors.
    /// </summary>
    public sealed class ProfilesViewModel : ObservableObject
    {
        private readonly IProfileRepository _repository;
        private readonly SessionContext _session;

        private EquipmentProfile _selected;
        private string _status = "";

        private string _profileName = "";
        private string _ipAddress = "127.0.0.1";
        private int _port = 5000;
        private bool _isActive = true;
        private int _deviceId;
        private int _t3 = 45, _t5 = 10, _t6 = 5, _t7 = 10, _t8 = 5;
        private bool _autoReconnect;
        private int _reconnectIntervalSeconds = 10;

        public ProfilesViewModel(IProfileRepository repository, SessionContext session)
        {
            _repository = repository;
            _session = session;

            Profiles = new ObservableCollection<EquipmentProfile>();
            ReloadCommand = new RelayCommand(Reload);
            NewCommand = new RelayCommand(NewProfile);
            SaveCommand = new RelayCommand(Save, () => !string.IsNullOrWhiteSpace(ProfileName));
            DeleteCommand = new RelayCommand(Delete, () => _selected != null);

            Reload();
        }

        public ObservableCollection<EquipmentProfile> Profiles { get; }

        public ICommand ReloadCommand { get; }
        public ICommand NewCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand DeleteCommand { get; }

        public EquipmentProfile Selected
        {
            get { return _selected; }
            set
            {
                if (SetProperty(ref _selected, value))
                {
                    if (value != null)
                        LoadIntoForm(value);
                    // Always mirror the selection, including null, so Connect/Scenario can never use a
                    // profile that is no longer selected (last one deleted, or a new one being composed).
                    _session.SelectedProfile = value;
                }
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string ProfileName { get { return _profileName; } set { if (SetProperty(ref _profileName, value)) CommandManager.InvalidateRequerySuggested(); } }
        public string IpAddress { get { return _ipAddress; } set { SetProperty(ref _ipAddress, value); } }
        public int Port { get { return _port; } set { SetProperty(ref _port, value); } }
        public bool IsActive { get { return _isActive; } set { SetProperty(ref _isActive, value); } }
        public int DeviceId { get { return _deviceId; } set { SetProperty(ref _deviceId, value); } }
        public int T3 { get { return _t3; } set { SetProperty(ref _t3, value); } }
        public int T5 { get { return _t5; } set { SetProperty(ref _t5, value); } }
        public int T6 { get { return _t6; } set { SetProperty(ref _t6, value); } }
        public int T7 { get { return _t7; } set { SetProperty(ref _t7, value); } }
        public int T8 { get { return _t8; } set { SetProperty(ref _t8, value); } }
        public bool AutoReconnect { get { return _autoReconnect; } set { SetProperty(ref _autoReconnect, value); } }
        public int ReconnectIntervalSeconds { get { return _reconnectIntervalSeconds; } set { SetProperty(ref _reconnectIntervalSeconds, value); } }

        public string Status { get { return _status; } private set { SetProperty(ref _status, value); } }

        private void Reload()
        {
            var previous = _selected?.ProfileName;
            Profiles.Clear();
            try
            {
                foreach (var profile in _repository.LoadAll())
                    Profiles.Add(profile);
                Status = $"{Profiles.Count}개 Profile을 읽었습니다.";
            }
            catch (Exception ex)
            {
                Status = "Profile 읽기 실패: " + ex.Message;
            }

            var restore = previous != null
                ? Profiles.FirstOrDefault(p => string.Equals(p.ProfileName, previous, StringComparison.OrdinalIgnoreCase))
                : null;
            Selected = restore ?? Profiles.FirstOrDefault();
        }

        private void NewProfile()
        {
            // Clear the selection (and the shared profile) so Connect/Scenario are blocked until the
            // new profile is saved; then prime the form with defaults.
            Selected = null;
            ProfileName = "";
            IpAddress = "127.0.0.1";
            Port = 5000;
            IsActive = true;
            DeviceId = 0;
            T3 = 45; T5 = 10; T6 = 5; T7 = 10; T8 = 5;
            AutoReconnect = false;
            ReconnectIntervalSeconds = 10;
            Status = "새 Profile을 입력한 뒤 저장하세요.";
            CommandManager.InvalidateRequerySuggested();
        }

        private void Save()
        {
            EquipmentProfile profile;
            try
            {
                profile = new EquipmentProfile(
                    ProfileName, IpAddress, Port, IsActive, DeviceId, T3, T5, T6, T7, T8, AutoReconnect, ReconnectIntervalSeconds);
            }
            catch (ProfileValidationException ex)
            {
                Status = "검증 오류: " + string.Join(" / ", ex.Errors);
                return;
            }

            try
            {
                _repository.Save(profile);
            }
            catch (Exception ex)
            {
                Status = "저장 실패: " + ex.Message;
                return;
            }

            Status = $"'{profile.ProfileName}' 저장됨.";
            Reload();
            Selected = Profiles.FirstOrDefault(p =>
                string.Equals(p.ProfileName, profile.ProfileName, StringComparison.OrdinalIgnoreCase));
        }

        private void Delete()
        {
            if (_selected == null)
                return;

            var remaining = Profiles.Where(p => !ReferenceEquals(p, _selected)).ToList();
            try
            {
                _repository.SaveAll(remaining);
            }
            catch (Exception ex)
            {
                Status = "삭제 실패: " + ex.Message;
                return;
            }

            Status = $"'{_selected.ProfileName}' 삭제됨.";
            Reload();
        }

        private void LoadIntoForm(EquipmentProfile p)
        {
            ProfileName = p.ProfileName;
            IpAddress = p.IpAddress;
            Port = p.Port;
            IsActive = p.IsActive;
            DeviceId = p.DeviceId;
            T3 = p.T3; T5 = p.T5; T6 = p.T6; T7 = p.T7; T8 = p.T8;
            AutoReconnect = p.AutoReconnect;
            ReconnectIntervalSeconds = p.ReconnectIntervalSeconds;
        }
    }
}
