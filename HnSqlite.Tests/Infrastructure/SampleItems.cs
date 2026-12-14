using System.Globalization;

namespace HnSqlite.Tests.Infrastructure;

public static class SampleItems
{
    public const long BaseTime = 1_700_000_000;

    public static string Story(long id, string title = "A story", int score = 10, int descendants = 0) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"by":"author{{id}}","descendants":{{descendants}},"id":{{id}},"kids":[{{id + 1000}},{{id + 2000}}],"score":{{score}},"time":{{BaseTime + id}},"title":"{{title}}","type":"story","url":"https://example.com/{{id}}"}""");

    public static string Comment(long id, long parent, string text = "Hello") =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"by":"commenter{{id}}","id":{{id}},"parent":{{parent}},"text":"{{text}}","time":{{BaseTime + id}},"type":"comment"}""");

    public static string Deleted(long id) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"deleted":true,"id":{{id}},"time":{{BaseTime + id}},"type":"comment"}""");

    public static string Dead(long id) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"by":"spammer","dead":true,"id":{{id}},"time":{{BaseTime + id}},"title":"Dead story","type":"story"}""");

    public static string Poll(long id, long firstOption, long secondOption) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"by":"pollster","descendants":0,"id":{{id}},"parts":[{{firstOption}},{{secondOption}}],"score":5,"time":{{BaseTime + id}},"title":"Which one?","type":"poll"}""");

    public static string PollOption(long id, long poll) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"by":"pollster","id":{{id}},"poll":{{poll}},"score":3,"text":"Option {{id}}","time":{{BaseTime + id}},"type":"pollopt"}""");
}
