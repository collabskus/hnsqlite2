using HnSqlite.Core.Storage;

namespace HnSqlite.Tests.Storage;

public sealed class SchemaMigrationsTests
{
    [Fact]
    public void Versions_StartAtOneAndAreContiguous()
    {
        var versions = SchemaMigrations.All.Select(static migration => migration.Version).ToArray();

        Assert.Equal(Enumerable.Range(1, versions.Length), versions);
    }

    [Fact]
    public void LatestVersion_IsTheLastMigration()
    {
        Assert.Equal(SchemaMigrations.All[^1].Version, SchemaMigrations.LatestVersion);
    }

    [Fact]
    public void EveryMigration_HasDescriptionAndStatements()
    {
        Assert.All(SchemaMigrations.All, static migration =>
        {
            Assert.False(string.IsNullOrWhiteSpace(migration.Description));
            Assert.NotEmpty(migration.Statements);
            Assert.All(migration.Statements, static statement => Assert.False(string.IsNullOrWhiteSpace(statement)));
        });
    }

    [Fact]
    public void FirstMigration_IsCompatibleWithTheOriginalSchema()
    {
        var statement = Assert.Single(SchemaMigrations.All[0].Statements);

        Assert.Contains("CREATE TABLE IF NOT EXISTS Items", statement, StringComparison.Ordinal);
        foreach (var column in new[] { "Id", "Type", "By", "Time", "Text", "Parent", "Url", "Score", "Title", "Descendants" })
        {
            Assert.Contains(column, statement, StringComparison.Ordinal);
        }
    }
}
