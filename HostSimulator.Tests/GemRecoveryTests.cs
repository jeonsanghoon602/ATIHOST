using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Catalog;
using HostSimulator.Protocol;
using Xunit;

namespace HostSimulator.Tests
{
    public class GemRecoveryTests
    {
        private sealed class ListLogger : ILogger
        {
            public ConcurrentQueue<string> Lines { get; } = new ConcurrentQueue<string>();
            public void Info(string message) => Lines.Enqueue("I " + message);
            public void Warn(string message) => Lines.Enqueue("W " + message);
            public void Error(string message) => Lines.Enqueue("E " + message);
        }

        private sealed class FakeAdapter : IProtocolAdapter
        {
            public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived { add { } remove { } }
            public ConcurrentQueue<SecsMessageData> Sent { get; } = new ConcurrentQueue<SecsMessageData>();
            public ConcurrentQueue<SecsMessageData> Replies { get; } = new ConcurrentQueue<SecsMessageData>();
            public byte CommAck { get; set; }
            /// <summary>Raises an equipment S1F13 while the host's own S1F13 is still waiting for S1F14.</summary>
            public bool CrossEstablish { get; set; }

            public Task ConnectAsync(ConnectionParameters p, TimeSpan t, CancellationToken c = default)
            {
                Raise(ProtocolConnectionState.Connecting, StateChangeReason.UserRequest);
                Raise(ProtocolConnectionState.Connected, StateChangeReason.ConnectionEstablished);
                Raise(ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted);
                return Task.CompletedTask;
            }

            public void Raise(ProtocolConnectionState state, StateChangeReason reason)
            {
                var previous = State;
                State = state;
                StateChanged?.Invoke(this, new StateChangedEventArgs(previous, state, reason));
            }

            public void Receive(SecsMessageData m) => PrimaryMessageReceived?.Invoke(this, new PrimaryMessageReceivedEventArgs(m));
            public Task DisconnectAsync() => Task.CompletedTask;
            public Task<bool> LinktestAsync(TimeSpan t, CancellationToken c = default) => Task.FromResult(true);

            public Task<MessageSendResult> SendAsync(SecsMessageData m, CancellationToken c = default)
            {
                Sent.Enqueue(m);
                SecsItemData body;
                if (m.Function == 13)
                {
                    if (CrossEstablish)
                        Receive(new SecsMessageData(1, 13, true, 900, SecsItemData.CreateList()));
                    body = SecsItemData.CreateList(
                        SecsItemData.Binary(new[] { CommAck }),
                        SecsItemData.CreateList(SecsItemData.Ascii("M"), SecsItemData.Ascii("R")));
                }
                else
                {
                    body = SecsItemData.Binary(new byte[] { 0 });
                }
                return Task.FromResult(MessageSendResult.Success(
                    new SecsMessageData(1, (byte)(m.Function + 1), false, m.SystemByte, body)));
            }

            public Task ReplyAsync(SecsMessageData primary, SecsMessageData reply)
            {
                Replies.Enqueue(reply);
                return Task.CompletedTask;
            }

            public void Dispose() { }
        }

        private static EquipmentProfile Profile(int port = 5000) =>
            new EquipmentProfile("Test", "127.0.0.1", port, true, 1, 45, 1, 5, 10, 5, true, 1);

        private static async Task WaitFor(Func<bool> condition, int seconds = 30)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < end, "Timed out waiting for condition.");
                await Task.Delay(50);
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(13)]
        public async Task EquipmentS1Primary_IsAnsweredWithSameSystemByte(int function)
        {
            var adapter = new FakeAdapter();
            using (var manager = new HsmsConnectionManager(() => adapter, new ListLogger()))
            using (var gem = new GemService(manager, new ListLogger()))
            {
                await manager.StartAsync(Profile());
                adapter.Receive(new SecsMessageData(1, (byte)function, true, 77, SecsItemData.CreateList()));

                var reply = Assert.Single(adapter.Replies);
                Assert.Equal(1, reply.Stream);
                Assert.Equal(function + 1, reply.Function);
                Assert.Equal(77u, reply.SystemByte);
                Assert.False(reply.WBit);
                if (function == 1)
                {
                    Assert.Empty(reply.Item.Children);
                }
                else
                {
                    Assert.Equal(new byte[] { 0 }, (byte[])reply.Item.Children[0].Value);
                    Assert.Empty(reply.Item.Children[1].Children);
                    Assert.Equal(GemCommunicationState.CommunicationEstablished, gem.GemState);
                }
            }
        }

        [Fact]
        public async Task EquipmentS1F13_WithoutWBit_IsNotAnswered_AndOnlineIsNotRegressed()
        {
            var adapter = new FakeAdapter();
            using (var manager = new HsmsConnectionManager(() => adapter, new ListLogger()))
            using (var gem = new GemService(manager, new ListLogger()))
            {
                await manager.StartAsync(Profile());
                adapter.Receive(new SecsMessageData(1, 13, false, 1, SecsItemData.CreateList()));
                Assert.Empty(adapter.Replies);

                Assert.True(await gem.EstablishCommunicationAsync());
                Assert.True(await gem.RequestOnlineAsync());
                adapter.Receive(new SecsMessageData(1, 13, true, 2, SecsItemData.CreateList()));

                Assert.Single(adapter.Replies);
                Assert.Equal(GemCommunicationState.Online, gem.GemState);
            }
        }

        [Fact]
        public async Task CrossingEstablishCommunication_BothTransactionsComplete()
        {
            var adapter = new FakeAdapter { CrossEstablish = true };
            using (var manager = new HsmsConnectionManager(() => adapter, new ListLogger()))
            using (var gem = new GemService(manager, new ListLogger()))
            {
                await manager.StartAsync(Profile());

                Assert.True(await gem.EstablishCommunicationAsync());
                Assert.Single(adapter.Replies);
                Assert.Single(adapter.Sent);
                Assert.Equal(GemCommunicationState.CommunicationEstablished, gem.GemState);
            }
        }

        [Fact]
        public async Task Recovery_RunsOncePerSession_AndStopsWhenEstablishFails()
        {
            var adapters = new ConcurrentQueue<FakeAdapter>();
            var log = new ListLogger();
            using (var manager = new HsmsConnectionManager(() =>
            {
                var a = new FakeAdapter { CommAck = (byte)(adapters.IsEmpty ? 0 : 1) };
                adapters.Enqueue(a);
                return a;
            }, new ListLogger()))
            using (var gem = new GemService(manager, log))
            {
                await manager.StartAsync(Profile());
                Assert.True(await gem.EstablishCommunicationAsync());
                Assert.True(await gem.RequestOnlineAsync());

                adapters.First().Raise(ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError);
                Assert.Equal(GemCommunicationState.Disabled, gem.GemState);
                await WaitFor(() => log.Lines.Any(l => l.StartsWith("E GEM recovery failed at Establish")));

                var second = adapters.Last();
                second.Raise(ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted);
                await Task.Delay(200);
                Assert.Equal(13, Assert.Single(second.Sent).Function);
                Assert.Equal(GemCommunicationState.NotCommunicating, gem.GemState);
            }
        }

        [Fact]
        public async Task UserStop_DoesNotRestoreOnlineOnNextStart()
        {
            var adapters = new ConcurrentQueue<FakeAdapter>();
            using (var manager = new HsmsConnectionManager(
                () => { var a = new FakeAdapter(); adapters.Enqueue(a); return a; }, new ListLogger()))
            using (var gem = new GemService(manager, new ListLogger()))
            {
                await manager.StartAsync(Profile());
                Assert.True(await gem.EstablishCommunicationAsync());
                Assert.True(await gem.RequestOnlineAsync());
                await manager.StopAsync();
                await manager.StartAsync(Profile());
                await Task.Delay(200);

                Assert.Empty(adapters.Last().Sent);
            }
        }

        /// <summary>Holds the first matching log call once armed, to pause a recovery at that exact step.</summary>
        private sealed class GateLogger : ILogger
        {
            private string _pauseAt;
            public ManualResetEventSlim Reached { get; } = new ManualResetEventSlim();
            public ManualResetEventSlim Release { get; } = new ManualResetEventSlim();
            public ConcurrentQueue<string> Lines { get; } = new ConcurrentQueue<string>();

            public void Arm(string prefix) => _pauseAt = prefix;

            public void Info(string message)
            {
                Lines.Enqueue("I " + message);
                var pauseAt = _pauseAt;
                if (pauseAt != null && message.StartsWith(pauseAt)
                    && Interlocked.CompareExchange(ref _pauseAt, null, pauseAt) == pauseAt)
                {
                    Reached.Set();
                    Release.Wait(TimeSpan.FromSeconds(30));
                }
            }

            public void Warn(string message) => Lines.Enqueue("W " + message);
            public void Error(string message) => Lines.Enqueue("E " + message);
        }

        [Theory]
        [InlineData("Recovering GEM Online", 0)]
        [InlineData("Sending S1F13", 0)]
        [InlineData("Sending S1F17", 1)]
        public async Task LateRecoveryFromEarlierSession_SendsNothingOnTheNextSession(string pauseAt, int sentBySecond)
        {
            var adapters = new ConcurrentQueue<FakeAdapter>();
            var log = new GateLogger();
            using (var manager = new HsmsConnectionManager(
                () => { var a = new FakeAdapter(); adapters.Enqueue(a); return a; }, new ListLogger()))
            using (var gem = new GemService(manager, log))
            {
                await manager.StartAsync(Profile());
                Assert.True(await gem.EstablishCommunicationAsync());
                Assert.True(await gem.RequestOnlineAsync());

                log.Arm(pauseAt);
                adapters.First().Raise(ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError);
                await WaitFor(() => log.Reached.IsSet);
                var second = adapters.Last();

                second.Raise(ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError);
                await WaitFor(() => adapters.Count == 3 && gem.GemState == GemCommunicationState.Online);
                var third = adapters.Last();

                log.Release.Set();
                await WaitFor(() => log.Lines.Any(l => l.StartsWith("W GEM recovery abandoned")));

                Assert.Equal(new byte[] { 13, 17 }, third.Sent.Select(m => m.Function).ToArray());
                Assert.Equal(sentBySecond, second.Sent.Count);
                Assert.Equal(GemCommunicationState.Online, gem.GemState);
                Assert.DoesNotContain(log.Lines, l => l.StartsWith("E "));
            }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>Passive equipment stand-in that crosses its own S1F13 with the host's.</summary>
        private static Secs4NetAdapter Equipment(ConcurrentQueue<MessageSendResult> ownRequests)
        {
            var equipment = new Secs4NetAdapter(new ListLogger());
            equipment.PrimaryMessageReceived += async (s, e) =>
            {
                var m = e.Message;
                if (m.Stream != 1) return;
                SecsItemData body;
                if (m.Function == 13)
                {
                    ownRequests.Enqueue(await equipment.SendAsync(
                        new SecsMessageData(1, 13, true, 0, SecsItemData.CreateList())));
                    body = SecsItemData.CreateList(
                        SecsItemData.Binary(new byte[] { 0 }),
                        SecsItemData.CreateList(SecsItemData.Ascii("EQ"), SecsItemData.Ascii("1")));
                }
                else
                {
                    body = SecsItemData.Binary(new byte[] { 0 });
                }
                await equipment.ReplyAsync(m, new SecsMessageData(1, (byte)(m.Function + 1), false, m.SystemByte, body));
            };
            return equipment;
        }

        [Fact]
        public async Task SameProcess_Reconnect_RestoresOnline_AndAnswersEventsAndAlarms()
        {
            var port = FreePort();
            var equipmentParameters = new ConnectionParameters("127.0.0.1", port, false, 1);
            var catalog = new JsonCatalogRepository(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Catalog", "sun2-micron.catalog.json")).Load();
            var ownRequests = new ConcurrentQueue<MessageSendResult>();

            using (var host = new HsmsConnectionManager(() => new Secs4NetAdapter(new ListLogger()), new ListLogger()))
            using (var gem = new GemService(host, new ListLogger()))
            using (var dispatcher = new CatalogMessageDispatcher(host, catalog, new ListLogger()))
            {
                dispatcher.Attach();
                using (var first = Equipment(ownRequests))
                {
                    var connect = first.ConnectAsync(equipmentParameters, TimeSpan.FromSeconds(20));
                    await host.StartAsync(Profile(port));
                    await connect;
                    Assert.True(await gem.EstablishCommunicationAsync());
                    Assert.True(await gem.RequestOnlineAsync());
                    await first.DisconnectAsync();
                }
                await WaitFor(() => gem.GemState == GemCommunicationState.Disabled);

                using (var second = Equipment(ownRequests))
                {
                    await second.ConnectAsync(equipmentParameters, TimeSpan.FromSeconds(40));
                    await WaitFor(() => gem.GemState == GemCommunicationState.Online, 60);

                    var s6f12 = await second.SendAsync(new SecsMessageData(6, 11, true, 0, SecsItemData.CreateList(
                        SecsItemData.U2(1), SecsItemData.U4(11401), SecsItemData.CreateList(SecsItemData.CreateList(
                            SecsItemData.U2(11401), SecsItemData.CreateList(SecsItemData.U1(1), SecsItemData.U1(0)))))));
                    var s5f2 = await second.SendAsync(new SecsMessageData(5, 1, true, 0, SecsItemData.CreateList(
                        SecsItemData.Binary(new byte[] { 0x86 }), SecsItemData.U2(100), SecsItemData.Ascii("x"))));

                    Assert.True(s6f12.IsSuccess, s6f12.ToString());
                    Assert.Equal(12, s6f12.Reply.Function);
                    Assert.True(s5f2.IsSuccess, s5f2.ToString());
                    Assert.Equal(2, s5f2.Reply.Function);
                    Assert.Equal(2, ownRequests.Count);
                    Assert.All(ownRequests, r => Assert.Equal(14, r.Reply.Function));
                    await host.StopAsync();
                }
            }
        }
    }
}
