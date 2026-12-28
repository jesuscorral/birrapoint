using Microsoft.AspNetCore.Http;

namespace BirraPoint.Organization.Errors;

/// <summary>Urn/status/title metadata for each <see cref="OrganizationError"/>, per contracts/rest-api.md §Error catalog.</summary>
internal static class OrganizationErrorCatalog
{
    public static readonly IReadOnlyDictionary<OrganizationError, (string Urn, int Status, string Title)> Entries =
        new Dictionary<OrganizationError, (string, int, string)>
        {
            [OrganizationError.InvalidImportFile] = ("urn:birrapoint:invalid-import-file", StatusCodes.Status400BadRequest, "Invalid import file"),
            [OrganizationError.UnresolvedImportRows] = ("urn:birrapoint:unresolved-import-rows", StatusCodes.Status409Conflict, "Unresolved import rows"),
            [OrganizationError.TablesStillOpen] = ("urn:birrapoint:tables-still-open", StatusCodes.Status409Conflict, "Tables still open"),
            [OrganizationError.JudgeAlreadyActive] = ("urn:birrapoint:judge-already-active", StatusCodes.Status409Conflict, "Judge already active"),
            [OrganizationError.InvalidStateTransition] = ("urn:birrapoint:invalid-state-transition", StatusCodes.Status409Conflict, "Invalid state transition"),
            [OrganizationError.PublicationIncomplete] = ("urn:birrapoint:publication-incomplete", StatusCodes.Status409Conflict, "Publication incomplete"),
            [OrganizationError.RegistrationClosed] = ("urn:birrapoint:registration-closed", StatusCodes.Status409Conflict, "Registration closed"),
            [OrganizationError.AlreadyApplied] = ("urn:birrapoint:already-applied", StatusCodes.Status409Conflict, "Already applied"),
            [OrganizationError.SelectionFrozen] = ("urn:birrapoint:selection-frozen", StatusCodes.Status409Conflict, "Selection frozen"),
            [OrganizationError.JudgeSeated] = ("urn:birrapoint:judge-seated", StatusCodes.Status409Conflict, "Judge seated at a table"),
            [OrganizationError.EntryLimitReached] = ("urn:birrapoint:entry-limit-reached", StatusCodes.Status409Conflict, "Entry limit reached"),
            [OrganizationError.EmailNotVerified] = ("urn:birrapoint:email-not-verified", StatusCodes.Status409Conflict, "Email not verified"),
            [OrganizationError.CategoryInUse] = ("urn:birrapoint:category-in-use", StatusCodes.Status409Conflict, "Category in use"),
            [OrganizationError.EntryLocked] = ("urn:birrapoint:entry-locked", StatusCodes.Status409Conflict, "Entry locked"),
            [OrganizationError.ConcurrentEdit] = ("urn:birrapoint:concurrent-edit", StatusCodes.Status409Conflict, "Concurrent edit"),
            [OrganizationError.InvalidWebhookSignature] = ("urn:birrapoint:invalid-webhook-signature", StatusCodes.Status400BadRequest, "Invalid webhook signature"),
            [OrganizationError.PaymentsUnavailable] = ("urn:birrapoint:payments-unavailable", StatusCodes.Status503ServiceUnavailable, "Payments unavailable"),
            [OrganizationError.PaymentAccountRequired] = ("urn:birrapoint:payment-account-required", StatusCodes.Status409Conflict, "Payment account required"),
            [OrganizationError.PriceLocked] = ("urn:birrapoint:price-locked", StatusCodes.Status409Conflict, "Price locked"),
            [OrganizationError.PriceChanged] = ("urn:birrapoint:price-changed", StatusCodes.Status409Conflict, "Price changed"),
            [OrganizationError.PaymentsPaused] = ("urn:birrapoint:payments-paused", StatusCodes.Status409Conflict, "Payments paused"),
            [OrganizationError.PaymentExpired] = ("urn:birrapoint:payment-expired", StatusCodes.Status409Conflict, "Payment expired"),
            [OrganizationError.PaymentNotPending] = ("urn:birrapoint:payment-not-pending", StatusCodes.Status409Conflict, "Payment not pending"),
        };
}
