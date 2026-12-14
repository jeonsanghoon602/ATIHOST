using System;
using System.Collections.Generic;
using System.Linq;

namespace HostSimulator.Domain
{
    public enum StepStatus
    {
        Passed,
        Failed,
        Timeout,
        Cancelled,
        Skipped
    }

    public enum ScenarioStatus
    {
        Passed,
        Failed,
        Cancelled
    }

    public sealed class StepResult
    {
        /// <summary>1-based position in the scenario.</summary>
        public int Index { get; }
        public ScenarioAction Action { get; }
        public string Name { get; }
        public StepStatus Status { get; }
        /// <summary>Null for a step that never started.</summary>
        public DateTimeOffset? StartedAt { get; }
        public DateTimeOffset? FinishedAt { get; }
        public TimeSpan Duration { get; }
        public string Detail { get; }

        public StepResult(int index, ScenarioAction action, string name, StepStatus status,
            DateTimeOffset? startedAt, DateTimeOffset? finishedAt, TimeSpan duration, string detail)
        {
            Index = index;
            Action = action;
            Name = name;
            Status = status;
            StartedAt = startedAt;
            FinishedAt = finishedAt;
            Duration = duration;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class ScenarioResult
    {
        public string ScenarioName { get; }
        public ScenarioStatus Status { get; }
        public DateTimeOffset StartedAt { get; }
        public DateTimeOffset FinishedAt { get; }
        public TimeSpan Duration { get; }
        public IReadOnlyList<StepResult> Steps { get; }

        /// <summary>Why closing the scenario's connection failed, or null. Such a run never passes.</summary>
        public string CleanupError { get; }

        /// <summary>The step that ended the run; null when it passed or only the cleanup failed.</summary>
        public StepResult FailedStep => Status == ScenarioStatus.Passed
            ? null
            : Steps.FirstOrDefault(s => s.Status != StepStatus.Passed);

        public ScenarioResult(string scenarioName, ScenarioStatus status, DateTimeOffset startedAt,
            DateTimeOffset finishedAt, TimeSpan duration, IEnumerable<StepResult> steps, string cleanupError = null)
        {
            CleanupError = cleanupError;
            ScenarioName = scenarioName;
            Status = status;
            StartedAt = startedAt;
            FinishedAt = finishedAt;
            Duration = duration;
            Steps = steps.ToList().AsReadOnly();
        }
    }
}
