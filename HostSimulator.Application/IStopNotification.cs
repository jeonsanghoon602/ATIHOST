using System;

namespace HostSimulator.Application
{
    /// <summary>Raised when the user stops the connection, as opposed to losing it.</summary>
    internal interface IStopNotification
    {
        event EventHandler Stopped;
    }
}
