using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Catalog;
using Xunit;

namespace HostSimulator.Tests
{
    public class MessageCatalogTests
    {
        // Synthetic catalog for behavior tests; RCMD values are test-only because the Interface Specification defines none yet.
        private static EquipmentMessageCatalog TestCatalog()
        {
            return new EquipmentMessageCatalog(
                "Test",
                new[] { new CollectionEventDefinition(4001, "PJ_Queued", true, new ushort[] { 14000 }, "") },
                new[] { new ReportDefinition(14000, new uint[] { 33, 5006 }) },
                new[]
                {
                    new VariableDefinition(33, "PJID", SecsDataFormat.Ascii, "DVVAL"),
                    new VariableDefinition(5006, "Count", SecsDataFormat.U1, "DVVAL")
                },
                new[]
                {
                    new RemoteCommandDefinition("TEST_CMD", new[]
                    {
                        new RemoteCommandParameterDefinition("LOTID", SecsDataFormat.Ascii, true),
                        new RemoteCommandParameterDefinition("QTY", SecsDataFormat.U1, false)
                    })
                },
                new[] { new AlarmDefinition(100, "Door open") },
                new Dictionary<string, bool> { { "S6F11", true } });
        }

        private static SecsMessageData S6F11(uint ceid, params SecsItemData[] reports)
        {
            return new SecsMessageData(6, 11, true, 7, SecsItemData.CreateList(
                SecsItemData.U2(1), SecsItemData.U4(ceid), SecsItemData.CreateList(reports)));
        }

        private static SecsItemData Report(ushort id, params SecsItemData[] values)
        {
            return SecsItemData.CreateList(SecsItemData.U2(id), SecsItemData.CreateList(values));
        }

        private static KeyValuePair<string, SecsItemData> P(string n, SecsItemData v) => new KeyValuePair<string, SecsItemData>(n, v);

        // ---- Event report ----

        [Fact]
        public void EventReport_KnownCeidAndReport_IsInterpreted()
        {
            var msg = S6F11(4001, Report(14000, SecsItemData.Ascii("PJ1"), SecsItemData.U1(3)));
            var r = new MessageInterpreter(TestCatalog()).ParseEventReport(msg);

            Assert.True(r.IsValid);
            Assert.True(r.Value.IsKnownEvent);
            Assert.Equal("PJ_Queued", r.Value.EventName);
            Assert.Equal(new[] { "PJID", "Count" }, r.Value.Reports[0].VariableNames);
        }

        [Fact]
        public void EventReport_UnknownCeid_IsStructurallyValidButNotKnown()
        {
            var r = new MessageInterpreter(TestCatalog()).ParseEventReport(S6F11(9999));
            Assert.True(r.IsValid);
            Assert.False(r.Value.IsKnownEvent);
        }

        [Fact]
        public void EventReport_ValueCountMismatch_IsError()
        {
            var r = new MessageInterpreter(TestCatalog()).ParseEventReport(S6F11(4001, Report(14000, SecsItemData.Ascii("PJ1"))));
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("14000"));
        }

        [Fact]
        public void EventReport_ValueFormatMismatch_IsError()
        {
            var r = new MessageInterpreter(TestCatalog()).ParseEventReport(
                S6F11(4001, Report(14000, SecsItemData.U1(1), SecsItemData.U1(3))));
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("PJID"));
        }

        [Fact]
        public void EventReport_WrongStructure_HasNoValue()
        {
            var bad = new SecsMessageData(6, 11, true, 1, SecsItemData.CreateList(SecsItemData.U2(1)));
            var r = new MessageInterpreter(TestCatalog()).ParseEventReport(bad);
            Assert.Null(r.Value);
            Assert.False(r.IsValid);
        }

        // ---- Alarm report ----

        [Fact]
        public void AlarmReport_SetAndKnown_IsInterpreted()
        {
            var msg = new SecsMessageData(5, 1, true, 1, SecsItemData.CreateList(
                SecsItemData.Binary(new byte[] { 0x82 }), SecsItemData.U2(100), SecsItemData.Ascii("Door open")));
            var r = new MessageInterpreter(TestCatalog()).ParseAlarmReport(msg);

            Assert.True(r.IsValid);
            Assert.True(r.Value.IsSet);
            Assert.Equal(2, r.Value.Category);
            Assert.True(r.Value.IsKnownAlarm);
        }

        [Fact]
        public void AlarmReport_BadAlcd_IsError()
        {
            var msg = new SecsMessageData(5, 1, true, 1, SecsItemData.CreateList(
                SecsItemData.U1(1), SecsItemData.U2(100), SecsItemData.Ascii("x")));
            Assert.False(new MessageInterpreter(TestCatalog()).ParseAlarmReport(msg).IsValid);
        }

        // ---- Remote command ----

        [Fact]
        public void RemoteCommand_Valid_BuildsS2F41()
        {
            var r = new MessageInterpreter(TestCatalog()).BuildRemoteCommand(
                "TEST_CMD", new[] { P("LOTID", SecsItemData.Ascii("L1")), P("QTY", SecsItemData.U1(2)) });

            Assert.True(r.IsValid);
            Assert.Equal(2, r.Value.Stream);
            Assert.Equal(41, r.Value.Function);
            Assert.True(r.Value.WBit);
        }

        [Fact]
        public void RemoteCommand_UnknownRcmd_Hcack1()
        {
            var v = new MessageInterpreter(TestCatalog()).ValidateRemoteCommand(new RemoteCommandRequest("NOPE", null));
            Assert.Equal(1, v.Hcack);
        }

        [Fact]
        public void RemoteCommand_UnknownParameter_Hcack3Cpack1()
        {
            var v = new MessageInterpreter(TestCatalog()).ValidateRemoteCommand(new RemoteCommandRequest(
                "TEST_CMD", new[] { P("LOTID", SecsItemData.Ascii("L1")), P("BAD", SecsItemData.Ascii("x")) }));
            Assert.Equal(3, v.Hcack);
            Assert.Equal(1, v.ParameterErrors.Single(e => e.Name == "BAD").Cpack);
        }

        [Fact]
        public void RemoteCommand_WrongFormat_Cpack3()
        {
            var v = new MessageInterpreter(TestCatalog()).ValidateRemoteCommand(new RemoteCommandRequest(
                "TEST_CMD", new[] { P("LOTID", SecsItemData.U1(1)) }));
            Assert.Equal(3, v.Hcack);
            Assert.Equal(3, v.ParameterErrors.Single().Cpack);
        }

        [Fact]
        public void RemoteCommand_MissingRequired_Hcack3()
        {
            var v = new MessageInterpreter(TestCatalog()).ValidateRemoteCommand(new RemoteCommandRequest("TEST_CMD", null));
            Assert.Equal(3, v.Hcack);
        }

        [Fact]
        public void RemoteCommand_Build_Invalid_ReturnsErrorsNotMessage()
        {
            var r = new MessageInterpreter(TestCatalog()).BuildRemoteCommand("NOPE", null);
            Assert.Null(r.Value);
            Assert.NotEmpty(r.Errors);
        }

        [Fact]
        public void RemoteCommand_ParseRoundTrip()
        {
            var interp = new MessageInterpreter(TestCatalog());
            var built = interp.BuildRemoteCommand("TEST_CMD", new[] { P("LOTID", SecsItemData.Ascii("L1")) }).Value;
            var parsed = interp.ParseRemoteCommand(built);

            Assert.True(parsed.IsValid);
            Assert.Equal("TEST_CMD", parsed.Value.Rcmd);
            Assert.True(interp.ValidateRemoteCommand(parsed.Value).IsValid);
        }

        [Fact]
        public void RemoteCommand_ParseMalformed_IsError()
        {
            var bad = new SecsMessageData(2, 41, true, 1, SecsItemData.Ascii("x"));
            Assert.False(new MessageInterpreter(TestCatalog()).ParseRemoteCommand(bad).IsValid);
        }

        // ---- Auto reply setting ----

        [Fact]
        public void AutoReply_DefaultOff_CanBeToggled()
        {
            var c = TestCatalog();
            Assert.False(c.IsAutoReplyEnabled(5, 1));
            c.SetAutoReply(5, 1, true);
            Assert.True(c.IsAutoReplyEnabled(5, 1));
            c.SetAutoReply(6, 11, false);
            Assert.False(c.IsAutoReplyEnabled(6, 11));
        }

        [Fact]
        public void Catalog_DuplicateCeid_Throws()
        {
            var e = new CollectionEventDefinition(1, "a", true, null, "");
            Assert.Throws<ArgumentException>(() => new EquipmentMessageCatalog(
                "x", new[] { e, e }, null, null, null, null, null));
        }

        // ---- Dispatcher ----

        private sealed class DispatchLogger : ILogger
        {
            public List<string> Lines { get; } = new List<string>();
            public void Info(string m) => Lines.Add("I " + m);
            public void Warn(string m) => Lines.Add("W " + m);
            public void Error(string m) => Lines.Add("E " + m);
        }

        private sealed class ReplyAdapter : IProtocolAdapter
        {
            public List<SecsMessageData> Replies { get; } = new List<SecsMessageData>();
            public ProtocolConnectionState State => ProtocolConnectionState.Selected;
            private EventHandler<StateChangedEventArgs> _stateChanged;
            public event EventHandler<StateChangedEventArgs> StateChanged { add { _stateChanged += value; } remove { _stateChanged -= value; } }
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived { add { } remove { } }
            public Task ConnectAsync(ConnectionParameters p, TimeSpan t, System.Threading.CancellationToken c = default) => Task.CompletedTask;
            public Task DisconnectAsync() => Task.CompletedTask;
            public Task<bool> LinktestAsync(TimeSpan t, System.Threading.CancellationToken c = default) => Task.FromResult(true);
            public Task<MessageSendResult> SendAsync(SecsMessageData m, System.Threading.CancellationToken c = default) => throw new NotSupportedException();
            public Task ReplyAsync(SecsMessageData primary, SecsMessageData reply) { Replies.Add(reply); return Task.CompletedTask; }
            public void Dispose() { }
            public void Receive(SecsMessageData m) => PrimaryMessageReceived?.Invoke(this, new PrimaryMessageReceivedEventArgs(m));
            public void LoseConnection() => _stateChanged?.Invoke(this, new StateChangedEventArgs(
                ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
        }

        // Dispatcher tests drive a real HsmsConnectionManager so the production receive/reply path is covered.
        private static async Task<(HsmsConnectionManager Manager, List<ReplyAdapter> Adapters)> Connect(bool autoReconnect = false)
        {
            var adapters = new List<ReplyAdapter>();
            var manager = new HsmsConnectionManager(
                () => { var a = new ReplyAdapter(); adapters.Add(a); return a; },
                new DispatchLogger());
            await manager.StartAsync(new EquipmentProfile("TestEQ", "127.0.0.1", 5000, true, 0, 45, 1, 5, 10, 5, autoReconnect, 1));
            return (manager, adapters);
        }

        private static SecsMessageData ValidEvent() =>
            S6F11(4001, Report(14000, SecsItemData.Ascii("PJ1"), SecsItemData.U1(3)));

        [Fact]
        public async Task Dispatcher_AutoReplyEnabled_SendsS6F12WithSameSystemByte()
        {
            var (manager, adapters) = await Connect();
            using (manager)
            using (var d = new CatalogMessageDispatcher(manager, TestCatalog(), new DispatchLogger()))
            {
                d.Attach();
                adapters[0].Receive(ValidEvent());

                var reply = Assert.Single(adapters[0].Replies);
                Assert.Equal(6, reply.Stream);
                Assert.Equal(12, reply.Function);
                Assert.Equal(7u, reply.SystemByte);
                Assert.False(reply.WBit);
            }
        }

        [Fact]
        public async Task Dispatcher_KeepsReceivingAfterReconnect()
        {
            var (manager, adapters) = await Connect(autoReconnect: true);
            using (manager)
            using (var d = new CatalogMessageDispatcher(manager, TestCatalog(), new DispatchLogger()))
            {
                d.Attach();
                adapters[0].Receive(ValidEvent());
                adapters[0].LoseConnection();
                for (var i = 0; i < 100 && (adapters.Count < 2 || manager.State != ProtocolConnectionState.Selected); i++)
                    await Task.Delay(100);
                Assert.Equal(2, adapters.Count);
                adapters[1].Receive(ValidEvent());

                Assert.Single(adapters[0].Replies);
                Assert.Single(adapters[1].Replies);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Dispatcher_PartiallyInvalidS6F11_IsNotAcknowledged(bool countMismatch)
        {
            var (manager, adapters) = await Connect();
            var log = new DispatchLogger();
            using (manager)
            {
                var report = countMismatch
                    ? Report(14000, SecsItemData.Ascii("PJ1"))
                    : Report(14000, SecsItemData.U1(1), SecsItemData.U1(3));
                await new CatalogMessageDispatcher(manager, TestCatalog(), log).HandleAsync(S6F11(4001, report));

                Assert.Empty(adapters[0].Replies);
                Assert.Contains(log.Lines, l => l.StartsWith("W "));
            }
        }

        [Fact]
        public async Task Dispatcher_AutoReplyDisabled_SendsNothing()
        {
            var (manager, adapters) = await Connect();
            using (manager)
            {
                var catalog = TestCatalog();
                catalog.SetAutoReply(6, 11, false);
                await new CatalogMessageDispatcher(manager, catalog, new DispatchLogger()).HandleAsync(S6F11(4001));
                Assert.Empty(adapters[0].Replies);
            }
        }

        [Theory]
        [InlineData(99, 1, "S99F1")]
        [InlineData(6, 11, "S6F11")]
        public async Task Dispatcher_UnknownOrMalformed_LoggedNotReplied(int stream, int function, string expected)
        {
            var (manager, adapters) = await Connect();
            var log = new DispatchLogger();
            using (manager)
            {
                await new CatalogMessageDispatcher(manager, TestCatalog(), log)
                    .HandleAsync(new SecsMessageData((byte)stream, (byte)function, true, 3, SecsItemData.Ascii("x")));

                Assert.Empty(adapters[0].Replies);
                Assert.Contains(log.Lines, l => l.StartsWith("W ") && l.Contains(expected));
            }
        }

        [Fact]
        public async Task Dispatcher_AfterDispose_NoLongerReplies()
        {
            var (manager, adapters) = await Connect();
            using (manager)
            {
                var d = new CatalogMessageDispatcher(manager, TestCatalog(), new DispatchLogger());
                d.Attach();
                d.Dispose();
                adapters[0].Receive(ValidEvent());
                Assert.Empty(adapters[0].Replies);
            }
        }

        // ---- JSON repository / real spec catalog ----

        private static string SpecCatalogPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Catalog", "sun2-micron.catalog.json");
        }

        [Fact]
        public void SpecCatalog_LoadsAndResolvesEventsReportsAndVariables()
        {
            var c = new JsonCatalogRepository(SpecCatalogPath()).Load();

            Assert.Equal(155, c.Events.Count);
            Assert.Equal(33, c.Reports.Count);
            Assert.Equal(383, c.Variables.Count);
            Assert.True(c.TryGetEvent(11401, out var ev));
            Assert.Equal("ProcessState", ev.Name);
            Assert.Equal(new ushort[] { 11401 }, ev.ReportIds);
            Assert.True(c.TryGetReport(11401, out var rpt));
            Assert.Equal(new uint[] { 6, 7 }, rpt.VariableIds);
        }

        [Fact]
        public void SpecCatalog_EveryEventReportLinkIsDefined()
        {
            var c = new JsonCatalogRepository(SpecCatalogPath()).Load();
            Assert.All(c.Events.SelectMany(ev => ev.ReportIds), id => Assert.True(c.TryGetReport(id, out _), "RPTID " + id));
        }

        [Fact]
        public void SpecCatalog_Alarms_AreLoadedAndResolveFromS5F1()
        {
            var c = new JsonCatalogRepository(SpecCatalogPath()).Load();

            Assert.Equal(178, c.Alarms.Count);
            Assert.True(c.TryGetAlarm(100, out var alarm));
            Assert.Equal("Too Small Avail Memory", alarm.Text);
            Assert.Equal(6, alarm.Category);
            Assert.True(alarm.Enabled);

            var msg = new SecsMessageData(5, 1, true, 1, SecsItemData.CreateList(
                SecsItemData.Binary(new byte[] { 0x86 }), SecsItemData.U2(100), SecsItemData.Ascii(alarm.Text)));
            Assert.True(new MessageInterpreter(c).ParseAlarmReport(msg).Value.IsKnownAlarm);
        }

        [Fact]
        public void SpecCatalog_S6F11_InterpretsAndRejectsWrongFormat()
        {
            var interpreter = new MessageInterpreter(new JsonCatalogRepository(SpecCatalogPath()).Load());

            var ok = interpreter.ParseEventReport(S6F11(11401, Report(11401, SecsItemData.U1(1), SecsItemData.U1(0))));
            Assert.True(ok.IsValid, string.Join("; ", ok.Errors));
            Assert.False(interpreter.ParseEventReport(
                S6F11(11401, Report(11401, SecsItemData.Ascii("1"), SecsItemData.U1(0)))).IsValid);
        }

        [Fact]
        public void SpecCatalog_EveryReportVariableIsDefined()
        {
            var c = new JsonCatalogRepository(SpecCatalogPath()).Load();
            var missing = c.Reports.SelectMany(r => r.VariableIds.Select(v => new { r.ReportId, Vid = v }))
                .Where(x => !c.TryGetVariable(x.Vid, out _)).ToList();
            // Reported rather than guessed: any VID absent from the workbook must be resolved with the equipment owner.
            Assert.True(missing.Count == 0,
                "Undefined VIDs: " + string.Join(", ", missing.Select(m => $"RPTID {m.ReportId}->VID {m.Vid}")));
        }

        [Fact]
        public void SpecCatalog_RemoteCommandsEmptyUntilSpecProvidesThem()
        {
            var c = new JsonCatalogRepository(SpecCatalogPath()).Load();
            Assert.Empty(c.RemoteCommands);
            Assert.False(c.TryGetRemoteCommand("ANY", out _));
        }

        [Fact]
        public void Repository_MissingFile_Throws()
        {
            Assert.Throws<InvalidDataException>(() => new JsonCatalogRepository(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")).Load());
        }

        [Fact]
        public void Repository_InvalidJson_Throws()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "{ not json");
                Assert.Throws<InvalidDataException>(() => new JsonCatalogRepository(path).Load());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void Repository_UnknownFormat_Throws()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "{\"name\":\"x\",\"variables\":[{\"vid\":1,\"name\":\"a\",\"format\":\"Bogus\",\"classification\":\"SV\"}]}");
                Assert.Throws<InvalidDataException>(() => new JsonCatalogRepository(path).Load());
            }
            finally { File.Delete(path); }
        }
    }
}
