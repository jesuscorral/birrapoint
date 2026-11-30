namespace BirraPoint.Organization.Domain;

/// <summary>One organizer-defined category of the wizard's categories step, as <see cref="Competition.SetCategories"/> takes it.</summary>
internal sealed record CategoryDraft(string Name, int DisplayOrder, IReadOnlyList<string> StyleCodes);
