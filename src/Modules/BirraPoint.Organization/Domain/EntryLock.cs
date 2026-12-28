namespace BirraPoint.Organization.Domain;

/// <summary>Why a brewer can no longer change a beer (FR-266).</summary>
internal static class EntryLock
{
    public const string Withdrawn = "withdrawn";
    public const string Expired = "expired";

    /// <summary>Only for withdrawing: a beer waiting for payment is cancelled with its payment (FR-303).</summary>
    public const string PaymentPending = "payment-pending";
    public const string RegistrationClosed = "registration-closed";
    public const string AtTable = "at-table";

    /// <summary>Null while the beer can be changed. A full competition is still an open window.</summary>
    public static string? ReasonFor(BeerEntryStatus status, RegistrationState registration, bool atTable)
    {
        if (status == BeerEntryStatus.Withdrawn)
        {
            return Withdrawn;
        }

        if (status == BeerEntryStatus.Expired)
        {
            return Expired;
        }

        if (!registration.IsWindowOpen())
        {
            return RegistrationClosed;
        }

        return atTable ? AtTable : null;
    }
}
