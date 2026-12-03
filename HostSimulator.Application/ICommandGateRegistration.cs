using System;

namespace HostSimulator.Application
{
    internal interface ICommandGateRegistration
    {
        void RegisterCommandGate(Func<byte, byte, bool> gate);
    }
}
