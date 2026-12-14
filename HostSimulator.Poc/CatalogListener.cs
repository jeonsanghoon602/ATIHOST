using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Catalog;
using HostSimulator.Infrastructure.Logging;
using HostSimulator.Protocol;

namespace HostSimulator.Poc
{
    /// <summary>
    /// Simulator verification entry point: connects, establishes GEM communication and lets the
    /// catalog dispatcher receive and answer S5F1/S6F11. Loopback only, never for real equipment.
    /// </summary>
    internal static class CatalogListener
    {
        public const string Usage =
            "Usage: HostSimulator.Poc catalog <127.0.0.1> <port> <active|passive> <deviceId> [catalogPath]";

        public static async Task<int> RunAsync(string[] args)
        {
            if (args.Length < 5
                || !IPAddress.TryParse(args[1], out var address)
                || !int.TryParse(args[2], out var port)
                || (args[3] != "active" && args[3] != "passive")
                || !int.TryParse(args[4], out var deviceId))
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }
            if (!IPAddress.IsLoopback(address))
            {
                Console.Error.WriteLine("Only a loopback address (local Equipment Simulator) is allowed.");
                return 1;
            }

            var catalogPath = args.Length > 5
                ? args[5]
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Catalog", "sun2-micron.catalog.json");

            var logger = new ConsoleLogger(new FileLogger("logs"));
            try
            {
                var catalog = new JsonCatalogRepository(catalogPath).Load();
                var profile = new EquipmentProfile(
                    "Simulator", args[1], port, args[3] == "active", deviceId, 45, 10, 5, 10, 5, true, 10);

                using (var manager = new HsmsConnectionManager(
                    () => new Secs4NetAdapter(logger, new MessageFileLogger("logs")), logger))
                using (var gem = new GemService(manager, logger))
                using (var dispatcher = new CatalogMessageDispatcher(manager, catalog, logger))
                {
                    // Attach before connecting so reports sent right after Select are not missed.
                    dispatcher.Attach();
                    await manager.StartAsync(profile);
                    if (manager.State != ProtocolConnectionState.Selected)
                    {
                        Console.Error.WriteLine("Connection failed. State: " + manager.State);
                        return 2;
                    }

                    if (!await gem.EstablishCommunicationAsync() || !await gem.RequestOnlineAsync())
                        logger.Warn("GEM Online was not reached; still listening.");

                    Console.WriteLine("Listening with catalog '" + catalog.Name + "'. Press Enter to stop.");
                    Console.ReadLine();
                    await manager.StopAsync();
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Failed: " + ex.Message);
                return 2;
            }
        }

        private sealed class ConsoleLogger : ILogger
        {
            private readonly ILogger _inner;

            public ConsoleLogger(ILogger inner) => _inner = inner;

            public void Info(string message) { Console.WriteLine("INFO  " + message); _inner.Info(message); }
            public void Warn(string message) { Console.WriteLine("WARN  " + message); _inner.Warn(message); }
            public void Error(string message) { Console.WriteLine("ERROR " + message); _inner.Error(message); }
        }
    }
}
