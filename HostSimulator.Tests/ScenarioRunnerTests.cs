using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Scenarios;
using HostSimulator.Protocol;
using Newtonsoft.Json.Linq;
using Xunit;

namespace HostSimulator.Tests
{
    public class ScenarioRunnerTests
    {
        private sealed class NullLogger : ILogger
        {
            public void Info(string message) { }
            public void Warn(string message) { }
            public void Error(string message) { }
        }

        /// <summary>Answers host requests in memory and sends one S6F11 before S2F42 returns.</summary>
        private sealed class FakeAdapter : IProtocolAdapter
        {
            public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
            public event EventHandler<StateChangedEventArgs> StateChanged;
            public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
            public event EventHandler<SecsMessageData> UnexpectedMessageReceived { add { } remove { } }
            public ConcurrentQueue<SecsMessageData> Replies { get; } = new ConcurrentQueue<SecsMessageData>();
            public byte CommAck { get; set; }
            public byte Hcack { get; set; }
            public uint Ceid { get; set; } = 1320;
            public bool CommandTimesOut { get; set; }
            public bool ReplyHangs { get; set; }
            public bool Disposed { get; private set; }
            /// <summary>Runs inside ReplyAsync before it completes, to finish an operation after its deadline.</summary>
            public Action BeforeReplyCompletes { get; set; }
            public bool DisposeThrows { get; set; }
            /// <summary>What DisconnectAsync returns; null means it succeeds at once.</summary>
            public Task Disconnecting { get; set; }

            public Task ConnectAsync(ConnectionParameters p, TimeSpan t, CancellationToken c = default)
            {
                Raise(ProtocolConnectionState.Connecting);
                Raise(ProtocolConnectionState.Connected);
                Raise(ProtocolConnectionState.Selected);
                return Task.CompletedTask;
            }

            private void Raise(ProtocolConnectionState state)
            {
                var previous = State;
                State = state;
                StateChanged?.Invoke(this, new StateChangedEventArgs(previous, state, StateChangeReason.UserRequest));
            }

            public Task<MessageSendResult> SendAsync(SecsMessageData m, CancellationToken c = default)
            {
                SecsItemData body;
                if (m.Stream == 1 && m.Function == 13)
                {
                    body = SecsItemData.CreateList(
                        SecsItemData.Binary(new[] { CommAck }),
                        SecsItemData.CreateList(SecsItemData.Ascii("M"), SecsItemData.Ascii("R")));
                }
                else if (m.Stream == 2)
                {
                    if (CommandTimesOut)
                        return Task.FromResult(MessageSendResult.T3Timeout(5));
                    PrimaryMessageReceived?.Invoke(this, new PrimaryMessageReceivedEventArgs(Event(700, Ceid)));
                    body = SecsItemData.CreateList(SecsItemData.Binary(new[] { Hcack }), SecsItemData.CreateList());
                }
                else
                {
                    body = SecsItemData.Binary(new byte[] { 0 });
                }
                return Task.FromResult(MessageSendResult.Success(
                    new SecsMessageData(m.Stream, (byte)(m.Function + 1), false, m.SystemByte, body)));
            }

            public Task ReplyAsync(SecsMessageData primary, SecsMessageData reply)
            {
                if (ReplyHangs)
                    return new TaskCompletionSource<bool>().Task;
                BeforeReplyCompletes?.Invoke();
                Replies.Enqueue(reply);
                return Task.CompletedTask;
            }

            public Task DisconnectAsync() => Disconnecting ?? Task.CompletedTask;
            public Task<bool> LinktestAsync(TimeSpan t, CancellationToken c = default) => Task.FromResult(true);
            public void Dispose()
            {
                Disposed = true;
                if (DisposeThrows)
                    throw new IOException("dispose failed");
            }
        }

        private static SecsMessageData Event(uint systemByte, uint ceid) =>
            new SecsMessageData(6, 11, true, systemByte, SecsItemData.CreateList(
                SecsItemData.U2(1), SecsItemData.U4(ceid), SecsItemData.CreateList()));

        private static readonly TimeSpan Long = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);

        private static EquipmentProfile Profile(int port = 5000) =>
            new EquipmentProfile("Test", "127.0.0.1", port, true, 1, 45, 1, 5, 10, 5, false, 1);

        private static ScenarioStep Step(ScenarioAction action, TimeSpan? timeout = null) =>
            new ScenarioStep(action, timeout ?? Long);

        private static ScenarioStep SendCommand() => new ScenarioStep(
            ScenarioAction.Send, Long, message: new SecsMessageData(2, 41, true, 0, SecsItemData.CreateList()));

        private static ScenarioStep WaitEvent(TimeSpan? timeout = null) => new ScenarioStep(
            ScenarioAction.Wait, timeout ?? Long, "event", stream: 6, function: 11,
            conditions: new[] { new FieldCondition(new[] { 1 }, SecsItemData.U4(1320)) });

        private static ScenarioStep ReplyEvent(TimeSpan? timeout = null) => new ScenarioStep(
            ScenarioAction.Reply, timeout ?? Long, source: "event",
            message: new SecsMessageData(6, 12, false, 0, SecsItemData.Binary(new byte[] { 0 })));

        private static ScenarioStep AssertHcack() => new ScenarioStep(
            ScenarioAction.Assert, Long, "check",
            conditions: new[] { new FieldCondition(new[] { 0 }, SecsItemData.Binary(new byte[] { 0 })) });

        private static ScenarioDefinition Scenario(params ScenarioStep[] steps) => new ScenarioDefinition("test", steps);

        private static ScenarioDefinition Representative() => Scenario(
            Step(ScenarioAction.Connect),
            Step(ScenarioAction.EstablishCommunication),
            Step(ScenarioAction.RequestOnline),
            SendCommand(),
            new ScenarioStep(ScenarioAction.Wait, Long, "ack", stream: 2, function: 42),
            AssertHcack(),
            WaitEvent(),
            ReplyEvent(),
            Step(ScenarioAction.Disconnect));

        private static async Task<ScenarioResult> Run(
            ScenarioDefinition scenario, FakeAdapter adapter, CancellationToken token = default)
        {
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                var result = await new ScenarioRunner(manager, gem, new NullLogger()).RunAsync(scenario, Profile(), token);
                // The scenario must not leave its connection open, whatever the outcome.
                Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
                return result;
            }
        }

        private static void AssertStoppedAt(ScenarioResult result, int index, StepStatus status)
        {
            Assert.Equal(index, result.FailedStep.Index);
            Assert.Equal(status, result.FailedStep.Status);
            Assert.All(result.Steps.Take(index - 1), s => Assert.Equal(StepStatus.Passed, s.Status));
            Assert.All(result.Steps.Skip(index), s =>
            {
                Assert.Equal(StepStatus.Skipped, s.Status);
                Assert.Null(s.StartedAt);
            });
        }

        [Fact]
        public async Task RepresentativeScenario_Passes_AndRepliesToTheWaitedEvent()
        {
            var adapter = new FakeAdapter();

            var result = await Run(Representative(), adapter);

            Assert.Equal(ScenarioStatus.Passed, result.Status);
            Assert.Null(result.FailedStep);
            Assert.All(result.Steps, s =>
            {
                Assert.Equal(StepStatus.Passed, s.Status);
                Assert.True(s.FinishedAt >= s.StartedAt);
            });
            var reply = Assert.Single(adapter.Replies);
            Assert.Equal(12, reply.Function);
            Assert.Equal(700u, reply.SystemByte);
            Assert.True(adapter.Disposed);
        }

        [Fact]
        public async Task RejectedCommand_FailsAtAssert_WithExpectedAndActual()
        {
            var result = await Run(Representative(), new FakeAdapter { Hcack = 1 });

            Assert.Equal(ScenarioStatus.Failed, result.Status);
            AssertStoppedAt(result, 6, StepStatus.Failed);
            Assert.Contains("S2F42[0]", result.FailedStep.Detail);
            Assert.Contains("00", result.FailedStep.Detail);
            Assert.Contains("01", result.FailedStep.Detail);
        }

        [Fact]
        public async Task AssertOnMissingField_Fails()
        {
            var assert = new ScenarioStep(ScenarioAction.Assert, Long,
                conditions: new[] { new FieldCondition(new[] { 0, 3 }, SecsItemData.U1(0)) });

            var result = await Run(Scenario(
                Step(ScenarioAction.Connect), Step(ScenarioAction.EstablishCommunication),
                Step(ScenarioAction.RequestOnline), SendCommand(), assert), new FakeAdapter());

            AssertStoppedAt(result, 5, StepStatus.Failed);
            Assert.Contains("[0,3] not found", result.FailedStep.Detail);
        }

        [Fact]
        public async Task DeniedEstablishCommunication_ReportsCommack()
        {
            var result = await Run(Representative(), new FakeAdapter { CommAck = 1 });

            AssertStoppedAt(result, 2, StepStatus.Failed);
            Assert.Contains("COMMACK=1", result.FailedStep.Detail);
        }

        [Fact]
        public async Task CommandBeforeOnline_IsBlocked()
        {
            var result = await Run(Scenario(Step(ScenarioAction.Connect), SendCommand()), new FakeAdapter());

            AssertStoppedAt(result, 2, StepStatus.Failed);
            Assert.Contains("not allowed", result.FailedStep.Detail);
        }

        [Fact]
        public async Task T3Timeout_IsReportedAsTimeout()
        {
            var result = await Run(Representative(), new FakeAdapter { CommandTimesOut = true });

            Assert.Equal(ScenarioStatus.Failed, result.Status);
            AssertStoppedAt(result, 4, StepStatus.Timeout);
            Assert.Contains("T3", result.FailedStep.Detail);
        }

        [Fact]
        public async Task WaitTimeout_SaysEventsDidNotMatch()
        {
            var result = await Run(Scenario(
                Step(ScenarioAction.Connect), Step(ScenarioAction.EstablishCommunication),
                Step(ScenarioAction.RequestOnline), SendCommand(), WaitEvent(Short), ReplyEvent()),
                new FakeAdapter { Ceid = 9999 });

            AssertStoppedAt(result, 5, StepStatus.Timeout);
            Assert.Contains("1 S6F11 received, none matched", result.FailedStep.Detail);
            Assert.True(result.FailedStep.Duration >= TimeSpan.FromMilliseconds(150));
        }

        [Fact]
        public async Task OperationIgnoringCancellation_StillTimesOut()
        {
            var result = await Run(Scenario(
                Step(ScenarioAction.Connect), Step(ScenarioAction.EstablishCommunication),
                Step(ScenarioAction.RequestOnline), SendCommand(), WaitEvent(), ReplyEvent(Short)),
                new FakeAdapter { ReplyHangs = true });

            AssertStoppedAt(result, 6, StepStatus.Timeout);
        }

        [Theory]
        [InlineData(ScenarioAction.Wait)]
        [InlineData(ScenarioAction.Delay)]
        public async Task Cancellation_DuringAStep_EndsAsCancelled(ScenarioAction action)
        {
            var blocking = action == ScenarioAction.Wait
                ? WaitEvent()
                : new ScenarioStep(ScenarioAction.Delay, Long, delay: TimeSpan.FromSeconds(10));
            using (var cancellation = new CancellationTokenSource(500))
            {
                var result = await Run(
                    Scenario(Step(ScenarioAction.Connect), blocking, Step(ScenarioAction.Disconnect)),
                    new FakeAdapter(), cancellation.Token);

                Assert.Equal(ScenarioStatus.Cancelled, result.Status);
                AssertStoppedAt(result, 2, StepStatus.Cancelled);
                Assert.True(result.Duration < TimeSpan.FromSeconds(8));
            }
        }

        [Fact]
        public async Task CancelledBeforeStart_RunsNothing()
        {
            var adapter = new FakeAdapter();

            var result = await Run(Representative(), adapter, new CancellationToken(true));

            Assert.Equal(ScenarioStatus.Cancelled, result.Status);
            Assert.All(result.Steps, s => Assert.Null(s.StartedAt));
            Assert.Equal(ProtocolConnectionState.Disconnected, adapter.State);
        }

        [Fact]
        public async Task ConnectionOpenedByTheCaller_IsLeftOpen()
        {
            var adapter = new FakeAdapter();
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                await manager.StartAsync(Profile());

                var result = await new ScenarioRunner(manager, gem, new NullLogger())
                    .RunAsync(Scenario(Step(ScenarioAction.Connect)), Profile());

                Assert.Equal(ScenarioStatus.Failed, result.Status);
                Assert.Equal(ProtocolConnectionState.Selected, manager.State);
                Assert.False(adapter.Disposed);
            }
        }

        private static ScenarioDefinition UpToReply(ScenarioStep reply) => Scenario(
            Step(ScenarioAction.Connect), Step(ScenarioAction.EstablishCommunication),
            Step(ScenarioAction.RequestOnline), SendCommand(), WaitEvent(), reply);

        [Fact]
        public async Task SuccessAfterTheDeadline_IsTimeout()
        {
            var adapter = new FakeAdapter { BeforeReplyCompletes = () => Thread.Sleep(600) };

            var result = await Run(UpToReply(ReplyEvent(Short)), adapter);

            Assert.Equal(ScenarioStatus.Failed, result.Status);
            AssertStoppedAt(result, 6, StepStatus.Timeout);
        }

        [Fact]
        public async Task SuccessAfterCancellation_IsCancelled()
        {
            using (var cancellation = new CancellationTokenSource())
            {
                var adapter = new FakeAdapter { BeforeReplyCompletes = cancellation.Cancel };

                var result = await Run(UpToReply(ReplyEvent()), adapter, cancellation.Token);

                Assert.Equal(ScenarioStatus.Cancelled, result.Status);
                AssertStoppedAt(result, 6, StepStatus.Cancelled);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DisconnectStep_LeavesTheCallersConnectionOpen(bool triesToConnectFirst)
        {
            var adapter = new FakeAdapter();
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                await manager.StartAsync(Profile());
                var steps = triesToConnectFirst
                    ? new[] { Step(ScenarioAction.Connect), Step(ScenarioAction.Disconnect) }
                    : new[] { Step(ScenarioAction.Disconnect) };

                var result = await new ScenarioRunner(manager, gem, new NullLogger())
                    .RunAsync(Scenario(steps), Profile());

                Assert.Equal(ScenarioStatus.Failed, result.Status);
                Assert.Equal(ProtocolConnectionState.Selected, manager.State);
                Assert.False(adapter.Disposed);
            }
        }

        [Fact]
        public async Task DisconnectStep_WithoutAConnection_Passes()
        {
            var result = await Run(Scenario(
                Step(ScenarioAction.Disconnect), Step(ScenarioAction.Connect),
                Step(ScenarioAction.Disconnect), Step(ScenarioAction.Disconnect)), new FakeAdapter());

            Assert.Equal(ScenarioStatus.Passed, result.Status);
        }

        [Theory]
        [InlineData(true, false, "dispose failed")]
        [InlineData(false, true, "did not finish")]
        public async Task FailedCleanup_FailsTheRun(bool disposeThrows, bool disconnectHangs, string reason)
        {
            var adapter = new FakeAdapter
            {
                DisposeThrows = disposeThrows,
                Disconnecting = disconnectHangs ? new TaskCompletionSource<bool>().Task : null
            };
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                var runner = new ScenarioRunner(manager, gem, new NullLogger()) { CleanupTimeout = Short };

                var result = await runner.RunAsync(Scenario(Step(ScenarioAction.Connect)), Profile());

                Assert.Equal(StepStatus.Passed, Assert.Single(result.Steps).Status);
                Assert.Equal(ScenarioStatus.Failed, result.Status);
                Assert.Null(result.FailedStep);
                Assert.Contains(reason, result.CleanupError);

                var directory = Path.Combine(Path.GetTempPath(), "scenario-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var json = JObject.Parse(File.ReadAllText(new JsonScenarioResultWriter(directory).Write(result)));
                    Assert.Equal("Failed", (string)json["status"]);
                    Assert.Equal(result.CleanupError, (string)json["failureReason"]);
                    Assert.Equal(result.CleanupError, (string)json["cleanupError"]);
                }
                finally
                {
                    if (Directory.Exists(directory))
                        Directory.Delete(directory, true);
                }
            }
        }

        [Fact]
        public async Task SuccessPastTheDeadline_IsTimeout_EvenWhenTheTimerIsLate()
        {
            var adapter = new FakeAdapter { BeforeReplyCompletes = () => Thread.Sleep(600) };
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                // The deadline notification never arrives.
                var runner = new ScenarioRunner(manager, gem, new NullLogger()) { ArmDeadline = (source, timeout) => { } };

                var result = await runner.RunAsync(UpToReply(ReplyEvent(Short)), Profile());

                Assert.Equal(ScenarioStatus.Failed, result.Status);
                AssertStoppedAt(result, 6, StepStatus.Timeout);
            }
        }

        private static ScenarioDefinition ConnectThenDisconnect(TimeSpan timeout) =>
            Scenario(Step(ScenarioAction.Connect), Step(ScenarioAction.Disconnect, timeout));

        [Fact]
        public async Task DisconnectStillRunningAfterItsStep_IsReported_AndBlocksTheNextRun()
        {
            var disconnect = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var adapter = new FakeAdapter { Disconnecting = disconnect.Task };
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                var runner = new ScenarioRunner(manager, gem, new NullLogger()) { CleanupTimeout = Short };

                var result = await runner.RunAsync(ConnectThenDisconnect(Short), Profile());

                AssertStoppedAt(result, 2, StepStatus.Timeout);
                Assert.Contains("did not finish", result.CleanupError);
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => runner.RunAsync(Scenario(Step(ScenarioAction.Disconnect)), Profile()));

                disconnect.SetResult(true);
                var end = DateTime.UtcNow.AddSeconds(10);
                while (!adapter.Disposed || manager.State != ProtocolConnectionState.Disconnected)
                {
                    Assert.True(DateTime.UtcNow < end, "The stop did not finish.");
                    await Task.Delay(20);
                }
                await Task.Delay(100);
                var next = await runner.RunAsync(Scenario(Step(ScenarioAction.Disconnect)), Profile());
                Assert.Equal(ScenarioStatus.Passed, next.Status);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CleanupWaitsForTheDisconnectTheStepStarted(bool disconnectFails)
        {
            var disconnect = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var adapter = new FakeAdapter { Disconnecting = disconnect.Task };
            var finish = Task.Delay(700).ContinueWith(_ =>
            {
                if (disconnectFails)
                    disconnect.SetException(new IOException("link stuck"));
                else
                    disconnect.SetResult(true);
            });

            var result = await Run(ConnectThenDisconnect(Short), adapter);
            await finish;

            AssertStoppedAt(result, 2, StepStatus.Timeout);
            Assert.True(adapter.Disposed);
            if (disconnectFails)
                Assert.Contains("link stuck", result.CleanupError);
            else
                Assert.Null(result.CleanupError);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AdapterDisconnectError_FailsTheRun_ThoughDisposeSucceeds(bool explicitDisconnect)
        {
            var adapter = new FakeAdapter { Disconnecting = Task.FromException(new IOException("link stuck")) };
            var scenario = explicitDisconnect ? ConnectThenDisconnect(Long) : Scenario(Step(ScenarioAction.Connect));

            var result = await Run(scenario, adapter);

            Assert.Equal(ScenarioStatus.Failed, result.Status);
            Assert.Contains("link stuck", result.CleanupError);
            Assert.True(adapter.Disposed);
            if (explicitDisconnect)
            {
                AssertStoppedAt(result, 2, StepStatus.Failed);
                Assert.Contains("link stuck", result.FailedStep.Detail);
            }
            else
            {
                Assert.Null(result.FailedStep);
            }
        }

        [Fact]
        public async Task StopAsync_StillCompletes_WhenTheAdapterCannotDisconnect()
        {
            var adapter = new FakeAdapter { Disconnecting = Task.FromException(new IOException("link stuck")) };
            using (var manager = new HsmsConnectionManager(() => adapter, new NullLogger()))
            {
                await manager.StartAsync(Profile());

                await manager.StopAsync();

                Assert.Equal(ProtocolConnectionState.Disconnected, manager.State);
                Assert.True(adapter.Disposed);
            }
        }

        [Fact]
        public void ResultFiles_WrittenConcurrently_DoNotCollide()
        {
            var now = DateTimeOffset.Now;
            var result = new ScenarioResult("same", ScenarioStatus.Passed, now, now, TimeSpan.Zero, new StepResult[0]);
            var directory = Path.Combine(Path.GetTempPath(), "scenario-" + Guid.NewGuid().ToString("N"));
            try
            {
                var paths = new ConcurrentQueue<string>();
                Parallel.For(0, 50, new ParallelOptions { MaxDegreeOfParallelism = 8 },
                    i => paths.Enqueue(new JsonScenarioResultWriter(directory).Write(result)));

                Assert.Equal(50, paths.Distinct().Count());
                Assert.Equal(50, Directory.GetFiles(directory).Length);
                Assert.All(paths, p => Assert.Equal("same", (string)JObject.Parse(File.ReadAllText(p))["scenario"]));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task ResultFile_RecordsFailedStepAndTimes()
        {
            var result = await Run(Representative(), new FakeAdapter { Hcack = 1 });
            var directory = Path.Combine(Path.GetTempPath(), "scenario-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new JsonScenarioResultWriter(directory);
                var path = writer.Write(result);

                var json = JObject.Parse(File.ReadAllText(path));
                Assert.Equal("Failed", (string)json["status"]);
                Assert.Equal(6, (int)json["failedStep"]);
                Assert.Equal(result.FailedStep.Detail, (string)json["failureReason"]);
                Assert.Equal(9, ((JArray)json["steps"]).Count);
                Assert.NotNull((string)json["steps"][0]["startedAt"]);
                Assert.NotNull((string)json["steps"][0]["finishedAt"]);
                Assert.NotNull(json["steps"][0]["durationMs"]);
                Assert.Null((string)json["steps"][8]["startedAt"]);
                Assert.NotEqual(path, writer.Write(result));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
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

        /// <summary>Passive equipment stand-in: accepts GEM requests and S2F41, then reports CEID 1320.</summary>
        private static Secs4NetAdapter Equipment(TaskCompletionSource<MessageSendResult> eventAck)
        {
            var equipment = new Secs4NetAdapter(new NullLogger());
            equipment.PrimaryMessageReceived += async (s, e) =>
            {
                var m = e.Message;
                SecsItemData body;
                if (m.Stream == 1 && m.Function == 13)
                    body = SecsItemData.CreateList(
                        SecsItemData.Binary(new byte[] { 0 }),
                        SecsItemData.CreateList(SecsItemData.Ascii("EQ"), SecsItemData.Ascii("1")));
                else if (m.Stream == 2)
                    body = SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }), SecsItemData.CreateList());
                else
                    body = SecsItemData.Binary(new byte[] { 0 });
                await equipment.ReplyAsync(m,
                    new SecsMessageData(m.Stream, (byte)(m.Function + 1), false, m.SystemByte, body));
                if (m.Stream == 2)
                    eventAck.TrySetResult(await equipment.SendAsync(Event(0, 1320)));
            };
            return equipment;
        }

        [Fact]
        public async Task SampleScenarioFile_PassesOverLoopback()
        {
            var scenario = new JsonScenarioRepository(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Scenarios", "s2f41-s6f11.scenario.json")).Load();
            var port = FreePort();
            var eventAck = new TaskCompletionSource<MessageSendResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            using (var equipment = Equipment(eventAck))
            using (var manager = new HsmsConnectionManager(() => new Secs4NetAdapter(new NullLogger()), new NullLogger()))
            using (var gem = new GemService(manager, new NullLogger()))
            {
                var listening = equipment.ConnectAsync(
                    new ConnectionParameters("127.0.0.1", port, false, 1), TimeSpan.FromSeconds(40));

                var result = await new ScenarioRunner(manager, gem, new NullLogger()).RunAsync(scenario, Profile(port));
                await listening;

                Assert.True(result.Status == ScenarioStatus.Passed, result.FailedStep?.Detail);
                var ack = await eventAck.Task;
                Assert.True(ack.IsSuccess, ack.ToString());
                Assert.Equal(12, ack.Reply.Function);
            }
        }
    }
}
