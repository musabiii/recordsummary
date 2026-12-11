using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace RecordSummary;

internal sealed record ApiExpense(DateTimeOffset Date, string Provider, string Model,
    long? PromptTokens, long? CompletionTokens, decimal? Amount, string? Currency, decimal? Rubles);

internal static class ApiExpenses
{
    public const string SummaryPrefix = "Расходы на саммари: ";

    static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RecordSummary", "api-expenses");
    static readonly HttpClient RatesHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    static readonly ConcurrentDictionary<DateOnly, decimal> UsdRates = new();
    public static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static async Task<ApiExpense> RecordAsync(string host, string configuredModel, JsonNode? response)
    {
        var date = DateTimeOffset.UtcNow;
        var usage = response?["usage"] as JsonObject;
        var provider = host switch { "routerai.ru" => "RouterAI", "openrouter.ai" => "OpenRouter", _ => host };
        var model = ReadString(response?["model"]);
        var amount = ReadCost(usage?["cost"]);
        var currency = host switch
        {
            "routerai.ru" => "RUB",
            "openrouter.ai" => "USD",
            _ => ReadString(usage?["currency"])?.ToUpperInvariant(),
        };
        decimal? rubles = (currency, amount) switch
        {
            ("RUB", _) or ("USD", 0m) => amount,
            ("USD", decimal dollars) => dollars * await UsdRateAsync(DateOnly.FromDateTime(date.ToOffset(TimeSpan.FromHours(3)).Date)),
            _ => null,
        };
        var expense = new ApiExpense(date, provider, string.IsNullOrWhiteSpace(model) ? configuredModel : model,
            ReadTokens(usage?["prompt_tokens"]), ReadTokens(usage?["completion_tokens"]), amount, currency, rubles);
        await SaveAsync(expense);
        return expense;
    }

    static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    static long? ReadTokens(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<long>(out var tokens) && tokens >= 0 ? tokens : null;

    internal static decimal? ReadCost(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (!value.TryGetValue<decimal>(out var amount) &&
            !decimal.TryParse(ReadString(value), NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) return null;
        return amount >= 0m ? amount : null;
    }

    static async Task<decimal?> UsdRateAsync(DateOnly date)
    {
        if (UsdRates.TryGetValue(date, out var cached)) return cached;
        try
        {
            var day = date.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
            var xml = await RatesHttp.GetByteArrayAsync($"https://www.cbr.ru/scripts/XML_daily.asp?date_req={day}");
            using var stream = new MemoryStream(xml);
            // Загрузка из потока позволяет XML-декларации указать кодировку Windows-1251.
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            var rate = ReadUsdRate(XDocument.Load(stream));
            if (rate is > 0) UsdRates.TryAdd(date, rate.Value);
            return rate;
        }
        catch (Exception e)
        {
            Log.Write($"Курс USD для расходов API: {e.Message}");
            return null;
        }
    }

    internal static decimal? ReadUsdRate(XDocument document)
    {
        var usd = document.Root?.Elements("Valute").FirstOrDefault(v => (string?)v.Element("CharCode") == "USD");
        return decimal.TryParse((string?)usd?.Element("Value"), NumberStyles.Number, Russian, out var value) && value > 0 &&
            decimal.TryParse((string?)usd?.Element("Nominal"), NumberStyles.Integer, Russian, out var nominal) && nominal > 0
            ? value / nominal : null;
    }

    static async Task SaveAsync(ApiExpense expense)
    {
        // У каждого запроса свой файл. Запуск из трея и обработка из командной строки могут писать одновременно.
        var id = Guid.NewGuid().ToString("N");
        var temp = Path.Combine(Folder, id + ".part");
        try
        {
            Directory.CreateDirectory(Folder);
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(expense));
            File.Move(temp, Path.Combine(Folder, id + ".json"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Не удалось записать расход API: {e.Message}");
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public static List<ApiExpense> Load()
    {
        var entries = new List<ApiExpense>();
        if (!Directory.Exists(Folder)) return entries;
        foreach (var path in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<ApiExpense>(File.ReadAllText(path)) is { } entry &&
                    !string.IsNullOrWhiteSpace(entry.Provider) && !string.IsNullOrWhiteSpace(entry.Model))
                    entries.Add(entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Write($"Не удалось прочитать расход API: {e.Message}");
            }
        }
        return entries;
    }

    public static string Describe(IEnumerable<ApiExpense> expenses)
    {
        var amount = 0m;
        var known = 0;
        var unknown = 0;
        foreach (var expense in expenses)
        {
            if (expense.Rubles is decimal rubles) { amount += rubles; known++; }
            else unknown++;
        }
        if (known == 0) return unknown == 0 ? "—" : $"сумма недоступна ({unknown})";
        var total = FormatRubles(amount);
        return unknown == 0 ? total : $"{total} + без суммы ({unknown})";
    }

    public static string FormatRubles(decimal value) =>
        (value is > 0 and < 0.01m
            ? value < 0.000001m ? "<0,000001" : value.ToString("0.0000##", Russian)
            : value.ToString("N2", Russian)) + " ₽";
}
