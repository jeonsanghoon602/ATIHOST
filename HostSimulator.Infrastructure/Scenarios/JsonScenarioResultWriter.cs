using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HostSimulator.Domain;
using Newtonsoft.Json;

namespace HostSimulator.Infrastructure.Scenarios
{
    public sealed class JsonScenarioResultWriter
    {
        private readonly string _directory;

        public JsonScenarioResultWriter(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("Directory must not be null or empty.", nameof(directory));
            _directory = directory;
        }

        /// <summary>Writes one result file per run and returns its full path.</summary>
        public string Write(ScenarioResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            var failed = result.FailedStep;
            var document = new
            {
                scenario = result.ScenarioName,
                status = result.Status.ToString(),
                startedAt = result.StartedAt.ToString("o", CultureInfo.InvariantCulture),
                finishedAt = result.FinishedAt.ToString("o", CultureInfo.InvariantCulture),
                durationMs = (long)result.Duration.TotalMilliseconds,
                failedStep = failed == null ? null : (int?)failed.Index,
                failureReason = failed?.Detail ?? result.CleanupError,
                cleanupError = result.CleanupError,
                steps = result.Steps.Select(s => new
                {
                    index = s.Index,
                    action = s.Action.ToString(),
                    name = s.Name,
                    status = s.Status.ToString(),
                    startedAt = s.StartedAt?.ToString("o", CultureInfo.InvariantCulture),
                    finishedAt = s.FinishedAt?.ToString("o", CultureInfo.InvariantCulture),
                    durationMs = (long)s.Duration.TotalMilliseconds,
                    detail = s.Detail
                }).ToArray()
            };

            Directory.CreateDirectory(_directory);
            var invalid = Path.GetInvalidFileNameChars();
            var safeName = new string(result.ScenarioName.Select(c => invalid.Contains(c) ? '_' : c).Take(80).ToArray());
            var stem = safeName + "-" + result.StartedAt.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);

            // Each write has its own temp file, so runs that share a name and start time cannot overwrite each other.
            var tempPath = Path.GetFullPath(Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp"));
            try
            {
                File.WriteAllText(tempPath, JsonConvert.SerializeObject(document, Formatting.Indented), new UTF8Encoding(false));
                return MoveToFreeName(tempPath, stem);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        private string MoveToFreeName(string tempPath, string stem)
        {
            for (var n = 1; ; n++)
            {
                var path = Path.GetFullPath(Path.Combine(_directory, stem + (n == 1 ? "" : "-" + n) + ".json"));
                try
                {
                    // Move never replaces an existing file, so claiming the name and writing it are one step.
                    File.Move(tempPath, path);
                    return path;
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Taken by an earlier or concurrent run; try the next number.
                }
            }
        }
    }
}
