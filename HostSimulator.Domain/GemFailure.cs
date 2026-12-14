namespace HostSimulator.Domain
{
    /// <summary>Why a GEM request initiated by the host did not succeed.</summary>
    public sealed class GemFailure
    {
        public string Reason { get; }
        public bool IsTimeout { get; }

        public GemFailure(string reason, bool isTimeout = false)
        {
            Reason = reason ?? string.Empty;
            IsTimeout = isTimeout;
        }
    }
}
