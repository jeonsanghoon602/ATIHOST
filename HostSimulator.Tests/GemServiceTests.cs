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

        private static SecsItemData MakeCommAckItem(byte commAck)
        {
            return SecsItemData.CreateList(
                SecsItemData.Binary(new byte[] { commAck }),
                SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")));
        }

        private static Func<SecsMessageData, MessageSendResult> StandardReplyFactory()
        {
            return msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                if (msg.Stream == 1 && msg.Function == 15)
                    return MessageSendResult.Success(new SecsMessageData(1, 16, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                return MessageSendResult.Error("Unexpected");
            };
        }

        #region Constructor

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

        #endregion

        #region EstablishCommunication

        [Fact]
        public async Task EstablishCommunication_succeeds_when_Selected_and_COMMACK_0()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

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
                MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(1)));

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

        #endregion

        #region RequestOnline

        [Fact]
        public async Task RequestOnline_succeeds_after_EstablishCommunication()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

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
        public async Task RequestOnline_fails_when_ONLACK_1_not_allowed()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 1 })));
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
        public async Task RequestOnline_succeeds_from_Offline()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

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

        #endregion

        #region RequestOffline

        [Fact]
        public async Task RequestOffline_succeeds_from_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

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
            cm.SendReplyFactory = StandardReplyFactory();

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOfflineAsync();
                Assert.False(result);
            }
        }

        #endregion

        #region State events and disconnect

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
            cm.SendReplyFactory = StandardReplyFactory();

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
            cm.SendReplyFactory = StandardReplyFactory();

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
            cm.SendReplyFactory = StandardReplyFactory();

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

        #endregion

        #region Fix 1 — Strict ACK parsing and S/F validation

        [Fact]
        public async Task EstablishCommunication_fails_when_reply_is_wrong_SF()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(2, 42, false, msg.SystemByte, MakeCommAckItem(0)));

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_reply_item_is_null()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, null));

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_reply_item_is_empty_list()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, SecsItemData.CreateList()));

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_COMMACK_is_Ascii()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badAck = SecsItemData.CreateList(
                    SecsItemData.Ascii("0"),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badAck));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_COMMACK_is_U1_not_Binary()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badAck = SecsItemData.CreateList(
                    SecsItemData.U1(0),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badAck));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_COMMACK_is_empty_Binary()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badAck = SecsItemData.CreateList(
                    SecsItemData.Binary(Array.Empty<byte>()),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badAck));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_reply_item_is_not_list()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_when_reply_is_wrong_SF()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                return MessageSendResult.Success(new SecsMessageData(2, 0, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_when_reply_item_is_null()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, null));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_when_ONLACK_is_Ascii()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Ascii("0")));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOffline_fails_when_reply_is_wrong_SF()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                return MessageSendResult.Success(new SecsMessageData(9, 0, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                var result = await sut.RequestOfflineAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task RequestOffline_fails_when_OFLACK_is_null_item()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                return MessageSendResult.Success(new SecsMessageData(1, 16, false, msg.SystemByte, null));
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                var result = await sut.RequestOfflineAsync();
                Assert.False(result);
            }
        }

        #endregion

        #region Fix 2 — HSMS disconnect during async ACK check

        [Fact]
        public async Task EstablishCommunication_fails_when_HSMS_disconnects_during_send()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                cm.State = ProtocolConnectionState.Disconnected;
                cm.RaiseStateChanged(new StateChangedEventArgs(
                    ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        [Fact]
        public async Task RequestOnline_fails_when_HSMS_disconnects_during_send()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                {
                    cm.State = ProtocolConnectionState.Disconnected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                var result = await sut.RequestOnlineAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        [Fact]
        public async Task RequestOffline_fails_when_HSMS_disconnects_during_send()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                if (msg.Stream == 1 && msg.Function == 15)
                {
                    cm.State = ProtocolConnectionState.Disconnected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
                    return MessageSendResult.Success(new SecsMessageData(1, 16, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                var result = await sut.RequestOfflineAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.Disabled, sut.GemState);
            }
        }

        #endregion

        #region Fix 3 — Command gating enforced on SendAsync

        [Fact]
        public async Task SendAsync_blocks_data_command_when_not_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();

                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await sut.SendAsync(s2f41);

                Assert.False(result.IsSuccess);
                Assert.Equal(MessageSendStatus.Error, result.Status);
                Assert.Contains("not allowed", result.ErrorMessage);
            }
        }

        [Fact]
        public async Task SendAsync_allows_data_command_when_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                if (msg.Stream == 2 && msg.Function == 41)
                    return MessageSendResult.Success(new SecsMessageData(2, 42, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 0 })));
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();

                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await sut.SendAsync(s2f41);

                Assert.True(result.IsSuccess);
            }
        }

        [Fact]
        public async Task SendAsync_allows_S1F13_even_when_Disabled()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));

            using (var sut = new GemService(cm, _logger))
            {
                var s1f13 = new SecsMessageData(1, 13, true, 100, SecsItemData.CreateList());
                var result = await sut.SendAsync(s1f13);

                Assert.True(result.IsSuccess);
            }
        }

        [Fact]
        public async Task SendAsync_blocks_S6F11_when_Offline()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                await sut.RequestOfflineAsync();

                var s6f11 = new SecsMessageData(6, 11, true, 200, null);
                var result = await sut.SendAsync(s6f11);

                Assert.False(result.IsSuccess);
                Assert.Contains("not allowed", result.ErrorMessage);
            }
        }

        [Fact]
        public void SendAsync_throws_on_null_message()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                Assert.ThrowsAsync<ArgumentNullException>(() => sut.SendAsync(null));
            }
        }

        [Fact]
        public void SendAsync_throws_when_disposed()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var sut = new GemService(cm, _logger);
            sut.Dispose();

            var msg = new SecsMessageData(2, 41, true, 100, null);
            Assert.ThrowsAsync<ObjectDisposedException>(() => sut.SendAsync(msg));
        }

        #endregion

        #region Fix 4 — ONLACK=2 Already Online

        [Fact]
        public async Task RequestOnline_succeeds_when_ONLACK_2_already_online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 2 })));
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
        public async Task RequestOnline_ONLACK_0_and_2_both_reach_Online_state()
        {
            foreach (byte ack in new byte[] { 0, 2 })
            {
                var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
                cm.SendReplyFactory = msg =>
                {
                    if (msg.Stream == 1 && msg.Function == 13)
                        return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                    if (msg.Stream == 1 && msg.Function == 17)
                        return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { ack })));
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
        }

        [Fact]
        public async Task RequestOnline_unknown_ONLACK_3_is_rejected()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                if (msg.Stream == 1 && msg.Function == 17)
                    return MessageSendResult.Success(new SecsMessageData(1, 18, false, msg.SystemByte, SecsItemData.Binary(new byte[] { 3 })));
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

        #endregion

        #region Fix 5 — S1F14 structure validation (second child must be list)

        [Fact]
        public async Task EstablishCommunication_fails_when_S1F14_has_only_one_child()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_S1F14_second_child_is_not_list()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.Ascii("NotAList"));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_S1F14_has_three_children()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")),
                    SecsItemData.Ascii("Extra"));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_COMMACK_Binary_oversized()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0, 0 }),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.Ascii("SOFTREV")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        #endregion

        #region Fix 6 — Connection generation prevents stale ACK

        [Fact]
        public async Task EstablishCommunication_fails_when_connection_reconnects_during_send()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13)
                {
                    cm.State = ProtocolConnectionState.Disconnected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));

                    cm.State = ProtocolConnectionState.Selected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Disconnected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));

                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        #endregion

        #region Fix 7 — SendAsync adapter not called when gated

        [Fact]
        public async Task SendAsync_does_not_call_adapter_when_blocked()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var adapterCallCount = 0;
            cm.SendReplyFactory = msg =>
            {
                adapterCallCount++;
                return MessageSendResult.Success(new SecsMessageData(2, 42, false, msg.SystemByte, null));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await sut.SendAsync(s2f41);

                Assert.False(result.IsSuccess);
                Assert.Equal(0, adapterCallCount);
            }
        }

        #endregion

        #region Fix 8 — ReplyAsync

        [Fact]
        public async Task ReplyAsync_delegates_to_connection_manager()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var replyCalled = false;
            cm.ReplyAction = (primary, reply) => replyCalled = true;

            using (var sut = new GemService(cm, _logger))
            {
                var primary = new SecsMessageData(1, 13, true, 100, null);
                var reply = new SecsMessageData(1, 14, false, 100, MakeCommAckItem(0));
                await sut.ReplyAsync(primary, reply);

                Assert.True(replyCalled);
            }
        }

        [Fact]
        public void ReplyAsync_throws_on_null_primaryMessage()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                var reply = new SecsMessageData(1, 14, false, 100, null);
                Assert.ThrowsAsync<ArgumentNullException>(() => sut.ReplyAsync(null, reply));
            }
        }

        [Fact]
        public void ReplyAsync_throws_on_null_replyMessage()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            using (var sut = new GemService(cm, _logger))
            {
                var primary = new SecsMessageData(1, 13, true, 100, null);
                Assert.ThrowsAsync<ArgumentNullException>(() => sut.ReplyAsync(primary, null));
            }
        }

        [Fact]
        public void ReplyAsync_throws_when_disposed()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var sut = new GemService(cm, _logger);
            sut.Dispose();

            var primary = new SecsMessageData(1, 13, true, 100, null);
            var reply = new SecsMessageData(1, 14, false, 100, null);
            Assert.ThrowsAsync<ObjectDisposedException>(() => sut.ReplyAsync(primary, reply));
        }

        #endregion

        #region Fix 9 — S1F14 inner list MDLN/SOFTREV validation

        [Fact]
        public async Task EstablishCommunication_fails_when_inner_list_empty()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.CreateList());
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_inner_list_has_one_child()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_MDLN_is_not_Ascii()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 1 }), SecsItemData.Ascii("SOFTREV")));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        [Fact]
        public async Task EstablishCommunication_fails_when_SOFTREV_is_not_Ascii()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
            {
                var badItem = SecsItemData.CreateList(
                    SecsItemData.Binary(new byte[] { 0 }),
                    SecsItemData.CreateList(SecsItemData.Ascii("MDLN"), SecsItemData.U1(1)));
                return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, badItem));
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
            }
        }

        #endregion

        #region Fix 10 — Atomic verify + transition rejects stale generation

        [Fact]
        public async Task EstablishCommunication_fails_when_generation_changes_during_send()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            var firstCall = true;
            cm.SendReplyFactory = msg =>
            {
                if (msg.Stream == 1 && msg.Function == 13 && firstCall)
                {
                    firstCall = false;
                    cm.State = ProtocolConnectionState.Disconnected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Selected, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
                    cm.State = ProtocolConnectionState.Selected;
                    cm.RaiseStateChanged(new StateChangedEventArgs(
                        ProtocolConnectionState.Disconnected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));
                    return MessageSendResult.Success(new SecsMessageData(1, 14, false, msg.SystemByte, MakeCommAckItem(0)));
                }
                return MessageSendResult.Error("Unexpected");
            };

            using (var sut = new GemService(cm, _logger))
            {
                var result = await sut.EstablishCommunicationAsync();
                Assert.False(result);
                Assert.Equal(GemCommunicationState.NotCommunicating, sut.GemState);
            }
        }

        #endregion

        #region Fix 11 — Command gate on IHsmsConnectionManager

        [Fact]
        public void GemService_sets_command_gate_on_connection_manager()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            Assert.Null(cm.CommandGate);

            using (var sut = new GemService(cm, _logger))
            {
                Assert.NotNull(cm.CommandGate);
                Assert.True(cm.CommandGate(1, 13));
                Assert.False(cm.CommandGate(2, 41));
            }

            Assert.Null(cm.CommandGate);
        }

        [Fact]
        public async Task ConnectionManager_SendAsync_blocked_by_command_gate()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = msg =>
                MessageSendResult.Success(new SecsMessageData(2, 42, false, msg.SystemByte, null));

            using (var sut = new GemService(cm, _logger))
            {
                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await cm.SendAsync(s2f41);

                Assert.False(result.IsSuccess);
                Assert.Contains("blocked", result.ErrorMessage);
                Assert.Equal(0, cm.SendCallCount);
            }
        }

        [Fact]
        public async Task ConnectionManager_SendAsync_allowed_through_gate_when_Online()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();

                cm.SendReplyFactory = msg =>
                    MessageSendResult.Success(new SecsMessageData(2, 42, false, msg.SystemByte, null));

                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await cm.SendAsync(s2f41);

                Assert.True(result.IsSuccess);
            }
        }

        [Fact]
        public async Task Dispose_resets_gate_so_data_commands_blocked_after_reconnect()
        {
            var cm = new MockConnectionManager { State = ProtocolConnectionState.Selected };
            cm.SendReplyFactory = StandardReplyFactory();

            using (var sut = new GemService(cm, _logger))
            {
                await sut.EstablishCommunicationAsync();
                await sut.RequestOnlineAsync();
                Assert.NotNull(cm.CommandGate);
            }

            Assert.Null(cm.CommandGate);

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await cm.SendAsync(s2f41);

            Assert.False(result.IsSuccess);
            Assert.Contains("blocked", result.ErrorMessage);
        }

        #endregion

        #region Test infrastructure

        private class MockConnectionManager : IHsmsConnectionManager, ICommandGateRegistration
        {
            public ProtocolConnectionState State { get; set; } = ProtocolConnectionState.Disconnected;
            public Func<byte, byte, bool> CommandGate { get; private set; }

            void ICommandGateRegistration.RegisterCommandGate(Func<byte, byte, bool> gate)
            {
                CommandGate = gate;
            }
            public Func<SecsMessageData, MessageSendResult> SendReplyFactory { get; set; }
            public Action<SecsMessageData, SecsMessageData> ReplyAction { get; set; }
            public int SendCallCount { get; private set; }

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
                var gate = CommandGate;
                bool allowed = gate != null
                    ? gate(message.Stream, message.Function)
                    : IsAlwaysAllowed(message.Stream, message.Function);
                if (!allowed)
                {
                    return Task.FromResult(MessageSendResult.Error(
                        $"Command S{message.Stream}F{message.Function} blocked by command gate"));
                }

                SendCallCount++;
                if (SendReplyFactory != null)
                    return Task.FromResult(SendReplyFactory(message));
                return Task.FromResult(MessageSendResult.NotConnected());
            }

            private static bool IsAlwaysAllowed(byte stream, byte function)
            {
                if (stream == 1 && (function == 13 || function == 14)) return true;
                if (stream == 1 && (function == 17 || function == 18)) return true;
                if (stream == 1 && (function == 15 || function == 16)) return true;
                if (stream == 1 && (function == 1 || function == 2)) return true;
                if (stream == 9) return true;
                return false;
            }

            public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
            {
                ReplyAction?.Invoke(primaryMessage, replyMessage);
                return Task.CompletedTask;
            }

            public void Dispose() { }
        }

        private class StubLogger : ILogger
        {
            public void Info(string message) { }
            public void Warn(string message) { }
            public void Error(string message) { }
        }

        #endregion
    }
}
