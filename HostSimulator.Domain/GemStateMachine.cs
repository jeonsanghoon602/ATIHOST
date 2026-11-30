using System;

namespace HostSimulator.Domain
{
    public sealed class GemStateMachine
    {
        private readonly object _lock = new object();
        private readonly ILogger _logger;

        public GemCommunicationState CurrentState { get; private set; } = GemCommunicationState.Disabled;

        public event EventHandler<GemStateChangedEventArgs> StateChanged;

        public GemStateMachine(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public bool TryTransition(GemCommunicationState target, string reason)
        {
            lock (_lock)
            {
                if (!IsValidTransition(CurrentState, target))
                {
                    _logger.Warn($"Invalid GEM transition: {CurrentState} -> {target} ({reason})");
                    return false;
                }

                var previous = CurrentState;
                CurrentState = target;
                _logger.Info($"GEM state: {previous} -> {target} ({reason})");
                StateChanged?.Invoke(this, new GemStateChangedEventArgs(previous, target, reason));
                return true;
            }
        }

        public void Reset(string reason)
        {
            lock (_lock)
            {
                var previous = CurrentState;
                if (previous == GemCommunicationState.Disabled)
                    return;

                CurrentState = GemCommunicationState.Disabled;
                _logger.Info($"GEM state reset: {previous} -> Disabled ({reason})");
                StateChanged?.Invoke(this, new GemStateChangedEventArgs(previous, GemCommunicationState.Disabled, reason));
            }
        }

        public bool IsCommandAllowed(byte stream, byte function)
        {
            lock (_lock)
            {
                if (IsAlwaysAllowed(stream, function))
                    return true;

                return CurrentState == GemCommunicationState.Online;
            }
        }

        public static bool IsValidTransition(GemCommunicationState from, GemCommunicationState to)
        {
            switch (from)
            {
                case GemCommunicationState.Disabled:
                    return to == GemCommunicationState.NotCommunicating;

                case GemCommunicationState.NotCommunicating:
                    return to == GemCommunicationState.CommunicationEstablished
                        || to == GemCommunicationState.Disabled;

                case GemCommunicationState.CommunicationEstablished:
                    return to == GemCommunicationState.Online
                        || to == GemCommunicationState.Offline
                        || to == GemCommunicationState.NotCommunicating
                        || to == GemCommunicationState.Disabled;

                case GemCommunicationState.Online:
                    return to == GemCommunicationState.Offline
                        || to == GemCommunicationState.NotCommunicating
                        || to == GemCommunicationState.Disabled;

                case GemCommunicationState.Offline:
                    return to == GemCommunicationState.Online
                        || to == GemCommunicationState.NotCommunicating
                        || to == GemCommunicationState.Disabled;

                default:
                    return false;
            }
        }

        private static bool IsAlwaysAllowed(byte stream, byte function)
        {
            if (stream == 1 && (function == 13 || function == 14))
                return true;
            if (stream == 1 && (function == 17 || function == 18))
                return true;
            if (stream == 1 && (function == 15 || function == 16))
                return true;
            if (stream == 1 && (function == 1 || function == 2))
                return true;
            if (stream == 9)
                return true;
            return false;
        }
    }
}
