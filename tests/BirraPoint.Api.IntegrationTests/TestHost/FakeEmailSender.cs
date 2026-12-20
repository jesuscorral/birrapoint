using System.Collections.Concurrent;
using BuildingBlocks.EmailSender;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// Test double — records sent emails in-memory instead of dispatching through MailKit/SMTP.
/// Registered as a singleton (see <see cref="ApiFactory"/>) so tests can inspect deliveries even
/// though the sender runs inside the job worker's own background DI scope, not the request scope.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Instantiated by the DI container via AddSingleton<IEmailSender, FakeEmailSender>().")]
internal sealed class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<(string ToEmail, string Subject, string HtmlBody, IReadOnlyList<EmailAttachment> Attachments)> _sent = new();

    private readonly ConcurrentDictionary<string, byte> _failingRecipients = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<(string ToEmail, string Subject, string HtmlBody, IReadOnlyList<EmailAttachment> Attachments)> Sent => _sent.ToArray();

    /// <summary>Emails delivered to <paramref name="email"/> so far.</summary>
    public int SentCount(string email) => _sent.Count(s => string.Equals(s.ToEmail, email, StringComparison.OrdinalIgnoreCase));

    /// <summary>Test seam: every later send to <paramref name="email"/> throws, as an unreachable SMTP server would.</summary>
    public void FailFor(string email) => _failingRecipients[email] = 0;

    /// <summary>Test seam: later sends to <paramref name="email"/> succeed again, as when the SMTP server comes back.</summary>
    public void Recover(string email) => _failingRecipients.TryRemove(email, out _);

    public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        ThrowWhenFailing(toEmail);
        _sent.Enqueue((toEmail, subject, htmlBody, []));
        return Task.CompletedTask;
    }

    public Task SendWithAttachmentsAsync(
        string toEmail, string subject, string htmlBody,
        IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken)
    {
        ThrowWhenFailing(toEmail);
        _sent.Enqueue((toEmail, subject, htmlBody, attachments));
        return Task.CompletedTask;
    }

    private void ThrowWhenFailing(string toEmail)
    {
        if (_failingRecipients.ContainsKey(toEmail))
        {
            throw new InvalidOperationException("SMTP server unavailable.");
        }
    }
}
