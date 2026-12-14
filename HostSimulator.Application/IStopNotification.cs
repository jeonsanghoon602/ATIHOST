using System;
using System.Threading.Tasks;

namespace HostSimulator.Application
{
    /// <summary>Raised when the user stops the connection, as opposed to losing it.</summary>
    internal interface IStopNotification
    {
        event EventHandler Stopped;
    }

    /// <summary>A stop that also reports a disconnect error the public StopAsync only logs.</summary>
    internal interface IStopWithResult
    {
        /// <summary>Stops like StopAsync and returns why the adapter failed to disconnect, or null.</summary>
        Task<Exception> StopAndReportAsync();
    }
}
