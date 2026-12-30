using BirraPoint.Organization.Accounts.Shared;

namespace BirraPoint.Organization.Accounts.PreviewErasure;

/// <summary>What the caller is told before confirming (FR-347).</summary>
internal sealed record Response(
    bool KeepsAccount, IReadOnlyList<ErasureBlock> BlockedBy, IReadOnlyList<Withdrawal> Withdrawals, int PaidBeers);

/// <summary>A competition that the person would leave.</summary>
internal sealed record Withdrawal(Guid Id, string Name, bool Judge, int Beers);
