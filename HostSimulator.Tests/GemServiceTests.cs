using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using Xunit;

namespace HostSimulator.Tests
{
    public class GemServiceTests
    {
        private readonly StubLogger _logger = new StubLogger();

        [Fact]
        public void Constructor_throws_on_null_connectionManager()
        {
            Assert.Throws<ArgumentNullException>(() => new GemService(null, _logger));
        }

        [Fact]
        public void Constructor_throws_on_null_logger()
        {
            var cm = new MockConnectionManager();
            Assert.Throws<ArgumentNullException>(() => new GemService(cm, null));
        }

        [Fact]
        public void Initial_GemState_is_Disabled()
        {
            var cm = new MockConnectionManager();
            using (var sut = new GemService(cm, _logger))
            {
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        [Fact]
        public async Task EstablishCommunication_succeeds_when_Selected_and_COMMACK_0()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                var reply = new SecsMessageData(1, 14, false, msg.SystemByte, commAck);
                return MessageSendResult.Success(reply);
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();

                Assert.True(result);
                Assert.Equal(GemCommunicationState.CommunicationEstablished, sut.GemState);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_not_Selected()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Connected };
            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_COMMACK_nonzero()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 1 }));
                var reply = new SecsMessageData(1, 14, false, msg.SystemByte, commAck);
                return MessageSendResult.Success(reply);
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.NotCommunicating, sut.GemState);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_send_fails()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = _ => MessageSendResult.Error("Connection lost");

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_succeeds_after_EstablishCommunication()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();

                Assert.True(result);
                Assert.Equal(GemCommunicationState.Online, sut.GemState);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_before_EstablishCommunication()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.RequestOnlineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_when_ONLACK_nonzero()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 1 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();

                Assert.False(result);
                Assert.Equal(GemCommunicationState.CommunicationEstablished, sut.GemState);
            }
        }

        [Fact]
        public async Task RequestOffline_succeeds_from_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                if (msg.Stream == 1 && msg.Function == 15)
                {
                    var oflAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 16, false, msg.SystemByte, oflAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                var result = await sut.RequestOfflineAsync();

                Assert.True(result);
                Assert.Equal(GemCommunicationState.Offline, sut.GemState);
            }
        }

        [Fact]
        public async Task RequestOffline_fails_when_not_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOfflineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_succeeds_from_Offline()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                if (msg.Stream == 1 && msg.Function == 15)
                {
                    var oflAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 16, false, msg.SystemByte, oflAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                await sut.RequestOfflineAsync();

                var result = await sut.RequestOnlineAsync();

                Assert.True(result);
                Assert.Equal(GemCommunicationState.Online, sut.GemState);
            }
        }

        [Fact]
        public void GemState_resets_on_disconnect()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Disconnected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));

                Assert.Equal(GemCommunicationState.NotCommunicating, sut.GemState);

                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));

                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        [Fact]
        public void IsCommandAllowed_blocks_data_commands_before_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                Assert.True(sut.IsCommandAllowed(1, 13));
                Assert.False(sut.IsCommandAllowed(2, 41));
                Assert.False(sut.IsCommandAllowed(6, 11));
            }
        }

        [Fact]
        public async Task IsCommandAllowed_allows_all_when_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();

                Assert.True(sut.IsCommandAllowed(2, 41));
                Assert.True(sut.IsCommandAllowed(6, 11));
                Assert.True(sut.IsCommandAllowed(5, 1));
            }
        }

        [Fact]
        public async Task GemStateChanged_event_fires_through_full_lifecycle()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            var stateHistory = new List<GemCommunicationState>();

            using (var sut = new GemService(cm, _logger))
            {
                sut.GemStateChanged += (s, e) => stateHistory.Add(e.NewState);

                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();

                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));

                Assert.Equal(new[]
                {
                    GemCommunicationState.NotCommunicating,
                    GemCommunicationState.CommunicationEstablished,
                    GemCommunicationState.Online,
                    GemCommunicationState.Disabled
                }, stateHistory);
            }
        }

        [Fact]
        public async Task Dispose_prevents_further_operations()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var sut = new GemService(cm, _logger);
            sut.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.EstablishCommunicationAsync());
            await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.RequestOnlineAsync());
            await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.RequestOfflineAsync());
        }

        [Fact]
        public async Task Reconnect_requires_re_establish_communication()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, commAck));
                }
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    var onlAck = SecsItemData.Binary(new byte[] { 0 });
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, onlAck));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                Assert.Equal(GemCommunicationState.Online, sut.GemState);

                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);

                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Disconnected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));
                Assert.Equal(GemCommunicationState.NotCommunicating, sut.GemState);

                await sut.EstablishCommunicationAsync();
                Assert.Equal(GemCommunicationState.CommunicationEstablished, sut.GemState);

                await sut.RequestOnlineAsync();
                Assert.Equal(GemCommunicationState.Online, sut.GemState);
            }
        }

        private class MockConnectionManager : IHsmsConnectionManager
        {
            public ProtocolConnectionState State { get; set; } = ProtocolConnectionState.Disconnected;
            public Func<SecsMessageData, MessageSendResult> SendReplyFactory { get; set; }

            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived;

            public void RaiseStateChanged(StateChangedEventArgs e) => StateChanged?.Invoke(this, e);

            public Task StartAsync(EquipmentProfile profile, CancellationToken cancellationToken = default)
                => Task.CompletedTask;

            public Task StopAsync() => Task.CompletedTask;

            public Task<bool> LinktestAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(true);

            public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
            {
                if (SendReplyFactory != null)
                    return Task.FromResult(SendReplyFactory(message));
                return Task.FromResult(MessageSendResult.NotConnected());
            }

            public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
                => Task.CompletedTask;

            public void Dispose() { }
        }

        private class StubLogger : ILogger
        {
            public void Info(string message) { }
            public void Warn(string message) { }
            public void Error(string message) { }
        }
    }
}
