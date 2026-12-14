using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using HostSimulator.App.Mvvm;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Scenarios;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Sends a manually entered SECS-II message. The message is written as JSON (same shape as scenario
    /// messages), parsed by <see cref="SecsMessageJsonReader"/>, and sent through <see cref="IGemService"/>
    /// so the current GEM state policy still applies. Templates cover standard SEMI E5 messages that need
    /// no equipment-specific data.
    /// </summary>
    public sealed class ManualSendViewModel : ObservableObject
    {
        private readonly IHsmsConnectionManager _connection;
        private readonly IGemService _gem;
        private readonly SessionContext _session;

        private string _messageJson = DefaultTemplates()[0].Json;
        private string _status = "";
        private MessageTemplate _selectedTemplate;

        public ManualSendViewModel(IHsmsConnectionManager connection, IGemService gem, SessionContext session)
        {
            _connection = connection;
            _gem = gem;
            _session = session;

            Templates = new ObservableCollection<MessageTemplate>(DefaultTemplates());
            SendCommand = new AsyncRelayCommand(SendAsync, CanSend);
        }

        public ObservableCollection<MessageTemplate> Templates { get; }

        public ICommand SendCommand { get; }

        public MessageTemplate SelectedTemplate
        {
            get { return _selectedTemplate; }
            set
            {
                if (SetProperty(ref _selectedTemplate, value) && value != null)
                    MessageJson = value.Json;
            }
        }

        public string MessageJson
        {
            get { return _messageJson; }
            set
            {
                if (SetProperty(ref _messageJson, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public string Status
        {
            get { return _status; }
            private set { SetProperty(ref _status, value); }
        }

        private bool CanSend()
        {
            return _connection.State == ProtocolConnectionState.Selected
                && !_session.IsScenarioRunning
                && !string.IsNullOrWhiteSpace(_messageJson);
        }

        private async Task SendAsync()
        {
            SecsMessageData message;
            try
            {
                message = SecsMessageJsonReader.Read(_messageJson);
            }
            catch (ArgumentException ex)
            {
                Status = "메시지 형식 오류: " + ex.Message;
                return;
            }

            Status = $"S{message.Stream}F{message.Function} 전송 중...";
            var result = await _gem.SendAsync(message, CancellationToken.None).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                Status = $"전송 실패: {result}";
                return;
            }

            Status = message.WBit && result.Reply != null
                ? $"전송 성공. 응답: {result.Reply.ToHeaderString()}"
                : "전송 성공 (응답 불필요).";
        }

        private static List<MessageTemplate> DefaultTemplates()
        {
            return new List<MessageTemplate>
            {
                new MessageTemplate("S1F1 Are You There (W)",
                    "{ \"stream\": 1, \"function\": 1, \"wBit\": true }"),
                new MessageTemplate("S1F13 Establish Communication (W)",
                    "{ \"stream\": 1, \"function\": 13, \"wBit\": true, \"item\": { \"format\": \"List\", \"items\": [] } }"),
                new MessageTemplate("S1F17 Request ONLINE (W)",
                    "{ \"stream\": 1, \"function\": 17, \"wBit\": true }"),
                new MessageTemplate("S1F15 Request OFFLINE (W)",
                    "{ \"stream\": 1, \"function\": 15, \"wBit\": true }"),
                new MessageTemplate("S2F41 Host Command (W) - RCMD 편집 필요",
                    "{\n  \"stream\": 2,\n  \"function\": 41,\n  \"wBit\": true,\n  \"item\": {\n    \"format\": \"List\",\n    \"items\": [\n      { \"format\": \"Ascii\", \"value\": \"REPLACE_WITH_RCMD\" },\n      { \"format\": \"List\", \"items\": [] }\n    ]\n  }\n}")
            };
        }

        public sealed class MessageTemplate
        {
            public MessageTemplate(string name, string json)
            {
                Name = name;
                Json = json;
            }

            public string Name { get; }
            public string Json { get; }
            public override string ToString() => Name;
        }
    }
}
