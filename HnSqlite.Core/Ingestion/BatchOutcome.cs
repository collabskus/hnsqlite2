namespace HnSqlite.Core.Ingestion;

public readonly record struct BatchOutcome(int Stored, int Failed);
