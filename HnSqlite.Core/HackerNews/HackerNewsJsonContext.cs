using System.Text.Json;
using System.Text.Json.Serialization;

namespace HnSqlite.Core.HackerNews;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(HackerNewsItem))]
[JsonSerializable(typeof(long))]
public sealed partial class HackerNewsJsonContext : JsonSerializerContext
{
}
