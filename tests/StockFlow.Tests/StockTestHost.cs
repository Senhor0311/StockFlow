using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace StockFlow.Tests;

internal sealed class TestStore : IDisposable
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Root => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"stockflow-test-{Id:N}");
    public string Path => System.IO.Path.Combine(Root, "stockflow.db");
    public string Report => System.IO.Path.Combine(Root, "catalogue.csv");

    public async Task<long> Sql(string statement)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(Path + suffix);
        File.Delete(Report);
        if (Directory.Exists(Root)) Directory.Delete(Root);
    }
}

internal sealed class StockTestHost : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public readonly Probe Logs = new();
    private readonly WebApplicationFactory<Program> root = new();
    private readonly WebApplicationFactory<Program> app;

    public StockTestHost(TestStore store, bool examples = false)
    {
        var contentRoot = Path.GetFullPath("../../../../../src/StockFlow", AppContext.BaseDirectory);
        app = root.WithWebHostBuilder(builder => builder.UseContentRoot(contentRoot).ConfigureLogging(logging => logging.AddProvider(Logs)));
        var values = new Dictionary<string, string?>
        {
            ["StockFlow__TestId"] = store.Id.ToString(),
            ["StockFlow__Examples"] = examples ? "true" : "false"
        };
        var previous = values.Keys.ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (key, value) in values) Environment.SetEnvironmentVariable(key, value);
            _ = app.Server;
        }
        finally
        {
            foreach (var (key, value) in previous) Environment.SetEnvironmentVariable(key, value);
        }
    }

    public StockClient Session() => new(app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }));

    public async Task<StockClient> SignIn(string name = "robin", string? passcode = null)
    {
        var session = Session();
        await session.SignIn(name, passcode);
        return session;
    }

    public void Dispose()
    {
        app.Dispose();
        root.Dispose();
    }
}

internal sealed class StockClient(HttpClient client) : IDisposable
{
    private string? token, loginId;

    public async Task SignIn(string name, string? passcode = null) =>
        Assert.True(await TrySignIn(name, passcode), $"Sign in failed for {name}");

    public async Task<bool> TrySignIn(string name, string? passcode = null)
    {
        string login = await Html("/SignIn");
        passcode ??= Match(login, "name=\"Username\" value=\"" + Regex.Escape(name) +
            "\"[^>]*>\\s*<input type=\"hidden\" name=\"Password\" value=\"([^\"]+)\"");
        using var signedIn = await client.PostAsync("/SignIn", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = name, ["Password"] = passcode,
            ["__RequestVerificationToken"] = Match(login, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")
        }));
        if (signedIn.StatusCode != HttpStatusCode.Redirect) return false;
        var desk = await Html("/");
        loginId = Match(desk, "data-login=\"([^\"]+)\"");
        token = Match(desk, "data-csrf=\"([^\"]+)\"");
        return true;
    }

    public async Task Switch(string name, string? passcode = null)
    {
        using var logout = await client.PostAsync("/SignIn?handler=Logout", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = token! }));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        token = null;
        await SignIn(name, passcode);
    }

    public Task<string> Html(string path) => client.GetStringAsync(path);
    public Task<HttpResponseMessage> Read(string path) => client.GetAsync("/api/stock" + path);

    public async Task<T> Get<T>(string path) =>
        (await client.GetFromJsonAsync<T>("/api/stock" + path, StockTestHost.Json))!;

    public async Task<HttpResponseMessage> Post<T>(string path, T payload, bool sendToken = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/stock" + path)
        {
            Content = JsonContent.Create(payload, options: StockTestHost.Json)
        };
        request.Headers.Add("X-Stock-Login", loginId);
        if (sendToken && token is not null) request.Headers.Add("X-Stock-CSRF", token);
        return await client.SendAsync(request);
    }

    public async Task<T> Save<T>(string path, object payload)
    {
        using var response = await Post(path, payload);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, StockTestHost.Json)!;
    }

    public async Task<HttpStatusCode> Stale(object payload)
    {
        var actual = loginId;
        loginId = Guid.NewGuid().ToString();
        try { return (await Post("/slips",payload)).StatusCode; }
        finally { loginId = actual; }
    }

    private static string Match(string html, string regex)
    {
        var match = Regex.Match(html, regex);
        Assert.True(match.Success, $"Missing page token for {regex}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public void Dispose() => client.Dispose();
}


internal sealed class Probe : ILoggerProvider, ILogger
{
    public readonly ConcurrentQueue<string> Written = new();
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState,Exception?,string> formatter)
        => Written.Enqueue(formatter(state,error));
}
