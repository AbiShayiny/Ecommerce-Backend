using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class GeminiCompatibleAssistantAiProviderTests
{
    private const int ProductId = 101;

    [Fact]
    public async Task SendsGeminiStructuredRequestAndParsesGroundedResponse()
    {
        HttpMethod? sentMethod = null;
        Uri? sentUri = null;
        string? sentApiKey = null;
        string? sentBody = null;
        var handler = new DelegateHandler(async (request, cancellationToken) =>
        {
            sentMethod = request.Method;
            sentUri = request.RequestUri;
            sentApiKey = Assert.Single(request.Headers.GetValues("x-goog-api-key"));
            sentBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(GeminiResponse("""
                {"content":"These are good options.","recommendedProductIds":[101]}
                """));
        });
        using var provider = new GeminiCompatibleAssistantAiProvider(Options(), handler);

        var response = await provider.GenerateAsync(CreateRequest(), CancellationToken.None);

        Assert.Equal("These are good options.", response.Content);
        Assert.Equal(new[] { ProductId }, response.RecommendedProductIds);
        Assert.Equal(HttpMethod.Post, sentMethod);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-test:generateContent",
            sentUri!.AbsoluteUri);
        Assert.Empty(sentUri.Query);
        Assert.Equal("test-only-key", sentApiKey);

        using var body = JsonDocument.Parse(sentBody!);
        var root = body.RootElement;
        Assert.Equal("Trusted test instructions", root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        var contents = root.GetProperty("contents");
        Assert.Equal(3, contents.GetArrayLength());
        Assert.Equal("user", contents[0].GetProperty("role").GetString());
        Assert.Equal("Previous buyer turn", contents[0].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("model", contents[1].GetProperty("role").GetString());
        Assert.Equal("Previous assistant turn", contents[1].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("user", contents[2].GetProperty("role").GetString());
        var currentTurn = contents[2].GetProperty("parts")[0].GetProperty("text").GetString();
        Assert.Contains("Find a durable shoe", currentTurn);
        Assert.Contains("Trail Shoe", currentTurn);
        Assert.Contains("\"productId\":101", currentTurn);

        var generation = root.GetProperty("generationConfig");
        Assert.Equal("application/json", generation.GetProperty("responseMimeType").GetString());
        Assert.Equal(1024, generation.GetProperty("maxOutputTokens").GetInt32());
        var schema = generation.GetProperty("responseJsonSchema");
        Assert.Equal("OBJECT", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(new[] { "content", "recommendedProductIds" },
            schema.GetProperty("required").EnumerateArray().Select(value => value.GetString()).ToArray());
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{\"content\":\"hello\"}")]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":[],\"extra\":true}")]
    [InlineData("{\"content\":\"hello\",\"content\":\"again\",\"recommendedProductIds\":[]}")]
    [InlineData("{\"content\":null,\"recommendedProductIds\":[]}")]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":\"101\"}")]
    public async Task RejectsMalformedMissingDuplicateAndUnsupportedResponseData(string structuredJson)
    {
        using var provider = ProviderReturning(structuredJson);

        await Assert.ThrowsAsync<AssistantAiProviderResponseException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsOversizedResponseFromContentLengthBeforeReading()
    {
        var content = new TrackingByteArrayContent(new byte[GeminiCompatibleAssistantAiProvider.MaximumProviderResponseBytes + 1]);
        using var provider = new GeminiCompatibleAssistantAiProvider(Options(),
            new DelegateHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));

        await Assert.ThrowsAsync<AssistantAiProviderResponseException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
        Assert.True(content.WasDisposed);
    }

    [Fact]
    public async Task RejectsOversizedResponseFromChunkedNonSeekableStream()
    {
        var content = new NonSeekableChunkedContent(
            new byte[GeminiCompatibleAssistantAiProvider.MaximumProviderResponseBytes + 100]);
        using var provider = new GeminiCompatibleAssistantAiProvider(Options(),
            new DelegateHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));

        Assert.Null(content.Headers.ContentLength);
        await Assert.ThrowsAsync<AssistantAiProviderResponseException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task EnforcesTimeoutAndDisposesLateProviderResponse()
    {
        var responseSource = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateContent = new TrackingByteArrayContent(Encoding.UTF8.GetBytes("{}"));
        using var provider = new GeminiCompatibleAssistantAiProvider(Options(timeoutSeconds: 1),
            new DelegateHandler((_, _) => responseSource.Task));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<AssistantAiProviderTimeoutException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));

        responseSource.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = lateContent });
        await WaitUntilAsync(() => lateContent.WasDisposed, TimeSpan.FromSeconds(2));
        Assert.True(lateContent.WasDisposed);
    }

    [Fact]
    public async Task PropagatesCallerCancellationInsteadOfMappingItToTimeout()
    {
        using var provider = new GeminiCompatibleAssistantAiProvider(Options(),
            new DelegateHandler(async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.GenerateAsync(CreateRequest(), cancellation.Token));
    }

    [Fact]
    public async Task MapsProviderThrottlingToSanitizedThrottleException()
    {
        using var provider = ProviderWithStatus(HttpStatusCode.TooManyRequests, "private provider response");

        await Assert.ThrowsAsync<AssistantAiProviderThrottledException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task MapsProviderOutageAndCredentialsFailuresWithoutExposingBody(HttpStatusCode status)
    {
        using var provider = ProviderWithStatus(status, "private provider response with secret details");

        var exception = await Assert.ThrowsAsync<AssistantAiProviderUnavailableException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));

        Assert.DoesNotContain("secret", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{\"content\":\"See https://example.test\",\"recommendedProductIds\":[]}")]
    [InlineData("{\"content\":\"<script>alert(1)</script>\",\"recommendedProductIds\":[]}")]
    [InlineData("{\"content\":\"\u0001\",\"recommendedProductIds\":[]}")]
    public async Task RejectsUnsafeAssistantText(string structuredJson)
    {
        using var provider = ProviderReturning(structuredJson);

        await Assert.ThrowsAsync<AssistantAiProviderResponseException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Theory]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":[999]}")]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":[101,101]}")]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":[0]}")]
    [InlineData("{\"content\":\"hello\",\"recommendedProductIds\":[\"101\"]}")]
    public async Task RejectsInvalidInventedAndDuplicateProductIds(string structuredJson)
    {
        using var provider = ProviderReturning(structuredJson);

        await Assert.ThrowsAsync<AssistantAiProviderResponseException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsUnconfiguredOrNonGoogleEndpointWithoutSendingRequest()
    {
        var handler = new DelegateHandler((_, _) =>
            throw new InvalidOperationException("No request should be sent."));
        using var provider = new GeminiCompatibleAssistantAiProvider(
            Options(apiBaseUrl: "https://attacker.example/v1beta/"), handler);

        Assert.False(provider.IsConfigured);
        await Assert.ThrowsAsync<AssistantAiProviderUnavailableException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task MapsProviderTimeoutStatuses(HttpStatusCode status)
    {
        using var provider = ProviderWithStatus(status, "ignored");

        await Assert.ThrowsAsync<AssistantAiProviderTimeoutException>(() =>
            provider.GenerateAsync(CreateRequest(), CancellationToken.None));
    }

    private static GeminiCompatibleAssistantAiProvider ProviderReturning(string providerText) =>
        new(Options(), new DelegateHandler((_, _) => Task.FromResult(JsonResponse(GeminiResponse(providerText)))));

    private static GeminiCompatibleAssistantAiProvider ProviderWithStatus(HttpStatusCode status, string body) =>
        new(Options(), new DelegateHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain")
        })));

    private static GeminiCompatibleAssistantAiProviderOptions Options(
        bool enabled = true,
        string apiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/",
        int timeoutSeconds = 20) => new()
    {
        Enabled = enabled,
        ApiKey = "test-only-key",
        ApiBaseUrl = apiBaseUrl,
        Model = "gemini-test",
        TimeoutSeconds = timeoutSeconds
    };

    private static AssistantAiRequest CreateRequest() => new(
        "Trusted test instructions",
        "Find a durable shoe",
        [
            new AssistantAiMessageContext("Buyer", "Previous buyer turn"),
            new AssistantAiMessageContext("Assistant", "Previous assistant turn")
        ],
        [new AssistantAiProductCandidate(
            ProductId, "Trail Shoe", "A public catalogue shoe", "Footwear", 12500m, true, 12,
            [new AssistantAiProductSpecification("Material", "Canvas")])]);

    private static HttpResponseMessage JsonResponse(string responseBody) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
    };

    private static string GeminiResponse(string structuredJson) => JsonSerializer.Serialize(new
    {
        candidates = new[]
        {
            new
            {
                content = new
                {
                    role = "model",
                    parts = new[] { new { text = structuredJson } }
                },
                finishReason = "STOP"
            }
        }
    });

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.Elapsed < timeout)
        {
            await Task.Delay(10);
        }
    }

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class TrackingByteArrayContent(byte[] bytes) : ByteArrayContent(bytes)
    {
        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed |= disposing;
            base.Dispose(disposing);
        }
    }

    private sealed class NonSeekableChunkedContent(byte[] bytes) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new NonSeekableChunkedStream(bytes));

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            throw new NotSupportedException();

        protected override Task SerializeToStreamAsync(
            Stream stream,
            System.Net.TransportContext? context,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class NonSeekableChunkedStream(byte[] bytes) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = Math.Min(Math.Min(count, 3072), bytes.Length - _position);
            Array.Copy(bytes, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = Math.Min(Math.Min(buffer.Length, 3072), bytes.Length - _position);
            bytes.AsMemory(_position, read).CopyTo(buffer);
            _position += read;
            return ValueTask.FromResult(read);
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
