using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

public class Program
{
    private const string HnBaseUrl = "https://hacker-news.firebaseio.com/v0";
    private const string DbFileName = "hackernews.sqlite";
    private static HttpClient? _httpClient;
    private static SqliteConnection? _dbConnection;
    private static long _lastMaxItemId = 0;

    public static async Task Main(string[] args)
    {
        _httpClient = new HttpClient();

        Directory.CreateDirectory("logs");
        InitializeDatabase();

        Log("Monitoring Hacker News for new items. Press Ctrl+C to exit.");

        var timer = new System.Threading.Timer(
            async _ => await CheckForNewItems(),
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(30) // Check for new items every 30 seconds
        );

        // Keep the application running
        await Task.Delay(-1);
    }

    private static void Log(string message)
    {
        // Log to console first, so the user always sees it.
        Console.WriteLine(message);

        // Then attempt to log to a file.
        try
        {
            string fileName = Path.Combine("logs", $"logs-{DateTime.UtcNow:yyyy-MM-dd}.txt");
            string logLine = $"{DateTime.UtcNow:o} | {message}{Environment.NewLine}";
            File.AppendAllText(fileName, logLine);
        }
        catch (Exception ex)
        {
            // If file logging fails, write an error to the console.
            // This prevents a logging issue from crashing the entire application.
            Console.WriteLine($"CRITICAL: Could not write to log file. Error: {ex.Message}");
        }
    }

    private static void InitializeDatabase()
    {
        _dbConnection = new SqliteConnection($"Data Source={DbFileName}");
        _dbConnection.Open();

        var createTableCommand = _dbConnection.CreateCommand();
        createTableCommand.CommandText =
        @"
            CREATE TABLE IF NOT EXISTS Items (
                Id INTEGER PRIMARY KEY,
                Type TEXT,
                By TEXT,
                Time INTEGER,
                Text TEXT,
                Parent INTEGER,
                Url TEXT,
                Score INTEGER,
                Title TEXT,
                Descendants INTEGER
            )
        ";
        createTableCommand.ExecuteNonQuery();

        // Get the last known max item ID from the database
        var maxIdCommand = _dbConnection.CreateCommand();
        maxIdCommand.CommandText = "SELECT MAX(Id) FROM Items";
        var result = maxIdCommand.ExecuteScalar();
        if (result != DBNull.Value)
        {
            _lastMaxItemId = Convert.ToInt64(result);
        }

        Log($"Database initialized. Last known item ID: {_lastMaxItemId}");
    }

    private static async Task CheckForNewItems()
    {
        if (_httpClient == null) return;

        try
        {
            var currentMaxItem = await _httpClient.GetFromJsonAsync<long>($"{HnBaseUrl}/maxitem.json");

            if (_lastMaxItemId == 0)
            {
                // First run, start with the last 100 items
                _lastMaxItemId = currentMaxItem - 100;
                Log($"First run. Starting from item ID: {_lastMaxItemId}");
            }

            if (currentMaxItem > _lastMaxItemId)
            {
                Log($"New items found. Fetching from {_lastMaxItemId + 1} to {currentMaxItem}.");
                for (long i = _lastMaxItemId + 1; i <= currentMaxItem; i++)
                {
                    await ProcessItem(i);
                }
                _lastMaxItemId = currentMaxItem;
            }
            else
            {
                Log("No new items found.");
            }
        }
        catch (Exception ex)
        {
            Log($"An error occurred while checking for items: {ex.Message}");
        }
    }

    private static async Task ProcessItem(long itemId)
    {
        if (_httpClient == null || _dbConnection == null) return;
        try
        {
            var item = await _httpClient.GetFromJsonAsync<HnItem>($"{HnBaseUrl}/item/{itemId}.json");

            if (item != null && !item.Deleted)
            {
                var command = _dbConnection.CreateCommand();
                command.CommandText =
                @"
                    INSERT OR REPLACE INTO Items (Id, Type, By, Time, Text, Parent, Url, Score, Title, Descendants)
                    VALUES ($id, $type, $by, $time, $text, $parent, $url, $score, $title, $descendants)
                ";

                command.Parameters.AddWithValue("$id", item.Id);
                command.Parameters.AddWithValue("$type", item.Type ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$by", item.By ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$time", item.Time);
                command.Parameters.AddWithValue("$text", item.Text ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$parent", item.Parent ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$url", item.Url ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$score", item.Score ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$title", item.Title ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("$descendants", item.Descendants ?? (object)DBNull.Value);

                await command.ExecuteNonQueryAsync();
                Log($"Upserted item {item.Id} ({item.Type})");
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to process item {itemId}: {ex.Message}");
        }
    }
}

public class HnItem
{
    public long Id { get; set; }
    public bool Deleted { get; set; }
    public string? Type { get; set; }
    public string? By { get; set; }
    public long Time { get; set; }
    public string? Text { get; set; }
    public long? Parent { get; set; }
    [JsonPropertyName("kids")]
    public List<long>? Kids { get; set; }
    public string? Url { get; set; }
    public int? Score { get; set; }
    public string? Title { get; set; }
    public int? Descendants { get; set; }
}

