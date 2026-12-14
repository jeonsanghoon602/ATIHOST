using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    /// <summary>Sends only while the connection session that queued the work is still the current one.</summary>
    internal interface ISessionBoundSender
    {
        long CurrentSession { get; }
        Task<MessageSendResult> SendAsync(SecsMessageData message, long session, CancellationToken cancellationToken);
    }
}
