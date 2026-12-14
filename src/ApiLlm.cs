using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RecordSummary;

/// <summary>
/// OpenAI-совместимый /chat/completions: OpenRouter, RouterAI, а также локальные Ollama, LM Studio, llama-server —
/// у всех один формат, отличается только адрес.
/// </summary>
public sealed class ApiLlm : ILlm
{
    internal const string RouterAiUrl = "https://routerai.ru/api/v1";
    readonly HttpClient _http;
    readonly Config _cfg;
    readonly List<ApiExpense> _expenses = [];
    internal IReadOnlyList<ApiExpense> Expenses => _expenses;

    public string Name => $"{_cfg.ApiModel} ({new Uri(_cfg.ApiBaseUrl).Host})";
    public int MaxInputChars => _cfg.ApiMaxInputChars;
    public int MaxSummaryTokens => _cfg.ApiMaxOutputTokens;
    internal bool LastResponseTruncated { get; private set; }

    public ApiLlm(Config cfg)
    {
        _cfg = cfg;
        var address = new Uri(cfg.ApiBaseUrl.TrimEnd('/') + "/");
        var keyVariable = KeyEnvironmentVariable(address);
        var key = !string.IsNullOrWhiteSpace(cfg.ApiKey) ? cfg.ApiKey
            : keyVariable != null ? Environment.GetEnvironmentVariable(keyVariable) : null;
        _http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromMinutes(10) };
        if (!string.IsNullOrWhiteSpace(key))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        // Необязательные заголовки OpenRouter: название приложения в их статистике.
        _http.DefaultRequestHeaders.Add("X-Title", "RecordSummary");
    }

    internal static string? KeyEnvironmentVariable(Uri? address) =>
        address is { Scheme: "https", IsDefaultPort: true } ? address.Host switch
        {
            "openrouter.ai" => "OPENROUTER_API_KEY",
            "routerai.ru" => "ROUTERAI_API_KEY",
            _ => null,
        } : null;

    public async Task<string> CompleteAsync(string system, string user, int maxTokens, CancellationToken ct = default)
    {
        var address = _http.BaseAddress!;
        if (_http.DefaultRequestHeaders.Authorization == null && KeyEnvironmentVariable(address) is { } keyVariable)
            throw new InvalidOperationException($"Нет ключа для {address.Host}. Укажите ключ API в настройках или задайте {keyVariable}.");

        var request = new JsonObject
        {
            ["model"] = _cfg.ApiModel,
            ["max_tokens"] = maxTokens,
            ["temperature"] = 0.3,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user },
            },
        };
        if (address.Host == "openrouter.ai")
            request["usage"] = new JsonObject { ["include"] = true };
        using var response = await _http.PostAsJsonAsync("chat/completions", request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{address.Host} ответил {(int)response.StatusCode}: {ErrorMessage(body)}");

        var json = JsonNode.Parse(body);
        if (json is JsonObject && (json["usage"] != null || json["error"] == null))
            _expenses.Add(await ApiExpenses.RecordAsync(address.Host, _cfg.ApiModel, json));
        // OpenRouter может вернуть 200 с ошибкой провайдера внутри.
        if (json?["error"] is JsonNode error) throw new HttpRequestException($"{_cfg.ApiModel}: {error["message"] ?? error}");
        var choice = (json?["choices"] as JsonArray)?.FirstOrDefault();
        var usage = json?["usage"];
        var reason = choice?["finish_reason"]?.GetValue<string>();
        LastResponseTruncated = reason == "length" || (string.IsNullOrEmpty(reason) &&
            usage?["completion_tokens"] is JsonValue count && count.TryGetValue<int>(out var tokens) && tokens >= maxTokens);
        Log.Write($"API {_cfg.ApiModel}: {usage?["prompt_tokens"]} → {usage?["completion_tokens"]} токенов, " +
            $"лимит {maxTokens}, завершение: {reason ?? "не указано"}");
        var content = choice?["message"]?["content"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(content))
            throw new HttpRequestException(LastResponseTruncated
                ? $"Достигнут лимит ответа API ({maxTokens} токенов), модель не вернула текст."
                : $"{_cfg.ApiModel}: API не вернул текст ответа.");
        return content;
    }

    /// <summary>Каталог сервера (/models) для выбора модели саммари.</summary>
    public async Task<List<string>> ModelsAsync(CancellationToken ct = default)
    {
        var json = JsonNode.Parse(await _http.GetStringAsync("models", ct));
        var models = json?["data"]?.AsArray();
        if (models == null) return [];
        return models.Where(m => _http.BaseAddress?.Host != "routerai.ru" || SupportsText(m))
            .Select(m => m?["id"]?.GetValue<string>()).OfType<string>().Order().ToList();
    }

    static bool SupportsText(JsonNode? model) =>
        model?["architecture"]?["output_modalities"] is not JsonArray output ||
        output.Any(modality => modality?.GetValue<string>() == "text");

    /// <summary>Текст ошибки из {"error":{"message":…}} (OpenAI, OpenRouter, Ollama), иначе начало ответа как есть.</summary>
    static string ErrorMessage(string body)
    {
        try
        {
            var error = JsonNode.Parse(body)?["error"];
            var message = error is JsonValue ? error.GetValue<string>() : error?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(message)) return message;
        }
        catch { }
        return Truncate(body);
    }

    static string Truncate(string s) => s.Length > 500 ? s[..500] + "…" : s;

    public void Dispose() => _http.Dispose();
}
