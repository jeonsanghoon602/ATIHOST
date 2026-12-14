using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;
using HostSimulator.Infrastructure.Scenarios;
using HostSimulator.Protocol;

namespace HostSimulator.Poc
{
    /// <summary>Runs one scenario file against a local Equipment Simulator. Loopback only, never for real equipment.</summary>
    internal static class ScenarioCommand
    {
        public const string Usage =
            "Usage: HostSimulator.Poc scenario <scenario.json> <127.0.0.1> <port> <active|passive> <deviceId> [resultDir]";

        public static async Task<int> RunAsync(string[] args)
        {
            if (args.Length < 6
                || !IPAddress.TryParse(args[2], out var address)
                || !int.TryParse(args[3], out var port)
                || (args[4] != "active" && args[4] != "passive")
                || !int.TryParse(args[5], out var deviceId))
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }
            if (!IPAddress.IsLoopback(address))
            {
                Console.Error.WriteLine("Only a loopback address (local Equipment Simulator) is allowed.");
                return 1;
            }

            var resultDirectory = args.Length > 6 ? args[6] : Path.Combine("logs", "scenario-results");
            var logger = new FileLogger("logs");
            using (var cancellation = new CancellationTokenSource())
            {
                ConsoleCancelEventHandler onCancel = (s, e) =>
                {
                    e.Cancel = true;
                    cancellation.Cancel();
                };
                Console.CancelKeyPress += onCancel;
                try
                {
                    var scenario = new JsonScenarioRepository(args[1]).Load();
                    var profile = new EquipmentProfile(
                        "Simulator", args[2], port, args[4] == "active", deviceId, 45, 10, 5, 10, 5, false, 10);

                    ScenarioResult result;
                    using (var manager = new HsmsConnectionManager(
                        () => new Secs4NetAdapter(logger, new MessageFileLogger("logs")), logger))
                    using (var gem = new GemService(manager, logger))
                    {
                        Console.WriteLine("Running '" + scenario.Name + "'. Press Ctrl+C to cancel.");
                        result = await new ScenarioRunner(manager, gem, logger)
                            .RunAsync(scenario, profile, cancellation.Token);
                    }

                    foreach (var step in result.Steps)
                        Console.WriteLine($"{step.Index,3}. {step.Action,-22} {step.Status,-9} {(long)step.Duration.TotalMilliseconds,6} ms  {step.Detail}");
                    var failed = result.FailedStep;
                    Console.WriteLine(failed == null
                        ? "Result: " + result.Status
                        : $"Result: {result.Status} at step {failed.Index} ({failed.Action}): {failed.Detail}");
                    if (result.CleanupError != null)
                        Console.WriteLine("Cleanup: " + result.CleanupError);
                    Console.WriteLine("Saved : " + new JsonScenarioResultWriter(resultDirectory).Write(result));

                    return result.Status == ScenarioStatus.Passed ? 0
                        : result.Status == ScenarioStatus.Cancelled ? 3 : 2;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Failed: " + ex.Message);
                    return 2;
                }
                finally
                {
                    Console.CancelKeyPress -= onCancel;
                }
            }
        }
    }
}
