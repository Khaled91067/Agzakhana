using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Agzakhana.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.AI;

internal sealed class GeminiApiClient
{
    internal const string HttpClientName = "GeminiApi";
    private const string DefaultPrimaryModel = "gemini-3.8-flash";
    private const string DefaultFallbackModel = "gemini-3.1-pro-preview";
    private const string DefaultBaseModel = "gemini-3.5-flash-lite";
    private static readonly TimeSpan DefaultRetry429Delay = TimeSpan.FromSeconds(2);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiApiClient> _logger;

    public GeminiApiClient(
        IHttpClientFactory httpClientFactory,
        IOptions<GeminiOptions> options,
        ILogger<GeminiApiClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public GeminiOptions Options => _options;
    public bool HasApiKey => !string.IsNullOrWhiteSpace(_options.ApiKey);
    public string PrimaryModel => string.IsNullOrWhiteSpace(_options.PrimaryModel) ? DefaultPrimaryModel : _options.PrimaryModel.Trim();
    public string FallbackModel => string.IsNullOrWhiteSpace(_options.FallbackModel) ? DefaultFallbackModel : _options.FallbackModel.Trim();
    public string BaseModel => string.IsNullOrWhiteSpace(_options.Model) ? DefaultBaseModel : _options.Model.Trim();

    public void EnsureApiKeyConfigured()
    {
        if (!HasApiKey)
        {
            throw new InvalidOperationException(
                "Gemini API key is not configured. Set 'Gemini:ApiKey' via dotnet user-secrets or environment variables.");
        }
    }

    public IReadOnlyList<string> GetOrderedModels()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>(3);
        foreach (var model in new[] { PrimaryModel, FallbackModel, BaseModel })
        {
            if (!string.IsNullOrWhiteSpace(model) && seen.Add(model))
            {
                ordered.Add(model);
            }
        }
        return ordered;
    }

    public async Task<string> GenerateContentAsync(
        object requestBody,
        string? modelOverride = null,
        TimeSpan? attemptTimeout = null,
        TimeSpan? retry429Delay = null,
        CancellationToken ct = default)
    {
        using var attemptCts = attemptTimeout.HasValue
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : null;
        if (attemptCts is not null && attemptTimeout.HasValue)
        {
            attemptCts.CancelAfter(attemptTimeout.Value);
        }

        var token = attemptCts?.Token ?? ct;
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var model = !string.IsNullOrWhiteSpace(modelOverride) ? modelOverride.Trim() : BaseModel;
        var endpoint = $"{baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(_options.ApiKey)}";

        var payloadJson = JsonSerializer.Serialize(requestBody);
        var client = _httpClientFactory.CreateClient(HttpClientName);
        var delay = retry429Delay ?? DefaultRetry429Delay;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };

            using var response = await client.SendAsync(request, token);

            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 1)
            {
                _logger.LogWarning("Gemini API returned HTTP 429. Retrying once after {Delay}s...", delay.TotalSeconds);
                await Task.Delay(delay, token);
                continue;
            }

            var responseBody = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Gemini API request to model '{Model}' failed with HTTP {StatusCode}. Response: {ResponseBody}",
                    model,
                    (int)response.StatusCode,
                    responseBody);

                throw new GeminiApiException(model, response.StatusCode, responseBody);
            }

            return ExtractGeminiText(responseBody);
        }

        throw new InvalidOperationException($"Gemini API request to model '{model}' failed after retry.");
    }

    public async Task<(T Result, string UsedModel)> ExecuteWithModelFallbackAsync<T>(
        IEnumerable<string> models,
        Func<string, CancellationToken, Task<T>> executeForModel,
        string operationName,
        CancellationToken ct)
    {
        Exception? lastError = null;

        foreach (var model in models)
        {
            try
            {
                var result = await executeForModel(model, ct);
                return (result, model);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                lastError = ex;
                _logger.LogWarning(
                    ex,
                    "{Operation} attempt on model '{Model}' failed or timed out; trying next fallback model if available.",
                    operationName,
                    model);
            }
        }

        if (lastError is not null)
        {
            ExceptionDispatchInfo.Capture(lastError).Throw();
        }

        throw new InvalidOperationException($"No Gemini models were available for {operationName}.");
    }

    internal static string ExtractGeminiText(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            return string.Empty;
        }

        var firstCandidate = candidates[0];
        if (!firstCandidate.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array ||
            parts.GetArrayLength() == 0)
        {
            return string.Empty;
        }

        string? text = null;
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var thoughtEl) &&
                thoughtEl.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            if (part.TryGetProperty("text", out var textEl) &&
                textEl.ValueKind == JsonValueKind.String)
            {
                var candidateText = textEl.GetString();
                if (!string.IsNullOrWhiteSpace(candidateText))
                {
                    text = candidateText;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = text.Trim();
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = cleaned.IndexOf('\n');
            if (firstNewline >= 0)
            {
                cleaned = cleaned[(firstNewline + 1)..];
            }
            if (cleaned.EndsWith("```", StringComparison.Ordinal))
            {
                cleaned = cleaned[..^3];
            }
            cleaned = cleaned.Trim();
        }

        return cleaned;
    }

    internal static string LoadPromptFile(string fileName, string fallback)
    {
        try
        {
            var promptPath = Path.Combine(AppContext.BaseDirectory, "Prompts", fileName);
            if (File.Exists(promptPath))
            {
                var content = File.ReadAllText(promptPath, Encoding.UTF8).Trim();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    return content;
                }
            }
        }
        catch
        {
            // Fall back safely if the prompt file cannot be read from disk
        }

        return fallback;
    }

    internal static string? GetOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    internal static List<string> GetOptionalStringList(JsonElement element, string propertyName)
    {
        var list = new List<string>();
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var val = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    list.Add(val);
                }
            }
        }

        return list;
    }
}

internal sealed class GeminiApiException : InvalidOperationException
{
    public string Model { get; }
    public HttpStatusCode StatusCode { get; }
    public string ResponseBody { get; }

    public GeminiApiException(string model, HttpStatusCode statusCode, string responseBody)
        : base($"Gemini API ({model}) returned HTTP {(int)statusCode}: {responseBody}")
    {
        Model = model;
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}
