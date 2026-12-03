using MassTransit;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Common.Messaging;

/// <summary>Logs a fault that survived every retry, with the message type, its id and the receiving queue (one
/// per consumer) only, never the body (FR-126). Sits outside the retry filter, so it sees only the final exception.</summary>
internal sealed partial class FinalFaultLoggingFilter<T>(ILogger<FinalFaultLoggingFilter<T>> logger) : IFilter<ConsumeContext<T>>
    where T : class
{
    public void Probe(ProbeContext context) => context.CreateFilterScope("finalFaultLogging");

    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next.Send(context).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Faulted(logger, ex, typeof(T).Name, context.MessageId, context.ReceiveContext.InputAddress.AbsolutePath);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Message {MessageType} {MessageId} failed all attempts on {Queue} and moves to its error queue.")]
    private static partial void Faulted(ILogger logger, Exception exception, string messageType, Guid? messageId, string queue);
}
