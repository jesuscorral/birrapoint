using BirraPoint.Organization.Accounts.Shared;
using BirraPoint.Organization.Domain;
using BuildingBlocks.Payments;
using BuildingBlocks.ProblemDetails;

namespace BirraPoint.Organization.Errors;

/// <summary>Thrown by a Organization slice to signal one of its catalogued domain errors (contracts/rest-api.md §Error catalog).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors",
    Justification = "A OrganizationException always carries a catalogued OrganizationError; parameterless/message-only constructors would create untyped domain errors.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "RCS1194:Implement exception constructors",
    Justification = "Same as CA1032: every OrganizationException must carry a catalogued OrganizationError.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064:Exceptions should be public",
    Justification = "Never crosses the assembly boundary: the module maps it to RFC 7807 itself.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S3871:Exception types should be public",
    Justification = "Never crosses the assembly boundary: it is mapped to RFC 7807 inside the API.")]
internal sealed class OrganizationException : Exception
{
    public OrganizationError ErrorType { get; }

    public IReadOnlyDictionary<string, object?> Extensions { get; }

    public OrganizationException(
        OrganizationError errorType,
        string? detail = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
        : base(detail ?? OrganizationErrorCatalog.Entries[errorType].Title)
    {
        ErrorType = errorType;
        Extensions = extensions ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    /// <summary>Registration refused because of the window, saying how it stands (FR-189).</summary>
    public static OrganizationException RegistrationClosed(RegistrationState state, string detail) => new(
        OrganizationError.RegistrationClosed,
        detail,
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["registrationState"] = state.ToString() });

    /// <summary>A beer the brewer can no longer change, and why (FR-266).</summary>
    public static OrganizationException EntryLocked(string reason) => new(
        OrganizationError.EntryLocked,
        "This beer can no longer be changed.",
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = reason });

    /// <summary>The payment provider did not do what was asked, and whether trying again can help.</summary>
    public static OrganizationException PaymentsUnavailable(PaymentException cause) => new(
        OrganizationError.PaymentsUnavailable,
        "The payment provider is not available.",
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["retryable"] = cause.Error is PaymentError.ProviderUnavailable or PaymentError.AlreadyInProgress });

    /// <summary>The payment was already paid or cancelled.</summary>
    public static OrganizationException PaymentNotPending(EntryPaymentStatus status) => new(
        OrganizationError.PaymentNotPending,
        "This payment is no longer pending.",
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = status.ToString() });

    /// <summary>The person takes part in competitions that need them for now (FR-355).</summary>
    public static OrganizationException ErasureBlocked(IReadOnlyList<ErasureBlock> competitions) => new(
        OrganizationError.ErasureBlocked,
        "The person takes part in a competition that has not finished.",
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["competitions"] = competitions });

    /// <summary>Maps the exception to its catalogued ProblemDetails shape.</summary>
    internal static ProblemMapping ToProblem(OrganizationException exception)
    {
        var (urn, status, title) = OrganizationErrorCatalog.Entries[exception.ErrorType];
        return new ProblemMapping(urn, status, title, exception.Message, exception.Extensions);
    }
}
