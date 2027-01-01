using System.Globalization;
using Microsoft.JSInterop;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StockFlow;

public sealed class Bridge(IJSRuntime js, string login)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { Converters = { new JsonStringEnumConverter() } };

    public async Task<T> Call<T>(string path, object? payload = null)
    {
        try
        {
            await using var reference = await js.InvokeAsync<IJSStreamReference>("stockFlow", login, path,
                payload == null ? null : JsonSerializer.Serialize(payload,Json));
            await using var stream = await reference.OpenReadStreamAsync(32 * 1024 * 1024);
            var reply = await JsonSerializer.DeserializeAsync<JsonElement>(stream);
            var code = reply[0].GetInt32();
            var body = reply[1].GetString()!;
            if (code is >= 400 and < 500)
            {
                var reason = body.StartsWith('{') && JsonDocument.Parse(body).RootElement.TryGetProperty("error",out var why)
                    ? why.GetString() : "Check your session, permissions and fields.";
                throw new StockProblem(reason!, code);
            }
            if (code != 200) throw new IOException();
            return JsonSerializer.Deserialize<T>(body,Json) ?? throw new IOException();
        }
        catch (StockProblem) { throw; }
        catch { throw new StockProblem("Unconfirmed. Check the server before trying again.",503); }
    }

    public static decimal? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!decimal.TryParse(text.Trim().Replace(',','.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var number)) throw new StockProblem("Enter a decimal quantity.");
        return number;
    }
    public static DateTimeOffset PaperTime(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Unspecified),TimeSpan.FromHours(2));
    public static string Time(DateTime utc) => utc.AddHours(2).ToString("dd MMM yyyy HH:mm:ss",CultureInfo.InvariantCulture);
    public static string Place(PlaceView p) => $"{p.Kind} {p.Label}";
}
public sealed record LoginView(string Login, string Role);
public sealed record Lookup(Posted? Result);
public sealed record Pending(string Action, Guid Request, string Path, object Data);
