using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    /// <summary>
    /// Runs scenario steps in order, stops at the first step that does not pass and reports every step.
    /// The runner answers messages only through reply steps, so no auto-reply dispatcher may be attached
    /// to the same connection.
    /// </summary>
    public sealed class ScenarioRunner
    {
        /// <summary>Bound for closing the scenario's connection after the last step.</summary>
        internal TimeSpan CleanupTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Starts the step deadline; tests replace it to delay the notification.</summary>
        internal Action<CancellationTokenSource, TimeSpan> ArmDeadline { get; set; } =
            (source, timeout) => source.CancelAfter(timeout);

        private readonly IHsmsConnectionManager _connection;
        private readonly IGemService _gem;
        private readonly ILogger _logger;
        private int _running;
        private Task _unfinishedStop;

        public ScenarioRunner(IHsmsConnectionManager connection, IGemService gem, ILogger logger)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
            _gem = gem ?? throw new ArgumentNullException(nameof(gem));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// Failures, timeouts and cancellation are reported in the result rather than thrown.
        /// A connection opened by the scenario is closed before returning.
        /// </summary>
        public async Task<ScenarioResult> RunAsync(
            ScenarioDefinition scenario, EquipmentProfile profile, CancellationToken cancellationToken = default)
        {
            if (scenario == null) throw new ArgumentNullException(nameof(scenario));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (Interlocked.Exchange(ref _running, 1) != 0)
                throw new InvalidOperationException("A scenario is already running.");
            // A late disconnect would change the state of the connection the next run opens.
            if (_unfinishedStop != null && !_unfinishedStop.IsCompleted)
            {
                Interlocked.Exchange(ref _running, 0);
                throw new InvalidOperationException("The previous scenario's disconnect has not finished.");
            }

            var run = new Run(profile);
            EventHandler<PrimaryMessageReceivedEventArgs> onPrimary = (s, e) => run.Inbox.Add(e.Message);
            _connection.PrimaryMessageReceived += onPrimary;
            try
            {
                var startedAt = DateTimeOffset.Now;
                var watch = Stopwatch.StartNew();
                var steps = new List<StepResult>();
                var status = ScenarioStatus.Passed;
                _logger.Info($"Scenario '{scenario.Name}' started.");

                for (var i = 0; i < scenario.Steps.Count; i++)
                {
                    var step = scenario.Steps[i];
                    if (status == ScenarioStatus.Passed && cancellationToken.IsCancellationRequested)
                    {
                        status = ScenarioStatus.Cancelled;
                        steps.Add(NotRun(i, step, StepStatus.Cancelled, "Cancelled before the step started."));
                        continue;
                    }
                    if (status != ScenarioStatus.Passed)
                    {
                        steps.Add(NotRun(i, step, StepStatus.Skipped, null));
                        continue;
                    }

                    var result = await RunStepAsync(i, step, run, cancellationToken).ConfigureAwait(false);
                    steps.Add(result);
                    if (result.Status == StepStatus.Cancelled)
                        status = ScenarioStatus.Cancelled;
                    else if (result.Status != StepStatus.Passed)
                        status = ScenarioStatus.Failed;
                }

                var cleanupError = await CleanupAsync(run).ConfigureAwait(false);
                if (cleanupError != null && status == ScenarioStatus.Passed)
                    status = ScenarioStatus.Failed;
                watch.Stop();
                _logger.Info($"Scenario '{scenario.Name}' finished: {status}.");
                return new ScenarioResult(
                    scenario.Name, status, startedAt, DateTimeOffset.Now, watch.Elapsed, steps, cleanupError);
            }
            finally
            {
                _connection.PrimaryMessageReceived -= onPrimary;
                Interlocked.Exchange(ref _running, 0);
            }
        }

        private static StepResult NotRun(int index, ScenarioStep step, StepStatus status, string detail)
        {
            return new StepResult(index + 1, step.Action, step.Name, status, null, null, TimeSpan.Zero, detail);
        }

        private async Task<StepResult> RunStepAsync(
            int index, ScenarioStep step, Run run, CancellationToken cancellationToken)
        {
            var startedAt = DateTimeOffset.Now;
            var watch = Stopwatch.StartNew();
            StepStatus status;
            string detail;

            using (var stepCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                ArmDeadline(stepCts, step.Timeout);
                var work = ExecuteAsync(step, run, stepCts.Token);
                // The timer's notification can be late, so the elapsed time at completion is checked as well.
                var inTime = work.ContinueWith(_ => watch.Elapsed < step.Timeout,
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                // Not every operation observes the token, so the step is bounded from outside as well.
                var aborted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Task first;
                // The deadline is listed first: work that only finishes after it has passed must not win.
                using (stepCts.Token.Register(() => aborted.TrySetResult(true)))
                    first = await Task.WhenAny(aborted.Task, work).ConfigureAwait(false);

                try
                {
                    if (first != work)
                    {
                        Observe(work);
                        stepCts.Token.ThrowIfCancellationRequested();
                    }
                    detail = await work.ConfigureAwait(false);
                    status = StepStatus.Passed;
                    if (!await inTime.ConfigureAwait(false))
                    {
                        status = StepStatus.Timeout;
                        detail = TimedOut(step, run);
                    }
                }
                catch (Exception ex)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        status = StepStatus.Cancelled;
                        detail = "Cancelled by request.";
                    }
                    else if (stepCts.IsCancellationRequested || watch.Elapsed >= step.Timeout)
                    {
                        status = StepStatus.Timeout;
                        detail = TimedOut(step, run);
                    }
                    else
                    {
                        status = (ex as StepFailedException)?.IsTimeout == true ? StepStatus.Timeout : StepStatus.Failed;
                        detail = ex.Message;
                    }
                }
            }

            watch.Stop();
            var line = $"Step {index + 1} {step.Action}: {status} ({watch.ElapsedMilliseconds} ms) {detail}";
            if (status == StepStatus.Passed)
                _logger.Info(line);
            else
                _logger.Error(line);
            return new StepResult(index + 1, step.Action, step.Name, status, startedAt, DateTimeOffset.Now, watch.Elapsed, detail);
        }

        private static string TimedOut(ScenarioStep step, Run run)
        {
            return $"Timed out after {step.Timeout.TotalSeconds:0.###}s. {DescribePending(step, run)}".Trim();
        }

        private static string DescribePending(ScenarioStep step, Run run)
        {
            if (step.Action != ScenarioAction.Wait)
                return string.Empty;
            var unmatched = run.Inbox.Count(step.Stream, step.Function);
            return unmatched == 0
                ? $"No S{step.Stream}F{step.Function} was received."
                : $"{unmatched} S{step.Stream}F{step.Function} received, none matched the conditions.";
        }

        private async Task<string> ExecuteAsync(ScenarioStep step, Run run, CancellationToken token)
        {
            switch (step.Action)
            {
                case ScenarioAction.Connect:
                    return await ConnectAsync(run, token).ConfigureAwait(false);

                case ScenarioAction.Disconnect:
                    if (!run.OwnsConnection)
                    {
                        if (_connection.State != ProtocolConnectionState.Disconnected)
                            throw new StepFailedException(
                                "The connection was not opened by this scenario; it is left open.");
                        return "Already disconnected.";
                    }
                    // Kept until it succeeds: if this step gives up on it, the cleanup waits for this same stop.
                    var stopping = StopConnectionAsync();
                    run.PendingStop = stopping;
                    await stopping.ConfigureAwait(false);
                    run.PendingStop = null;
                    run.OwnsConnection = false;
                    run.Inbox.Clear();
                    return "Disconnected.";

                case ScenarioAction.EstablishCommunication:
                    if (!await _gem.EstablishCommunicationAsync(token).ConfigureAwait(false))
                        throw GemFailed("Establish Communication");
                    return $"GEM state {_gem.GemState}.";

                case ScenarioAction.RequestOnline:
                    if (!await _gem.RequestOnlineAsync(token).ConfigureAwait(false))
                        throw GemFailed("Request Online");
                    return $"GEM state {_gem.GemState}.";

                case ScenarioAction.Send:
                    return await SendAsync(step, run, token).ConfigureAwait(false);

                case ScenarioAction.Wait:
                    var received = await run.Inbox.TakeAsync(
                        m => m.Stream == step.Stream && m.Function == step.Function
                             && step.Conditions.All(c => SecsItemFields.Matches(m, c)),
                        token).ConfigureAwait(false);
                    run.Remember(step.Name, received);
                    return $"Received {received}";

                case ScenarioAction.Reply:
                    return await ReplyAsync(step, run).ConfigureAwait(false);

                case ScenarioAction.Assert:
                    return AssertFields(step, run);

                case ScenarioAction.Delay:
                    await Task.Delay(step.Delay, token).ConfigureAwait(false);
                    return $"Waited {step.Delay.TotalSeconds:0.###}s.";

                default:
                    throw new StepFailedException($"Unsupported action {step.Action}.");
            }
        }

        private async Task<string> ConnectAsync(Run run, CancellationToken token)
        {
            run.Inbox.Clear();
            var owned = run.OwnsConnection;
            run.OwnsConnection = true;
            try
            {
                await _connection.StartAsync(run.Profile, token).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // Already running: a connection this scenario did not open must not be closed by it.
                run.OwnsConnection = owned;
                throw;
            }

            if (_connection.State != ProtocolConnectionState.Selected)
                throw new StepFailedException(
                    $"Connection failed: HSMS Selected was not reached (state {_connection.State}). See the log for the cause.");
            return "HSMS Selected.";
        }

        private StepFailedException GemFailed(string request)
        {
            var failure = _gem.LastFailure;
            return new StepFailedException(
                $"{request} failed: {failure?.Reason ?? "see log for details."}", failure?.IsTimeout == true);
        }

        private async Task<string> SendAsync(ScenarioStep step, Run run, CancellationToken token)
        {
            var message = step.Message;
            var name = $"S{message.Stream}F{message.Function}";
            var result = await _gem.SendAsync(message, token).ConfigureAwait(false);
            if (!result.IsSuccess)
                throw new StepFailedException($"{name} failed: {result}", result.Status == MessageSendStatus.T3Timeout);
            if (!message.WBit)
                return $"Sent {name}.";

            var reply = result.Reply;
            if (reply.Stream != message.Stream || reply.Function != message.Function + 1)
                throw new StepFailedException($"Unexpected reply to {name}: {reply}");

            // Queued like a primary so a following wait (for example S2F42) can name it.
            run.Inbox.Add(reply);
            run.Remember(step.Name, reply);
            return $"Sent {name}, received {reply}";
        }

        private async Task<string> ReplyAsync(ScenarioStep step, Run run)
        {
            var primary = step.Source == null ? run.LatestPrimary : run.Named(step.Source);
            var reply = step.Message;
            if (!primary.WBit)
                throw new StepFailedException($"{primary.ToHeaderString()} does not expect a reply.");
            if (reply.Stream != primary.Stream || (reply.Function != 0 && reply.Function != primary.Function + 1))
                throw new StepFailedException(
                    $"S{reply.Stream}F{reply.Function} cannot answer {primary.ToHeaderString()}.");

            var message = new SecsMessageData(reply.Stream, reply.Function, false, primary.SystemByte, reply.Item);
            await _gem.ReplyAsync(primary, message).ConfigureAwait(false);
            return $"Replied {message}";
        }

        private static string AssertFields(ScenarioStep step, Run run)
        {
            var message = step.Source == null ? run.Latest : run.Named(step.Source);
            var header = $"S{message.Stream}F{message.Function}";
            foreach (var condition in step.Conditions)
            {
                var field = SecsItemFields.Find(message.Item, condition.Path);
                if (field == null)
                    throw new StepFailedException($"Field {condition.PathText} not found in {message}");
                if (!SecsItemFields.AreEqual(field, condition.Expected))
                    throw new StepFailedException(
                        $"{header}{condition.PathText} expected {condition.Expected} but was {field}.");
            }
            return $"{header} matched {step.Conditions.Count} condition(s).";
        }

        /// <summary>Closes the scenario's connection and returns why that failed, or null.</summary>
        private async Task<string> CleanupAsync(Run run)
        {
            var stop = run.PendingStop;
            if (stop == null && !run.OwnsConnection)
                return null;

            string error;
            try
            {
                // A second StopAsync returns at once while the first is still running, so reuse the first.
                stop = stop ?? StopConnectionAsync();
                if (await Task.WhenAny(stop, Task.Delay(CleanupTimeout)).ConfigureAwait(false) == stop)
                {
                    await stop.ConfigureAwait(false);
                    return null;
                }
                Observe(stop);
                _unfinishedStop = stop;
                error = $"Disconnect after the scenario did not finish within {CleanupTimeout.TotalSeconds:0.###}s.";
            }
            catch (Exception ex)
            {
                error = $"Disconnect after the scenario failed: {ex.Message}";
            }

            _logger.Error(error);
            return error;
        }

        /// <summary>Stops the connection and throws when the adapter could not disconnect.</summary>
        private async Task StopConnectionAsync()
        {
            if (!(_connection is IStopWithResult reporting))
            {
                await _connection.StopAsync().ConfigureAwait(false);
                return;
            }

            var error = await reporting.StopAndReportAsync().ConfigureAwait(false);
            if (error != null)
                throw new InvalidOperationException($"The adapter failed to disconnect: {error.Message}", error);
        }

        private static void Observe(Task task)
        {
            task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        private sealed class StepFailedException : Exception
        {
            public bool IsTimeout { get; }

            public StepFailedException(string message, bool isTimeout = false) : base(message)
            {
                IsTimeout = isTimeout;
            }
        }

        private sealed class Run
        {
            private readonly Dictionary<string, SecsMessageData> _named =
                new Dictionary<string, SecsMessageData>(StringComparer.Ordinal);

            public Run(EquipmentProfile profile) => Profile = profile;

            public EquipmentProfile Profile { get; }
            public Inbox Inbox { get; } = new Inbox();
            public bool OwnsConnection { get; set; }
            /// <summary>A disconnect step's stop that has not succeeded yet.</summary>
            public Task PendingStop { get; set; }
            public SecsMessageData Latest { get; private set; }
            public SecsMessageData LatestPrimary { get; private set; }

            public void Remember(string name, SecsMessageData message)
            {
                Latest = message;
                if (message.IsPrimary)
                    LatestPrimary = message;
                if (name != null)
                    _named[name] = message;
            }

            public SecsMessageData Named(string name) => _named[name];
        }

        /// <summary>Keeps received messages until a wait step takes them, so none is lost between steps.</summary>
        private sealed class Inbox
        {
            private readonly object _lock = new object();
            private readonly List<SecsMessageData> _messages = new List<SecsMessageData>();
            private TaskCompletionSource<bool> _arrived = NewSignal();

            public void Add(SecsMessageData message)
            {
                TaskCompletionSource<bool> arrived;
                lock (_lock)
                {
                    _messages.Add(message);
                    arrived = _arrived;
                    _arrived = NewSignal();
                }
                arrived.TrySetResult(true);
            }

            public void Clear()
            {
                lock (_lock) { _messages.Clear(); }
            }

            public int Count(byte stream, byte function)
            {
                lock (_lock) { return _messages.Count(m => m.Stream == stream && m.Function == function); }
            }

            /// <summary>Removes and returns the oldest matching message, waiting for one if necessary.</summary>
            public async Task<SecsMessageData> TakeAsync(Func<SecsMessageData, bool> match, CancellationToken token)
            {
                var cancelled = NewSignal();
                using (token.Register(() => cancelled.TrySetResult(true)))
                {
                    while (true)
                    {
                        Task arrived;
                        lock (_lock)
                        {
                            token.ThrowIfCancellationRequested();
                            var index = _messages.FindIndex(m => match(m));
                            if (index >= 0)
                            {
                                var message = _messages[index];
                                _messages.RemoveAt(index);
                                return message;
                            }
                            arrived = _arrived.Task;
                        }
                        await Task.WhenAny(arrived, cancelled.Task).ConfigureAwait(false);
                    }
                }
            }

            private static TaskCompletionSource<bool> NewSignal()
            {
                return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }
}
