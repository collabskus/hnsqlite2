namespace HnSqlite.Core.Storage;

public sealed record SchemaMigration(int Version, string Description, IReadOnlyList<string> Statements);
