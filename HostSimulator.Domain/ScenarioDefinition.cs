using System;
using System.Collections.Generic;
using System.Linq;

namespace HostSimulator.Domain
{
    public enum ScenarioAction
    {
        Connect,
        Disconnect,
        EstablishCommunication,
        RequestOnline,
        Send,
        Wait,
        Reply,
        Assert,
        Delay
    }

    /// <summary>Expected value of one message field, addressed by child indexes from the root item.</summary>
    public sealed class FieldCondition
    {
        public IReadOnlyList<int> Path { get; }
        public SecsItemData Expected { get; }

        public FieldCondition(IEnumerable<int> path, SecsItemData expected)
        {
            Path = (path ?? Enumerable.Empty<int>()).ToList().AsReadOnly();
            if (Path.Any(i => i < 0))
                throw new ArgumentException("Field path indexes must not be negative.", nameof(path));
            Expected = expected ?? throw new ArgumentNullException(nameof(expected));
        }

        public string PathText => "[" + string.Join(",", Path) + "]";
    }

    public sealed class ScenarioStep
    {
        public ScenarioAction Action { get; }
        /// <summary>Names the message a send or wait step receives, so later steps can refer to it.</summary>
        public string Name { get; }
        public TimeSpan Timeout { get; }
        /// <summary>Message of a send or reply step.</summary>
        public SecsMessageData Message { get; }
        public byte Stream { get; }
        public byte Function { get; }
        public IReadOnlyList<FieldCondition> Conditions { get; }
        /// <summary>Step name an assert reads from or a reply answers; null means the latest received message.</summary>
        public string Source { get; }
        public TimeSpan Delay { get; }

        public ScenarioStep(
            ScenarioAction action,
            TimeSpan timeout,
            string name = null,
            SecsMessageData message = null,
            byte stream = 0,
            byte function = 0,
            IEnumerable<FieldCondition> conditions = null,
            string source = null,
            TimeSpan delay = default)
        {
            Action = action;
            Timeout = timeout;
            Name = name;
            Message = message;
            Stream = stream;
            Function = function;
            Conditions = (conditions ?? Enumerable.Empty<FieldCondition>()).ToList().AsReadOnly();
            Source = source;
            Delay = delay;
        }
    }

    public sealed class ScenarioDefinition
    {
        public static readonly TimeSpan MaxStepTimeout = TimeSpan.FromHours(1);

        public string Name { get; }
        public IReadOnlyList<ScenarioStep> Steps { get; }

        /// <exception cref="ArgumentException">A step is incomplete or refers to a message no earlier step provides.</exception>
        public ScenarioDefinition(string name, IEnumerable<ScenarioStep> steps)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Scenario name is required.", nameof(name));
            Name = name;
            Steps = (steps ?? Enumerable.Empty<ScenarioStep>()).ToList().AsReadOnly();
            if (Steps.Count == 0)
                throw new ArgumentException("Scenario has no steps.", nameof(steps));
            Validate();
        }

        private void Validate()
        {
            var received = new Dictionary<string, ScenarioStep>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var hasReceived = false;
            var hasPrimary = false;

            for (var i = 0; i < Steps.Count; i++)
            {
                var step = Steps[i] ?? throw Invalid(i, "step is null.");
                if (step.Timeout <= TimeSpan.Zero || step.Timeout > MaxStepTimeout)
                    throw Invalid(i, $"timeout must be greater than 0 and at most {MaxStepTimeout.TotalSeconds} seconds.");
                if (step.Name != null && !names.Add(step.Name))
                    throw Invalid(i, $"duplicate step name '{step.Name}'.");

                var receives = false;
                switch (step.Action)
                {
                    case ScenarioAction.Send:
                        if (step.Message == null || step.Message.Function % 2 == 0)
                            throw Invalid(i, "send needs a primary (odd function) message.");
                        receives = step.Message.WBit;
                        break;
                    case ScenarioAction.Wait:
                        if (step.Stream == 0)
                            throw Invalid(i, "wait needs a stream and function.");
                        receives = true;
                        hasPrimary |= step.Function % 2 != 0;
                        break;
                    case ScenarioAction.Reply:
                        if (step.Message == null || step.Message.Function % 2 != 0)
                            throw Invalid(i, "reply needs a secondary (even function) message.");
                        if (step.Source == null)
                        {
                            if (!hasPrimary)
                                throw Invalid(i, "reply needs an earlier wait for a primary message.");
                        }
                        else if (!received.TryGetValue(step.Source, out var target)
                                 || target.Action != ScenarioAction.Wait || target.Function % 2 == 0)
                        {
                            throw Invalid(i, $"'{step.Source}' is not an earlier wait for a primary message.");
                        }
                        break;
                    case ScenarioAction.Assert:
                        if (step.Conditions.Count == 0)
                            throw Invalid(i, "assert needs an expected value.");
                        if (step.Source == null ? !hasReceived : !received.ContainsKey(step.Source))
                            throw Invalid(i, "assert has no earlier received message to read.");
                        break;
                    case ScenarioAction.Delay:
                        if (step.Delay <= TimeSpan.Zero || step.Delay > step.Timeout)
                            throw Invalid(i, "delay must be greater than 0 and not longer than the step timeout.");
                        break;
                }

                if (receives)
                {
                    hasReceived = true;
                    if (step.Name != null)
                        received[step.Name] = step;
                }
            }
        }

        private static ArgumentException Invalid(int index, string reason)
        {
            return new ArgumentException($"Step {index + 1}: {reason}");
        }
    }
}
