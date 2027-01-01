namespace BuildingBlocks.EmailSender;

/// <summary>
/// The SMTP server refused a command, or an address is not valid. It only has codes: servers often repeat the address of
/// the recipient in their answer, and callers store or queue the exceptions they get. For the same reason it never has an
/// inner exception.
/// </summary>
public sealed class EmailRejectedException : Exception
{
    public EmailRejectedException()
    {
    }

    public EmailRejectedException(string message)
        : base(message)
    {
    }

    public EmailRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
