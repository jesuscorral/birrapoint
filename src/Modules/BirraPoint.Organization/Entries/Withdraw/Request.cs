using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.Withdraw;

/// <summary>Takes one of the caller's beers out of the competition (FR-271). False when the account has no such beer.</summary>
internal sealed record Request(Guid EntryId) : ICommand<bool>;
