using System;
using System.Threading;
using System.Threading.Tasks;

namespace HostSimulator.Domain
{
    public interface IGemService : IDisposable
    {
        GemCommunicationState GemState { get; }
        /// <summary>Cause of the latest failed Establish Communication or Online request; null after it succeeds.</summary>
        GemFailure LastFailure { get; }
        event EventHandler<GemStateChangedEventArgs> GemStateChanged;

        Task<bool> EstablishCommunicationAsync(CancellationToken cancellationToken = default);
        Task<bool> RequestOnlineAsync(CancellationToken cancellationToken = default);
        Task<bool> RequestOfflineAsync(CancellationToken cancellationToken = default);
        Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default);
        Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage);
        bool IsCommandAllowed(byte stream, byte function);
    }
}
