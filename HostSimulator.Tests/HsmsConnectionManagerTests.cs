using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using Xunit;

namespace HostSimulator.Tests
{
    public class HsmsConnectionManagerTests
    {
        private static EquipmentProfile DefaultProfile(bool autoReconnect = false, int reconnectInterval = 10)
        {
            return new EquipmentProfile(
                "TestEQ", "127.0.0.1", 5000, true, 0,
                45, 10, 5, 10, 5, autoReconnect, reconnectInterval);
        }

        private class StubLogger : ILogger
        {
            public List<string> Messages { get; } = new List<string>();
            public void Info(string message) => Messages.Add("[INFO] " + message);
            public void Warn(string message) => Messages.Add("[WARN] " + message);
            public void Error(string message) => Messages.Add("[ERROR] " + message);
        }

        private class StubAdapter : IProtocolAdapter
        {
            public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived;
            public int ConnectCount { get; private set; }
            public int DisconnectCount { get; private set; }
            public bool FailConnect { get; set; }
            public bool TimeoutConnect { get; set; }
            public bool LinktestResult { get; set; } = true;
            public bool DelayCancelConnect { get; set; }

            public async Task ConnectAsync(ConnectionParameters parameters, TimeSpan timeout, CancellationToken cancellationToken = default)
            {
                ConnectCount++;
                if (DelayCancelConnect)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                }
                if (TimeoutConnect)
                    throw new TimeoutException("Simulated timeout");
                if (FailConnect)
                    throw new InvalidOperationException("Simulated failure");

                var prev = State;
                State = ProtocolConnectionState.Selected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Connecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connecting, ProtocolConnectionState.Connected, StateChangeReason.ConnectionEstablished));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));
                return;
            }

            public Task DisconnectAsync()
            {
                DisconnectCount++;
                var prev = State;
                State = ProtocolConnectionState.Disconnected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Disconnecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Disconnecting, ProtocolConnectionState.Disconnected, StateChangeReason.UserRequest));
                return Task.CompletedTask;
            }

            public Task<bool> LinktestAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(LinktestResult);
            }

            public int SendCount { get; private set; }

            public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
            {
                SendCount++;
                return Task.FromResult(MessageSendResult.Success(
                    new SecsMessageData(message.Stream, (byte)(message.Function + 1), false, message.SystemByte, null)));
            }

            public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
            {
                return Task.CompletedTask;
            }

            public void SimulateConnectionLoss()
            {
                var prev = State;
                State = ProtocolConnectionState.Disconnected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError));
            }

            public void Dispose() { }
        }

        [Fact]
        public async Task StartAsync_connects_successfully()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            Assert.NotNull(adapter);
            Assert.Equal(1, adapter.ConnectCount);
            Assert.Equal(ProtocolConnectionState.Selected, manager.State);
        }

        [Fact]
        public async Task StopAsync_disconnects()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());
            await manager.StopAsync();

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task StateChanged_fires_through_lifecycle()
        {
            var states = new List<ProtocolConnectionState>();
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());
            manager.StateChanged += (s, e) => states.Add(e.NewState);

            await manager.StartAsync(DefaultProfile());

            Assert.Contains(ProtocolConnectionState.Selected, states);
        }

        [Fact]
        public async Task LinktestAsync_returns_true_when_selected()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await manager.StartAsync(DefaultProfile());
            var result = await manager.LinktestAsync();

            Assert.True(result);
        }

        [Fact]
        public async Task LinktestAsync_returns_false_when_not_started()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            var result = await manager.LinktestAsync();

            Assert.False(result);
        }

        [Fact]
        public async Task StartAsync_twice_throws()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                manager.StartAsync(DefaultProfile()));
        }

        [Fact]
        public async Task StopAsync_when_not_started_is_noop()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await manager.StopAsync();

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task Connection_timeout_does_not_crash()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter { TimeoutConnect = true },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task Connection_failure_does_not_crash()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter { FailConnect = true },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public void Dispose_cleans_up()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            manager.Dispose();

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task Dispose_after_start_cleans_up()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await manager.StartAsync(DefaultProfile());
            manager.Dispose();

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task StartAsync_after_dispose_throws()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            manager.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                manager.StartAsync(DefaultProfile()));
        }

        [Fact]
        public void NullAdapterFactory_throws()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new HsmsConnectionManager(null, new StubLogger()));
        }

        [Fact]
        public void NullLogger_throws()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new HsmsConnectionManager(() => new StubAdapter(), null));
        }

        [Fact]
        public async Task NullProfile_throws()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                manager.StartAsync(null));
        }

        [Fact]
        public async Task State_change_reasons_are_logged()
        {
            var logger = new StubLogger();
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                logger);

            await manager.StartAsync(DefaultProfile());

            Assert.Contains(logger.Messages, m => m.Contains("Starting HSMS connection"));
        }

        [Fact]
        public async Task StopAsync_logs_stopped()
        {
            var logger = new StubLogger();
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                logger);

            await manager.StartAsync(DefaultProfile());
            await manager.StopAsync();

            Assert.Contains(logger.Messages, m => m.Contains("stopped"));
        }

        [Fact]
        public async Task AutoReconnect_schedules_on_connection_loss()
        {
            var adapterCount = 0;
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var logger = new StubLogger();

            StubAdapter currentAdapter = null;
            var manager = new HsmsConnectionManager(
                () =>
                {
                    adapterCount++;
                    currentAdapter = new StubAdapter();
                    if (adapterCount >= 2)
                        tcs.TrySetResult(true);
                    return currentAdapter;
                },
                logger);

            var profile = DefaultProfile(autoReconnect: true, reconnectInterval: 10);
            await manager.StartAsync(profile);

            Assert.Equal(1, adapterCount);
            currentAdapter.SimulateConnectionLoss();

            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                cts.Token.Register(() => tcs.TrySetCanceled());
                await tcs.Task;
            }

            Assert.True(adapterCount >= 2, $"Expected reconnect to create a new adapter, but count was {adapterCount}");

            await manager.StopAsync();
        }

        [Fact]
        public async Task Duplicate_disconnect_events_do_not_schedule_multiple_reconnects()
        {
            var adapterCount = 0;
            var logger = new StubLogger();
            StubAdapter currentAdapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapterCount++; currentAdapter = new StubAdapter(); return currentAdapter; },
                logger);

            var profile = DefaultProfile(autoReconnect: true, reconnectInterval: 60);
            await manager.StartAsync(profile);
            Assert.Equal(1, adapterCount);

            currentAdapter.SimulateConnectionLoss();
            currentAdapter.SimulateConnectionLoss();

            await Task.Delay(200);

            var skipCount = 0;
            foreach (var m in logger.Messages)
            {
                if (m.Contains("already scheduled"))
                    skipCount++;
            }

            Assert.True(skipCount >= 1, "Second disconnect should have been skipped as duplicate");

            await manager.StopAsync();
        }

        [Fact]
        public async Task StopAsync_cancels_pending_reconnect()
        {
            var logger = new StubLogger();
            StubAdapter currentAdapter = null;
            var manager = new HsmsConnectionManager(
                () => { currentAdapter = new StubAdapter(); return currentAdapter; },
                logger);

            var profile = DefaultProfile(autoReconnect: true, reconnectInterval: 60);
            await manager.StartAsync(profile);

            currentAdapter.SimulateConnectionLoss();
            await Task.Delay(50);

            await manager.StopAsync();

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
            Assert.Contains(logger.Messages, m => m.Contains("cancelled") || m.Contains("stopped"));
        }

        [Fact]
        public async Task Concurrent_StopAsync_calls_are_safe()
        {
            StubAdapter currentAdapter = null;
            var manager = new HsmsConnectionManager(
                () => { currentAdapter = new StubAdapter(); return currentAdapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            var stop1 = manager.StopAsync();
            var stop2 = manager.StopAsync();

            await Task.WhenAll(stop1, stop2);

            Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
        }

        [Fact]
        public async Task Start_after_stop_works()
        {
            var manager = new HsmsConnectionManager(
                () => new StubAdapter(),
                new StubLogger());

            await manager.StartAsync(DefaultProfile());
            await manager.StopAsync();
            await manager.StartAsync(DefaultProfile());

            Assert.Equal(ProtocolConnectionState.Selected, manager.State);

            await manager.StopAsync();
        }

        [Fact]
        public async Task StartAsync_cancellation_propagates()
        {
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                var manager = new HsmsConnectionManager(
                    () => new StubAdapter { DelayCancelConnect = true },
                    new StubLogger());

                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    manager.StartAsync(DefaultProfile(), cts.Token));

                Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
            }
        }
        [Fact]
        public async Task SendAsync_blocks_data_command_without_gate()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());
            Assert.Equal(ProtocolConnectionState.Selected, manager.State);

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await manager.SendAsync(s2f41);

            Assert.False(result.IsSuccess);
            Assert.Contains("blocked", result.ErrorMessage);
            Assert.Equal(0, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_allows_S1_command_without_gate()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            var s1f13 = new SecsMessageData(1, 13, true, 100, SecsItemData.CreateList());
            var result = await manager.SendAsync(s1f13);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_allows_data_command_when_gate_permits()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            ((ICommandGateRegistration)manager).RegisterCommandGate((s, f) => true);
            await manager.StartAsync(DefaultProfile());

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await manager.SendAsync(s2f41);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_blocks_data_command_when_gate_denies()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            ((ICommandGateRegistration)manager).RegisterCommandGate((s, f) => s == 1 || s == 9);
            await manager.StartAsync(DefaultProfile());

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await manager.SendAsync(s2f41);

            Assert.False(result.IsSuccess);
            Assert.Equal(0, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_blocks_S1F3_without_gate()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            var s1f3 = new SecsMessageData(1, 3, true, 100, null);
            var result = await manager.SendAsync(s1f3);

            Assert.False(result.IsSuccess);
            Assert.Contains("blocked", result.ErrorMessage);
            Assert.Equal(0, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_allows_S1F13_without_gate()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            var s1f13 = new SecsMessageData(1, 13, true, 100, null);
            var result = await manager.SendAsync(s1f13);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, adapter.SendCount);

            manager.Dispose();
        }

        [Fact]
        public async Task RegisterCommandGate_null_restores_safe_default()
        {
            StubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new StubAdapter(); return adapter; },
                new StubLogger());

            ((ICommandGateRegistration)manager).RegisterCommandGate((s, f) => true);
            await manager.StartAsync(DefaultProfile());

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await manager.SendAsync(s2f41);
            Assert.True(result.IsSuccess);

            ((ICommandGateRegistration)manager).RegisterCommandGate(null);

            var result2 = await manager.SendAsync(s2f41);
            Assert.False(result2.IsSuccess);
            Assert.Contains("blocked", result2.ErrorMessage);

            manager.Dispose();
        }

        [Fact]
        public async Task GemService_offline_blocks_data_via_real_manager()
        {
            GemStubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new GemStubAdapter(); return adapter; },
                new StubLogger());

            using (var gem = new GemService(manager, new StubLogger()))
            {
                await manager.StartAsync(DefaultProfile());
                await gem.EstablishCommunicationAsync();
                await gem.RequestOnlineAsync();
                Assert.Equal(GemCommunicationState.Online, gem.GemState);

                await gem.RequestOfflineAsync();
                Assert.Equal(GemCommunicationState.Offline, gem.GemState);

                var sendCountBefore = adapter.SendCount;
                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await manager.SendAsync(s2f41);

                Assert.False(result.IsSuccess);
                Assert.Contains("blocked", result.ErrorMessage);
                Assert.Equal(sendCountBefore, adapter.SendCount);
            }

            manager.Dispose();
        }

        [Fact]
        public async Task GemService_online_allows_data_via_real_manager()
        {
            GemStubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new GemStubAdapter(); return adapter; },
                new StubLogger());

            using (var gem = new GemService(manager, new StubLogger()))
            {
                await manager.StartAsync(DefaultProfile());
                await gem.EstablishCommunicationAsync();
                await gem.RequestOnlineAsync();

                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var result = await manager.SendAsync(s2f41);

                Assert.True(result.IsSuccess);
                Assert.True(adapter.SendCount > 0);
            }

            manager.Dispose();
        }

        [Fact]
        public async Task GemService_dispose_then_reconnect_blocks_data()
        {
            GemStubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new GemStubAdapter(); return adapter; },
                new StubLogger());

            using (var gem = new GemService(manager, new StubLogger()))
            {
                await manager.StartAsync(DefaultProfile());
                await gem.EstablishCommunicationAsync();
                await gem.RequestOnlineAsync();
            }

            await manager.StopAsync();
            adapter = null;
            await manager.StartAsync(DefaultProfile());

            var s2f41 = new SecsMessageData(2, 41, true, 100, null);
            var result = await manager.SendAsync(s2f41);

            Assert.False(result.IsSuccess);
            Assert.Contains("blocked", result.ErrorMessage);

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_blocks_after_reconnect_with_gem_gate()
        {
            GemStubAdapter adapter = null;
            var profile = DefaultProfile(autoReconnect: false);
            var manager = new HsmsConnectionManager(
                () => { adapter = new GemStubAdapter(); return adapter; },
                new StubLogger());

            using (var gem = new GemService(manager, new StubLogger()))
            {
                await manager.StartAsync(profile);
                await gem.EstablishCommunicationAsync();
                await gem.RequestOnlineAsync();
                Assert.Equal(GemCommunicationState.Online, gem.GemState);

                var s2f41 = new SecsMessageData(2, 41, true, 100, null);
                var allowed = await manager.SendAsync(s2f41);
                Assert.True(allowed.IsSuccess);

                await manager.StopAsync();
                Assert.Equal(GemCommunicationState.Disabled, gem.GemState);

                await manager.StartAsync(profile);
                Assert.Equal(ProtocolConnectionState.Selected, manager.State);

                var sendCountBefore = adapter.SendCount;
                var blocked = await manager.SendAsync(s2f41);

                Assert.False(blocked.IsSuccess);
                Assert.Contains("blocked", blocked.ErrorMessage);
                Assert.Equal(sendCountBefore, adapter.SendCount);
            }

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_and_state_change_callback_do_not_deadlock()
        {
            GemStubAdapter adapter = null;
            var manager = new HsmsConnectionManager(
                () => { adapter = new GemStubAdapter(); return adapter; },
                new StubLogger());

            using (var gem = new GemService(manager, new StubLogger()))
            {
                await manager.StartAsync(DefaultProfile());
                await gem.EstablishCommunicationAsync();
                await gem.RequestOnlineAsync();

                var sendTask = Task.Run(async () =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        var msg = new SecsMessageData(2, 41, true, 0, null);
                        await manager.SendAsync(msg);
                    }
                });

                var stateTask = Task.Run(async () =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        await gem.RequestOfflineAsync();
                        await gem.RequestOnlineAsync();
                    }
                });

                var completed = Task.WhenAll(sendTask, stateTask)
                    .Wait(TimeSpan.FromSeconds(10));

                Assert.True(completed, "Deadlock detected: send and state change did not complete within 10 seconds");
            }

            manager.Dispose();
        }

        [Fact]
        public async Task SendAsync_fails_when_connection_changes_during_evaluation()
        {
            var gateEvalBarrier = new ManualResetEvent(false);
            var gateResumeBarrier = new ManualResetEvent(false);
            var manager = new HsmsConnectionManager(
                () => new DelayGateAdapter(),
                new StubLogger());

            await manager.StartAsync(DefaultProfile());

            ((ICommandGateRegistration)manager).RegisterCommandGate((s, f) =>
            {
                gateEvalBarrier.Set();
                gateResumeBarrier.WaitOne(TimeSpan.FromSeconds(5));
                return true;
            });

            var sendTask = Task.Run(() =>
                manager.SendAsync(new SecsMessageData(2, 41, true, 0, null)));

            gateEvalBarrier.WaitOne(TimeSpan.FromSeconds(5));

            await manager.StopAsync();
            await manager.StartAsync(DefaultProfile());

            gateResumeBarrier.Set();

            var result = await sendTask;

            Assert.False(result.IsSuccess);

            gateEvalBarrier.Dispose();
            gateResumeBarrier.Dispose();
            manager.Dispose();
        }

        private class DelayGateAdapter : IProtocolAdapter
        {
            public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived;
            public ManualResetEvent GateEvaluationBarrier { get; } = new ManualResetEvent(false);
            public ManualResetEvent GateResumeBarrier { get; } = new ManualResetEvent(false);
            public int SendCount { get; private set; }

            public Task ConnectAsync(ConnectionParameters parameters, TimeSpan timeout, CancellationToken cancellationToken = default)
            {
                var prev = State;
                State = ProtocolConnectionState.Selected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Connecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connecting, ProtocolConnectionState.Connected, StateChangeReason.ConnectionEstablished));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));
                return Task.CompletedTask;
            }

            public Task DisconnectAsync()
            {
                var prev = State;
                State = ProtocolConnectionState.Disconnected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Disconnecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Disconnecting, ProtocolConnectionState.Disconnected, StateChangeReason.UserRequest));
                return Task.CompletedTask;
            }

            public Task<bool> LinktestAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
                => Task.FromResult(true);

            public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
            {
                SendCount++;
                var reply = new SecsMessageData(message.Stream, (byte)(message.Function + 1), false, message.SystemByte, null);
                return Task.FromResult(MessageSendResult.Success(reply));
            }

            public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
                => Task.CompletedTask;

            public void Dispose() { }
        }

        private class GemStubAdapter : IProtocolAdapter
        {
            public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived;
            public int SendCount { get; private set; }

            public Task ConnectAsync(ConnectionParameters parameters, TimeSpan timeout, CancellationToken cancellationToken = default)
            {
                var prev = State;
                State = ProtocolConnectionState.Selected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Connecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connecting, ProtocolConnectionState.Connected, StateChangeReason.ConnectionEstablished));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Connected, ProtocolConnectionState.Selected, StateChangeReason.SelectCompleted));
                return Task.CompletedTask;
            }

            public Task DisconnectAsync()
            {
                var prev = State;
                State = ProtocolConnectionState.Disconnected;
                StateChanged?.Invoke(this, new StateChangedEventArgs(prev, ProtocolConnectionState.Disconnecting, StateChangeReason.UserRequest));
                StateChanged?.Invoke(this, new StateChangedEventArgs(ProtocolConnectionState.Disconnecting, ProtocolConnectionState.Disconnected, StateChangeReason.UserRequest));
                return Task.CompletedTask;
            }

            public Task<bool> LinktestAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
                => Task.FromResult(true);

            public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
            {
                SendCount++;

                if (message.Stream == 1 && message.Function == 13)
                {
                    var commAck = SecsItemData.CreateList(
                        SecsItemData.Binary(new byte[] { 0 }),
                        SecsItemData.CreateList(
                            SecsItemData.Ascii("MODEL"),
                            SecsItemData.Ascii("1.0")));
                    return Task.FromResult(MessageSendResult.Success(
                        new SecsMessageData(1, 14, false, message.SystemByte, commAck)));
                }

                if (message.Stream == 1 && message.Function == 17)
                {
                    return Task.FromResult(MessageSendResult.Success(
                        new SecsMessageData(1, 18, false, message.SystemByte, SecsItemData.Binary(new byte[] { 0 }))));
                }

                if (message.Stream == 1 && message.Function == 15)
                {
                    return Task.FromResult(MessageSendResult.Success(
                        new SecsMessageData(1, 16, false, message.SystemByte, SecsItemData.Binary(new byte[] { 0 }))));
                }

                var reply = new SecsMessageData(message.Stream, (byte)(message.Function + 1), false, message.SystemByte, null);
                return Task.FromResult(MessageSendResult.Success(reply));
            }

            public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
                => Task.CompletedTask;

            public void Dispose() { }
        }
    }
}
