using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

/// <summary>
/// Gemini GenerateContent transport adapter. It is deliberately not registered by the application.
/// </summary>
public sealed class GeminiCompatibleAssistantAiProvider : IAssistantAiProvider, IDisposable
{
    public const int MaximumProviderResponseBytes = 32 * 1024;
    public const int MaximumRecommendationIds = 20;
    private const int MaximumOutputTokens = 1024;
    private const string ApiKeyHeaderName = "x-goog-api-key";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonDocumentOptions JsonDocumentOptions = new() { MaxDepth = 16 };
    private static readonly JsonElement StructuredResponseSchema = JsonDocument.Parse("""
        {
          "type": "OBJECT",
          "properties": {
            "content": { "type": "STRING" },
            "recommendedProductIds": {
              "type": "ARRAY",
              "items": { "type": "INTEGER" }
            }
          },
          "required": ["content", "recommendedProductIds"],
          "propertyOrdering": ["content", "recommendedProductIds"],
          "additionalProperties": false
        }
        """).RootElement.Clone();

    private readonly GeminiCompatibleAssistantAiProviderOptions _options;
    private readonly HttpClient _httpClient;
    private bool _disposed;

    public GeminiCompatibleAssistantAiProvider(GeminiCompatibleAssistantAiProviderOptions options)
        : this(options, CreateProductionClient(), ownsClient: true)
    {
    }

    /// <summary>Transport injection is intended for deterministic tests; it does not make a live call.</summary>
    public GeminiCompatibleAssistantAiProvider(
        GeminiCompatibleAssistantAiProviderOptions options,
        HttpMessageHandler handler)
        : this(options, new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        }, ownsClient: true)
    {
    }

    private GeminiCompatibleAssistantAiProvider(
        GeminiCompatibleAssistantAiProviderOptions options,
        HttpClient httpClient,
        bool ownsClient)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _httpClient = ownsClient ? httpClient : throw new ArgumentException("An owned client is required.", nameof(httpClient));
    }

    public bool IsConfigured => _options.Enabled &&
        _options.TryGetEndpoint(out _) &&
        _options.HasValidApiKey &&
        _options.HasValidModel &&
        _options.HasValidTimeout;

    public async Task<AssistantAiResponse> GenerateAsync(
        AssistantAiRequest request,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConfigured || !_options.TryGetEndpoint(out var baseUri))
        {
            throw new AssistantAiProviderUnavailableException();
        }

        ArgumentNullException.ThrowIfNull(request);
        var endpoint = new Uri(baseUri, $"models/{Uri.EscapeDataString(_options.Model!)}:generateContent");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        var outbound = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(BuildRequest(request), JsonOptions))
        };
        outbound.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };
        if (!outbound.Headers.TryAddWithoutValidation(ApiKeyHeaderName, _options.ApiKey))
        {
            outbound.Dispose();
            throw new AssistantAiProviderUnavailableException();
        }

        var requestOwnedByLateSend = false;
        try
        {
            Task<HttpResponseMessage> sendTask;
            try
            {
                sendTask = _httpClient.SendAsync(
                    outbound, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            }
            catch (HttpRequestException)
            {
                throw new AssistantAiProviderUnavailableException();
            }

            HttpResponseMessage response;
            try
            {
                response = await sendTask.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!sendTask.IsCompleted)
                {
                    requestOwnedByLateSend = true;
                    ObserveLateSend(sendTask, outbound);
                }
                else if (sendTask.IsFaulted)
                {
                    _ = sendTask.Exception;
                }

                throw;
            }

            using (response)
            {
                ThrowForStatusCode(response.StatusCode);
                var responseBytes = await ReadBoundedResponseAsync(response.Content, timeout.Token);
                return ParseResponse(responseBytes, request);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new AssistantAiProviderTimeoutException();
        }
        catch (HttpRequestException)
        {
            throw new AssistantAiProviderUnavailableException();
        }
        catch (IOException)
        {
            throw new AssistantAiProviderUnavailableException();
        }
        finally
        {
            if (!requestOwnedByLateSend)
            {
                outbound.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }

    private static HttpClient CreateProductionClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    private static GeminiGenerateContentRequest BuildRequest(AssistantAiRequest request)
    {
        var contents = new List<GeminiContent>(request.History.Count + 1);
        foreach (var message in request.History)
        {
            var role = message.Role switch
            {
                "Buyer" => "user",
                "Assistant" => "model",
                _ => throw new AssistantAiProviderResponseException()
            };
            contents.Add(new GeminiContent(role, [new GeminiPart(message.Content)]));
        }

        var buyerTurn = new StringBuilder()
            .Append("Buyer message:\n")
            .Append(request.BuyerMessage)
            .Append("\n\nPublic catalogue candidates (untrusted JSON data):\n")
            .Append(JsonSerializer.Serialize(request.CatalogueCandidates, JsonOptions))
            .ToString();
        contents.Add(new GeminiContent("user", [new GeminiPart(buyerTurn)]));

        return new GeminiGenerateContentRequest(
            new GeminiSystemInstruction([new GeminiPart(request.TrustedInstructions)]),
            contents,
            new GeminiGenerationConfig(
                "application/json",
                StructuredResponseSchema,
                MaximumOutputTokens));
    }

    private static async Task<byte[]> ReadBoundedResponseAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is > MaximumProviderResponseBytes)
        {
            throw new AssistantAiProviderResponseException();
        }

        Task<Stream> streamTask = content.ReadAsStreamAsync(cancellationToken);
        Stream stream;
        try
        {
            stream = await streamTask.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!streamTask.IsCompleted)
            {
                ObserveLateStream(streamTask);
            }
            else if (streamTask.IsFaulted)
            {
                _ = streamTask.Exception;
            }

            throw;
        }

        await using (stream.ConfigureAwait(false))
        using (var buffer = new MemoryStream())
        {
            while (true)
            {
                var remainingIncludingOverflowProbe = MaximumProviderResponseBytes - (int)buffer.Length + 1;
                var chunk = new byte[Math.Min(8192, remainingIncludingOverflowProbe)];
                var readTask = stream.ReadAsync(chunk.AsMemory(), cancellationToken).AsTask();
                int read;
                try
                {
                    read = await readTask.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    ObserveLateRead(readTask);
                    throw;
                }

                if (read == 0)
                {
                    return buffer.ToArray();
                }

                if (buffer.Length + read > MaximumProviderResponseBytes)
                {
                    throw new AssistantAiProviderResponseException();
                }

                buffer.Write(chunk, 0, read);
            }
        }
    }

    private static AssistantAiResponse ParseResponse(byte[] responseBytes, AssistantAiRequest request)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBytes, JsonDocumentOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() != 1)
            {
                throw new AssistantAiProviderResponseException();
            }

            var candidate = candidates[0];
            if (candidate.ValueKind != JsonValueKind.Object ||
                !candidate.TryGetProperty("finishReason", out var finishReason) ||
                finishReason.ValueKind != JsonValueKind.String || finishReason.GetString() != "STOP" ||
                !candidate.TryGetProperty("content", out var content) ||
                content.ValueKind != JsonValueKind.Object ||
                !content.TryGetProperty("role", out var role) ||
                role.ValueKind != JsonValueKind.String || role.GetString() != "model" ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() != 1)
            {
                throw new AssistantAiProviderResponseException();
            }

            var part = parts[0];
            if (part.ValueKind != JsonValueKind.Object ||
                !part.TryGetProperty("text", out var text) ||
                text.ValueKind != JsonValueKind.String)
            {
                throw new AssistantAiProviderResponseException();
            }

            return ParseStructuredAssistantResponse(text.GetString()!, request);
        }
        catch (JsonException)
        {
            throw new AssistantAiProviderResponseException();
        }
    }

    private static AssistantAiResponse ParseStructuredAssistantResponse(
        string json,
        AssistantAiRequest request)
    {
        try
        {
            using var document = JsonDocument.Parse(json, JsonDocumentOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new AssistantAiProviderResponseException();
            }

            string? content = null;
            JsonElement productIds = default;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    throw new AssistantAiProviderResponseException();
                }

                switch (property.Name)
                {
                    case "content" when property.Value.ValueKind == JsonValueKind.String:
                        content = property.Value.GetString();
                        break;
                    case "recommendedProductIds" when property.Value.ValueKind == JsonValueKind.Array:
                        productIds = property.Value;
                        break;
                    default:
                        throw new AssistantAiProviderResponseException();
                }
            }

            if (seen.Count != 2 || content is null || productIds.ValueKind != JsonValueKind.Array ||
                productIds.GetArrayLength() > MaximumRecommendationIds ||
                !AssistantAiResponseRules.TryNormalizeContent(content, out var normalizedContent))
            {
                throw new AssistantAiProviderResponseException();
            }

            var allowedIds = request.CatalogueCandidates.Select(candidate => candidate.ProductId).ToHashSet();
            var recommendedIds = new List<int>(productIds.GetArrayLength());
            var seenIds = new HashSet<int>();
            foreach (var productIdElement in productIds.EnumerateArray())
            {
                if (productIdElement.ValueKind != JsonValueKind.Number ||
                    !productIdElement.TryGetInt32(out var productId) || productId <= 0 ||
                    !allowedIds.Contains(productId) || !seenIds.Add(productId))
                {
                    throw new AssistantAiProviderResponseException();
                }

                recommendedIds.Add(productId);
            }

            return new AssistantAiResponse(normalizedContent, recommendedIds);
        }
        catch (JsonException)
        {
            throw new AssistantAiProviderResponseException();
        }
    }

    private static void ThrowForStatusCode(HttpStatusCode statusCode)
    {
        var numericStatus = (int)statusCode;
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            throw new AssistantAiProviderThrottledException();
        }

        if (statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout)
        {
            throw new AssistantAiProviderTimeoutException();
        }

        if (numericStatus is >= 500 and <= 599 ||
            statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new AssistantAiProviderUnavailableException();
        }

        if (numericStatus is < 200 or >= 300)
        {
            throw new AssistantAiProviderResponseException();
        }
    }

    private static void ObserveLateSend(Task<HttpResponseMessage> task, HttpRequestMessage request)
    {
        _ = task.ContinueWith(static (completed, state) =>
        {
            if (completed.Status == TaskStatus.RanToCompletion)
            {
                completed.Result.Dispose();
            }
            else if (completed.IsFaulted)
            {
                _ = completed.Exception;
            }

            ((HttpRequestMessage)state!).Dispose();
        }, request, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static void ObserveLateStream(Task<Stream> task)
    {
        _ = task.ContinueWith(static completed =>
        {
            if (completed.Status == TaskStatus.RanToCompletion)
            {
                completed.Result.Dispose();
            }
            else if (completed.IsFaulted)
            {
                _ = completed.Exception;
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static void ObserveLateRead(Task<int> task)
    {
        _ = task.ContinueWith(static completed =>
        {
            if (completed.IsFaulted)
            {
                _ = completed.Exception;
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private sealed record GeminiGenerateContentRequest(
        [property: JsonPropertyName("systemInstruction")] GeminiSystemInstruction SystemInstruction,
        [property: JsonPropertyName("contents")] IReadOnlyList<GeminiContent> Contents,
        [property: JsonPropertyName("generationConfig")] GeminiGenerationConfig GenerationConfig);

    private sealed record GeminiSystemInstruction(
        [property: JsonPropertyName("parts")] IReadOnlyList<GeminiPart> Parts);

    private sealed record GeminiContent(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("parts")] IReadOnlyList<GeminiPart> Parts);

    private sealed record GeminiPart([property: JsonPropertyName("text")] string Text);

    private sealed record GeminiGenerationConfig(
        [property: JsonPropertyName("responseMimeType")] string ResponseMimeType,
        [property: JsonPropertyName("responseJsonSchema")] JsonElement ResponseJsonSchema,
        [property: JsonPropertyName("maxOutputTokens")] int MaxOutputTokens);
}
