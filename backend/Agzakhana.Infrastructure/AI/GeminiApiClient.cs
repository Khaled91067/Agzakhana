using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Agzakhana.Application.Exceptions;
using Agzakhana.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.AI;

public sealed class GeminiApiClient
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
            throw new UpstreamServiceException(
                "Gemini AI service is not configured. Please contact the administrator.");
        }
    }

    public IReadOnlyList<string> GetOrderedModels() =>
        BuildDistinctModelList(PrimaryModel, FallbackModel, BaseModel);

    /// <summary>
    /// Text-only JSON workloads prefer BaseModel (Flash-Lite) then PrimaryModel (Flash),
    /// avoiding expensive Pro fallback escalation.
    /// </summary>
    public IReadOnlyList<string> GetOrderedTextModels() =>
        BuildDistinctModelList(BaseModel, PrimaryModel);

    private static IReadOnlyList<string> BuildDistinctModelList(params string[] candidates)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>(candidates.Length);
        foreach (var model in candidates)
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

        throw new UpstreamServiceException($"Gemini AI request to model '{model}' failed after retry.");
    }

    /// <summary>
    /// Executes a Gemini JSON request with graceful capability degradation: if the target model
    /// rejects <c>thinkingConfig</c> or <c>responseSchema</c> with HTTP 400, retries automatically
    /// with the rejected capability disabled.
    /// </summary>
    public async Task<string> GenerateJsonWithCapabilityFallbackAsync(
        Func<bool, bool, object> buildPayload,
        string model,
        string operationName,
        TimeSpan? attemptTimeout = null,
        TimeSpan? retry429Delay = null,
        bool allowThinkingFallback = true,
        bool allowSchemaFallback = true,
        CancellationToken ct = default)
    {
        var initialPayload = buildPayload(allowThinkingFallback, allowSchemaFallback);
        try
        {
            return await GenerateContentAsync(initialPayload, modelOverride: model, attemptTimeout: attemptTimeout, retry429Delay: retry429Delay, ct: ct);
        }
        catch (GeminiApiException ex) when (allowThinkingFallback && IsThinkingConfigRejection(ex))
        {
            _logger.LogWarning(
                "Model '{Model}' rejected {Operation} thinkingConfig with HTTP 400; retrying without thinkingConfig.",
                model,
                operationName);

            var withoutThinking = buildPayload(false, allowSchemaFallback);
            try
            {
                return await GenerateContentAsync(withoutThinking, modelOverride: model, attemptTimeout: attemptTimeout, retry429Delay: retry429Delay, ct: ct);
            }
            catch (GeminiApiException ex2) when (allowSchemaFallback && IsResponseSchemaRejection(ex2))
            {
                _logger.LogWarning(
                    "Model '{Model}' also rejected {Operation} responseSchema with HTTP 400; retrying in plain JSON mode.",
                    model,
                    operationName);

                var plainPayload = buildPayload(false, false);
                return await GenerateContentAsync(plainPayload, modelOverride: model, attemptTimeout: attemptTimeout, retry429Delay: retry429Delay, ct: ct);
            }
        }
        catch (GeminiApiException ex) when (allowSchemaFallback && IsResponseSchemaRejection(ex))
        {
            _logger.LogWarning(
                "Model '{Model}' rejected {Operation} responseSchema with HTTP 400; retrying in plain JSON mode.",
                model,
                operationName);

            var withoutSchema = buildPayload(allowThinkingFallback, false);
            return await GenerateContentAsync(withoutSchema, modelOverride: model, attemptTimeout: attemptTimeout, retry429Delay: retry429Delay, ct: ct);
        }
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
                if (!ShouldFallbackToNextModel(ex))
                {
                    _logger.LogWarning(
                        ex,
                        "{Operation} failed on model '{Model}' with non-retryable error; aborting model fallback.",
                        operationName,
                        model);
                    ExceptionDispatchInfo.Capture(ex).Throw();
                }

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

        throw new UpstreamServiceException($"No Gemini AI models were available for {operationName}.");
    }

    internal static bool ShouldFallbackToNextModel(Exception ex)
    {
        if (ex is not GeminiApiException apiEx)
        {
            return true;
        }

        return apiEx.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => false,
            HttpStatusCode.BadRequest => IsModelOrFeatureCompatibilityError(apiEx.ResponseBody),
            _ => true
        };
    }

    internal static bool IsThinkingConfigRejection(GeminiApiException ex) =>
        ex.StatusCode == HttpStatusCode.BadRequest &&
        (ex.ResponseBody.Contains("thinking", StringComparison.OrdinalIgnoreCase) ||
         ex.ResponseBody.Contains("Unknown name", StringComparison.OrdinalIgnoreCase));

    internal static bool IsResponseSchemaRejection(GeminiApiException ex) =>
        ex.StatusCode == HttpStatusCode.BadRequest &&
        (ex.ResponseBody.Contains("responseSchema", StringComparison.OrdinalIgnoreCase) ||
         ex.ResponseBody.Contains("response_schema", StringComparison.OrdinalIgnoreCase) ||
         ex.ResponseBody.Contains("schema", StringComparison.OrdinalIgnoreCase));

    private static bool IsModelOrFeatureCompatibilityError(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return false;
        }

        // Never fallback across models on bad API key or unreadable image payload
        if (responseBody.Contains("API_KEY_INVALID", StringComparison.OrdinalIgnoreCase) ||
            responseBody.Contains("API key not valid", StringComparison.OrdinalIgnoreCase) ||
            responseBody.Contains("Unable to process input image", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return responseBody.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("not supported", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("thinking", StringComparison.OrdinalIgnoreCase) ||
               responseBody.Contains("schema", StringComparison.OrdinalIgnoreCase);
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

internal sealed class GeminiApiException : UpstreamServiceException
{
    public string Model { get; }
    public HttpStatusCode StatusCode { get; }
    public string ResponseBody { get; }

    public GeminiApiException(string model, HttpStatusCode statusCode, string responseBody)
        : base("The AI service is temporarily unable to complete this request. Please try again shortly.")
    {
        Model = model;
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}
