using System.Text;
using MailKit.Security;

namespace BuildingBlocks.EmailSender.Tests;

/// <summary>End-to-end delivery through a real SMTP server (Mailpit) without authentication.</summary>
public sealed class MailKitEmailSenderTests(OpenMailpitFixture mailpit) : IClassFixture<OpenMailpitFixture>
{
    [Fact]
    public async Task SendAsyncDeliversAnHtmlEmailFromTheConfiguredSender()
    {
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options());

        await sender.SendAsync(recipient, "Invitation", "<p>Hello <b>judge</b></p>", TestContext.Current.CancellationToken);

        var message = await mailpit.SingleMessageToAsync(recipient);
        Assert.Equal("Invitation", message.GetProperty("Subject").GetString());
        Assert.Equal("no-reply@example.test", message.GetProperty("From").GetProperty("Address").GetString());
        Assert.Equal("Block Tests", message.GetProperty("From").GetProperty("Name").GetString());
        Assert.Equal(recipient, Assert.Single(message.GetProperty("To").EnumerateArray()).GetProperty("Address").GetString());
        Assert.Contains("<p>Hello <b>judge</b></p>", message.GetProperty("HTML").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, message.GetProperty("Attachments").GetArrayLength());
    }

    [Fact]
    public async Task SendWithAttachmentsDeliversEveryAttachmentWithItsNameTypeAndBytes()
    {
        // Binary types travel base64-encoded, so their bytes must arrive unchanged (text/* parts get CRLF line endings).
        var recipient = MailpitFixture.NewRecipient();
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 fake score sheet");
        byte[] zip = [0x50, 0x4B, 0x03, 0x04, 0x00, 0x0A, 0x0D, 0xFF, 0x00];
        var sender = MailpitFixture.Sender(mailpit.Options());

        await sender.SendWithAttachmentsAsync(
            recipient, "Results", "<p>Attached</p>",
            [new EmailAttachment("sheet.pdf", pdf, "application/pdf"), new EmailAttachment("sheets.zip", zip, "application/zip")],
            TestContext.Current.CancellationToken);

        var message = await mailpit.SingleMessageToAsync(recipient);
        var id = message.GetProperty("ID").GetString()!;
        var attachments = message.GetProperty("Attachments").EnumerateArray().ToList();
        Assert.Equal(["sheet.pdf", "sheets.zip"], attachments.Select(a => a.GetProperty("FileName").GetString()));
        Assert.Equal(["application/pdf", "application/zip"], attachments.Select(a => a.GetProperty("ContentType").GetString()));
        Assert.Equal(pdf, await mailpit.AttachmentBytesAsync(id, attachments[0].GetProperty("PartID").GetString()!));
        Assert.Equal(zip, await mailpit.AttachmentBytesAsync(id, attachments[1].GetProperty("PartID").GetString()!));
    }

    [Fact]
    public async Task SendWithAnEmptyAttachmentListSendsAPlainHtmlEmail()
    {
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options());

        await sender.SendWithAttachmentsAsync(recipient, "No files", "<p>None</p>", [], TestContext.Current.CancellationToken);

        var message = await mailpit.SingleMessageToAsync(recipient);
        Assert.Equal(0, message.GetProperty("Attachments").GetArrayLength());
    }

    [Fact]
    public async Task EachSendReadsTheCurrentOptionsSoAReloadAppliesWithoutARestart()
    {
        var first = MailpitFixture.NewRecipient();
        var second = MailpitFixture.NewRecipient();
        var monitor = new StaticOptionsMonitor(mailpit.Options());
        var sender = new MailKitEmailSender(monitor);

        await sender.SendAsync(first, "Before", "<p>1</p>", TestContext.Current.CancellationToken);
        monitor.CurrentValue = mailpit.Options(o => o.From = "Reloaded <reloaded@example.test>");
        await sender.SendAsync(second, "After", "<p>2</p>", TestContext.Current.CancellationToken);

        Assert.Equal("no-reply@example.test", (await mailpit.SingleMessageToAsync(first)).GetProperty("From").GetProperty("Address").GetString());
        Assert.Equal("reloaded@example.test", (await mailpit.SingleMessageToAsync(second)).GetProperty("From").GetProperty("Address").GetString());
    }

    /// <summary>Servers repeat the rejected address in their answer, and callers store the error.</summary>
    [Theory]
    [InlineData("someone@example.test", "550")]
    // A full-width letter: MailKit itself refuses it when the server supports international addresses.
    [InlineData("someon\uFF45@example.test", "international")]
    public async Task ARejectedRecipientIsReportedWithoutTheirAddress(string recipient, string reason)
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
#pragma warning disable CA2025 // Awaited below, before the listener is disposed.
        var server = RejectRecipientAsync(listener);
#pragma warning restore CA2025
        var sender = MailpitFixture.Sender(new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port,
            From = "no-reply@example.test",
        });

        var error = await Assert.ThrowsAsync<EmailRejectedException>(
            () => sender.SendAsync(recipient, "Hello", "<p>Hello</p>", TestContext.Current.CancellationToken));

        await server;
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("someon", error.ToString(), StringComparison.Ordinal);
    }

    private static async Task RejectRecipientAsync(System.Net.Sockets.TcpListener listener)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = await listener.AcceptTcpClientAsync(token);
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 ready");
        while (await reader.ReadLineAsync(token) is { } line)
        {
            await writer.WriteLineAsync(line.Split(' ')[0].ToUpperInvariant() switch
            {
                "EHLO" => "250-ready\r\n250 SMTPUTF8",
                "RCPT" => $"550 5.1.1 mailbox unavailable: {line}",
                _ => "250 ok",
            });
        }
    }

    [Fact]
    public async Task StartTlsIsRequestedWhenConfigured()
    {
        // Mailpit here offers no STARTTLS, so MailKit refusing to continue proves the option reaches the connection.
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options(o => o.UseStartTls = true));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            sender.SendAsync(recipient, "Secure", "<p>x</p>", TestContext.Current.CancellationToken));
        Assert.Equal(0, await mailpit.CountMessagesToAsync(recipient));
    }

    [Fact]
    public async Task InvalidConfigurationFailsBeforeConnecting()
    {
        var sender = MailpitFixture.Sender(new SmtpOptions { Host = "unreachable.invalid", Port = 25 });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(MailpitFixture.NewRecipient(), "x", "<p>x</p>", TestContext.Current.CancellationToken));
        Assert.Contains("From", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelledTokenStopsTheSend()
    {
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendAsync(recipient, "x", "<p>x</p>", new CancellationToken(canceled: true)));
        Assert.Equal(0, await mailpit.CountMessagesToAsync(recipient));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task BlankRecipientIsRejected(string? recipient)
    {
        var sender = MailpitFixture.Sender(mailpit.Options());

        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            sender.SendAsync(recipient!, "x", "<p>x</p>", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NullSubjectBodyOrAttachmentsAreRejected()
    {
        var sender = MailpitFixture.Sender(mailpit.Options());
        var recipient = MailpitFixture.NewRecipient();
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() => sender.SendAsync(recipient, null!, "<p>x</p>", token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => sender.SendAsync(recipient, "x", null!, token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => sender.SendWithAttachmentsAsync(recipient, "x", "<p>x</p>", null!, token));
    }

    [Fact]
    public void BuildMessageSetsHeadersHtmlBodyAndAttachments()
    {
        using var message = MailKitEmailSender.BuildMessage(
            "Sender <from@example.test>", "to@example.test", "Subject", "<p>Body</p>",
            [new EmailAttachment("a.txt", "abc"u8.ToArray(), "text/plain")]);

        Assert.Equal("from@example.test", Assert.Single(message.From.Mailboxes).Address);
        Assert.Equal("to@example.test", Assert.Single(message.To.Mailboxes).Address);
        Assert.Equal("Subject", message.Subject);
        Assert.Equal("<p>Body</p>", message.HtmlBody);
        var attachment = Assert.IsAssignableFrom<MimeKit.MimePart>(Assert.Single(message.Attachments));
        Assert.Equal("a.txt", attachment.FileName);
        Assert.Equal("text/plain", attachment.ContentType.MimeType);
    }

    public static TheoryData<string> AttachmentMemoryShapes => ["whole array", "array slice", "memory manager"];

    [Theory]
    [MemberData(nameof(AttachmentMemoryShapes))]
    public void BuildMessageAttachesExactlyTheBytesOfAnyMemoryShape(string shape)
    {
        byte[] expected = [0x25, 0x50, 0x44, 0x46, 0x00, 0xFF];
        using var manager = new WrappedMemoryManager(expected);
        byte[] padded = [0xAA, .. expected, 0xBB];
        ReadOnlyMemory<byte> content = shape switch
        {
            "whole array" => expected.ToArray(),
            "array slice" => padded.AsMemory(1, expected.Length),
            _ => manager.Memory,
        };

        using var message = MailKitEmailSender.BuildMessage(
            "Sender <from@example.test>", "to@example.test", "Subject", "<p>Body</p>",
            [new EmailAttachment("file.bin", content, "application/octet-stream")]);

        var attachment = Assert.IsAssignableFrom<MimeKit.MimePart>(Assert.Single(message.Attachments));
        using var decoded = new MemoryStream();
        attachment.Content!.DecodeTo(decoded, TestContext.Current.CancellationToken);
        Assert.Equal(expected, decoded.ToArray());
    }
}

/// <summary>
/// Memory owned by a <see cref="System.Buffers.MemoryManager{T}"/> (as pooled or native buffers are):
/// <c>MemoryMarshal.TryGetArray</c> returns false for it, exercising the copy fallback.
/// </summary>
internal sealed class WrappedMemoryManager(byte[] source) : System.Buffers.MemoryManager<byte>
{
    private readonly byte[] _buffer = source.ToArray();

    public override Span<byte> GetSpan() => _buffer;

    public override System.Buffers.MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

    public override void Unpin() => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
    }
}

/// <summary>Delivery through an SMTP relay that requires authentication.</summary>
public sealed class AuthenticatedMailKitEmailSenderTests(AuthenticatedMailpitFixture mailpit) : IClassFixture<AuthenticatedMailpitFixture>
{
    [Fact]
    public async Task ConfiguredCredentialsAuthenticateAndDeliver()
    {
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options(o =>
        {
            o.Username = AuthenticatedMailpitFixture.Username;
            o.Password = AuthenticatedMailpitFixture.Password;
        }));

        await sender.SendAsync(recipient, "Authenticated", "<p>ok</p>", TestContext.Current.CancellationToken);

        Assert.Equal("Authenticated", (await mailpit.SingleMessageToAsync(recipient)).GetProperty("Subject").GetString());
    }

    [Fact]
    public async Task WrongPasswordIsRejectedByTheServer()
    {
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options(o =>
        {
            o.Username = AuthenticatedMailpitFixture.Username;
            o.Password = "wrong";
        }));

        await Assert.ThrowsAsync<AuthenticationException>(() =>
            sender.SendAsync(recipient, "x", "<p>x</p>", TestContext.Current.CancellationToken));
        Assert.Equal(0, await mailpit.CountMessagesToAsync(recipient));
    }

    [Fact]
    public async Task WithoutAUsernameTheSenderDoesNotAuthenticate()
    {
        // The relay answers 530 (authentication required) to an unauthenticated sender: proves no credentials are sent.
        var recipient = MailpitFixture.NewRecipient();
        var sender = MailpitFixture.Sender(mailpit.Options());

        var error = await Assert.ThrowsAsync<EmailRejectedException>(() =>
            sender.SendAsync(recipient, "x", "<p>x</p>", TestContext.Current.CancellationToken));
        Assert.Contains("530", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await mailpit.CountMessagesToAsync(recipient));
    }
}
