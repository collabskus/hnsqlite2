namespace HnSqlite.Core.Ingestion;

public sealed record IngestionResult(
    long MaxItemId,
    long HighWaterMark,
    int NewItemsStored,
    int NewItemsFailed,
    int RetriedItemsRecovered,
    int RetriedItemsFailed,
    TimeSpan Elapsed)
{
    public bool HasActivity => NewItemsStored + NewItemsFailed + RetriedItemsRecovered + RetriedItemsFailed > 0;
}
