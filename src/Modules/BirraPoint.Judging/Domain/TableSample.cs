namespace BirraPoint.Judging.Domain;

/// <summary>Composite PK (TastingTableId, BeerEntryId); an entry belongs to at most one table. Changed only through
/// <see cref="TastingTable"/>.</summary>
internal class TableSample : TimestampedRow
{
    // For EF Core only.
    private TableSample()
    {
    }

    public TableSample(Guid tastingTableId, Guid beerEntryId, int? sequenceOrder = null)
    {
        TastingTableId = tastingTableId;
        BeerEntryId = beerEntryId;
        SequenceOrder = sequenceOrder;
    }

    public Guid TastingTableId { get; private set; }

    public Guid BeerEntryId { get; private set; }

    /// <summary>Null until the order is fixed, then 1..M unique within the table (US6).</summary>
    public int? SequenceOrder { get; private set; }

    /// <summary>Places the sample in the table's fixed tasting order (US6).</summary>
    public void Sequence(int sequenceOrder) => SequenceOrder = sequenceOrder;
}
