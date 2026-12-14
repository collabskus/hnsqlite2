using System.Text.Json;
using HnSqlite.Core.HackerNews;
using HnSqlite.Tests.Infrastructure;

namespace HnSqlite.Tests.HackerNews;

public sealed class HackerNewsJsonContextTests
{
    [Fact]
    public void Story_IsDeserialized()
    {
        var item = Deserialize(SampleItems.Story(42, "Show HN: Test", score: 77, descendants: 5));

        Assert.NotNull(item);
        Assert.Equal(42, item.Id);
        Assert.Equal("story", item.Type);
        Assert.Equal("author42", item.By);
        Assert.Equal(SampleItems.BaseTime + 42, item.Time);
        Assert.Equal("Show HN: Test", item.Title);
        Assert.Equal("https://example.com/42", item.Url);
        Assert.Equal(77, item.Score);
        Assert.Equal(5, item.Descendants);
        Assert.Equal(new long[] { 1042, 2042 }, item.Kids);
        Assert.False(item.Deleted);
        Assert.False(item.Dead);
    }

    [Fact]
    public void Comment_IsDeserialized()
    {
        var item = Deserialize(SampleItems.Comment(7, parent: 3, text: "Nice"));

        Assert.NotNull(item);
        Assert.Equal("comment", item.Type);
        Assert.Equal(3, item.Parent);
        Assert.Equal("Nice", item.Text);
        Assert.Null(item.Title);
        Assert.Null(item.Score);
    }

    [Fact]
    public void DeletedAndDeadFlags_AreDeserialized()
    {
        var deleted = Deserialize(SampleItems.Deleted(9));
        var dead = Deserialize(SampleItems.Dead(10));

        Assert.NotNull(deleted);
        Assert.True(deleted.Deleted);
        Assert.Null(deleted.By);
        Assert.NotNull(dead);
        Assert.True(dead.Dead);
    }

    [Fact]
    public void PollAndPollOption_AreDeserialized()
    {
        var poll = Deserialize(SampleItems.Poll(100, 101, 102));
        var option = Deserialize(SampleItems.PollOption(101, 100));

        Assert.NotNull(poll);
        Assert.Equal(new long[] { 101, 102 }, poll.Parts);
        Assert.NotNull(option);
        Assert.Equal(100, option.Poll);
        Assert.Equal("pollopt", option.Type);
    }

    [Fact]
    public void JsonNull_IsDeserializedAsNull()
    {
        Assert.Null(Deserialize("null"));
    }

    [Fact]
    public void UnknownPropertiesAndNumericStrings_AreTolerated()
    {
        var item = Deserialize("""{"id":"55","type":"job","future":{"nested":true},"time":1}""");

        Assert.NotNull(item);
        Assert.Equal(55, item.Id);
        Assert.Equal("job", item.Type);
    }

    [Fact]
    public void MaxItem_IsDeserialized()
    {
        var value = JsonSerializer.Deserialize("46123456", HackerNewsJsonContext.Default.Int64);

        Assert.Equal(46_123_456, value);
    }

    private static HackerNewsItem? Deserialize(string json) =>
        JsonSerializer.Deserialize(json, HackerNewsJsonContext.Default.HackerNewsItem);
}
