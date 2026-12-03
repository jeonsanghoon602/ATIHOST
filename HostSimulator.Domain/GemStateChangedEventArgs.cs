using System;

namespace HostSimulator.Domain
{
    public sealed class GemStateChangedEventArgs : EventArgs
    {
        public GemCommunicationState PreviousState { get; }
        public GemCommunicationState NewState { get; }
        public string Reason { get; }

        public GemStateChangedEventArgs(
            GemCommunicationState previousState,
            GemCommunicationState newState,
            string reason)
        {
            PreviousState = previousState;
            NewState = newState;
            Reason = reason ?? string.Empty;
        }

        public override string ToString()
        {
            return $"GEM: {PreviousState} -> {NewState} ({Reason})";
        }
    }
}
