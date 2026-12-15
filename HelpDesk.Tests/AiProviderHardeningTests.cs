using System.Net;
using System.Net.Http.Headers;
using System.Text;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HelpDesk.Tests;

public sealed class AiProviderHardeningTests
{
    private sealed class SequenceHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public int CallCount { get; private set; }

        public SequenceHttpMessageHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return _handler(CallCount, request, cancellationToken);
        }
    }

    private static AiOptions CreateOptions(
        int maxRetries = 2,
        int baseDelayMs = 1,
        int maxDelayMs = 50,
        int timeoutMs = 5_000) => new()
        {
            Enabled = true,
            Provider = "Gemini",
            BaseUrl = "https://api.example.com/v1/chat/completions",
            Model = "gemini-test",
            ApiKey = "test-secret-key",
            MaxRetries = maxRetries,
            RetryBaseDelayMs = baseDelayMs,
            RetryMaxDelayMs = maxDelayMs,
            TimeoutMs = timeoutMs
        };

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static string WrapOpenAiContent(string innerContentJson) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            model = "gemini-test",
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        content = innerContentJson
                    }
                }
            }
        });

    [Fact]
    public void AiOptions_DefaultsAndRetryValidation_AreEnforced()
    {
        var defaults = new AiOptions();
        Assert.Equal(2, defaults.MaxRetries);
        Assert.Equal(500, defaults.RetryBaseDelayMs);
        Assert.Equal(5_000, defaults.RetryMaxDelayMs);

        var valid = CreateOptions(maxRetries: 2, baseDelayMs: 500, maxDelayMs: 5_000);
        Assert.True(valid.TryValidate(out _));

        var badOrder = CreateOptions(baseDelayMs: 1_000, maxDelayMs: 500);
        Assert.False(badOrder.TryValidate(out _));

        var negativeBase = CreateOptions(baseDelayMs: -1, maxDelayMs: 500);
        Assert.False(negativeBase.TryValidate(out _));
    }

    [Fact]
    public void AiOptions_TimeoutConfiguration_PreservesDefaultAndExplicitValue()
    {
        var absentConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ai:Enabled"] = "true",
                ["Ai:Provider"] = "Gemini",
                ["Ai:BaseUrl"] = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
                ["Ai:Model"] = "gemini-3.5-flash-lite",
                ["Ai:ApiKey"] = "test-secret-key"
            })
            .Build();

        var defaultBound = absentConfig.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();
        Assert.Equal(AiOptions.DefaultTimeoutMs, defaultBound.TimeoutMs);
        Assert.Equal(15_000, defaultBound.TimeoutMs);
        Assert.True(defaultBound.TryValidate(out _));

        var explicitConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ai:Enabled"] = "true",
                ["Ai:Provider"] = "Gemini",
                ["Ai:BaseUrl"] = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
                ["Ai:Model"] = "gemini-3.5-flash-lite",
                ["Ai:ApiKey"] = "test-secret-key",
                ["Ai:TimeoutMs"] = "45000"
            })
            .Build();

        var explicitBound = explicitConfig.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();
        Assert.Equal(45_000, explicitBound.TimeoutMs);
        Assert.True(explicitBound.TryValidate(out _));

        var maxValid = CreateOptions(timeoutMs: 90_000);
        Assert.True(maxValid.TryValidate(out _));

        var tooHigh = CreateOptions(timeoutMs: 90_001);
        Assert.False(tooHigh.TryValidate(out var err));
        Assert.Contains("90000", err);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task TransientHttpStatus_RetriesAndSucceeds(HttpStatusCode transientStatus)
    {
        var handler = new SequenceHttpMessageHandler((attempt, _, _) =>
        {
            if (attempt == 1)
            {
                return Task.FromResult(new HttpResponseMessage(transientStatus));
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("{\"recommendedPriority\":\"High\",\"explanation\":\"Urgent payroll issue.\"}")));
        });

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var output = await provider.RecommendPriorityAsync(
            new AiPriorityRecommendationInput("Finance & Payroll", "Salary Payment Delay", TicketPriority.Medium, "Title", "Desc"));

        Assert.Equal(2, handler.CallCount);
        Assert.Equal(TicketPriority.High, output.RecommendedPriority);
    }

    [Fact]
    public async Task Http429_WithRetryAfterDeltaAndHttpDate_RetriesAndBoundsDelay()
    {
        // 1. Delta-seconds Retry-After (1s, bounded by maxDelayMs = 20ms)
        var deltaHandler = new SequenceHttpMessageHandler((attempt, _, _) =>
        {
            if (attempt == 1)
            {
                var res = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
                return Task.FromResult(res);
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("{\"summary\":\"Concise summary\"}")));
        });

        var deltaProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(deltaHandler),
            Options.Create(CreateOptions(maxRetries: 1, baseDelayMs: 1, maxDelayMs: 20)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var summary = await deltaProvider.SummarizeTicketAsync(
            new AiTicketSummaryInput("HD-1", "Cat", "Sub", TicketStatus.New, TicketPriority.Low, "T", "D", [], ["New"], "None"));
        Assert.Equal(2, deltaHandler.CallCount);
        Assert.Equal("Concise summary", summary.SummaryText);

        // 2. HTTP-date Retry-After
        var dateHandler = new SequenceHttpMessageHandler((attempt, _, _) =>
        {
            if (attempt == 1)
            {
                var res = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                res.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(60));
                return Task.FromResult(res);
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("{\"summary\":\"Date retry summary\"}")));
        });

        var dateProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(dateHandler),
            Options.Create(CreateOptions(maxRetries: 1, baseDelayMs: 1, maxDelayMs: 15)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var dateSummary = await dateProvider.SummarizeTicketAsync(
            new AiTicketSummaryInput("HD-1", "Cat", "Sub", TicketStatus.New, TicketPriority.Low, "T", "D", [], ["New"], "None"));
        Assert.Equal(2, dateHandler.CallCount);
        Assert.Equal("Date retry summary", dateSummary.SummaryText);
    }

    [Fact]
    public async Task TemporaryNetworkFailure_RetriesUpToMaxRetriesAndSucceeds()
    {
        var handler = new SequenceHttpMessageHandler((attempt, _, _) =>
        {
            if (attempt == 1)
            {
                throw new HttpRequestException("Temporary socket reset");
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("{\"recommendedPriority\":\"Critical\",\"explanation\":\"Recovered after transient error.\"}")));
        });

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var result = await provider.RecommendPriorityAsync(
            new AiPriorityRecommendationInput("Finance", "Pay", TicketPriority.Medium, "T", "D"));

        Assert.Equal(2, handler.CallCount); // Capped at maximum of 2 total attempts
        Assert.Equal(TicketPriority.Critical, result.RecommendedPriority);
    }

    [Fact]
    public async Task MaxRetriesIsRespected_WhenAllAttemptsFailWith503()
    {
        var handler = new SequenceHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 5)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D")));

        Assert.Equal(2, handler.CallCount); // Capped at maximum of 2 total attempts
    }

    [Fact]
    public async Task Http429_WithoutValidRetryAfter_IsNotRetried()
    {
        // Missing Retry-After
        var missingHandler = new SequenceHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));

        var missingProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(missingHandler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            missingProvider.SummarizeTicketAsync(
                new AiTicketSummaryInput("HD-1", "Cat", "Sub", TicketStatus.New, TicketPriority.Low, "T", "D", [], ["New"], "None")));
        Assert.Equal(1, missingHandler.CallCount);

        // Zero-second Retry-After
        var zeroHandler = new SequenceHttpMessageHandler((_, _, _) =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(res);
        });

        var zeroProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(zeroHandler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            zeroProvider.SummarizeTicketAsync(
                new AiTicketSummaryInput("HD-1", "Cat", "Sub", TicketStatus.New, TicketPriority.Low, "T", "D", [], ["New"], "None")));
        Assert.Equal(1, zeroHandler.CallCount);
    }

    [Fact]
    public async Task Retry_RecreatesRequestAndDisposesPreviousResponse_WithDeterministicDelayAndLogs()
    {
        var requests = new List<HttpRequestMessage>();
        var contents = new List<HttpContent?>();
        var disposedResponses = new List<bool>();
        var recordedDelays = new List<int>();
        var logger = new CapturingLogger<OpenAiCompatibleAiProvider>();

        var handler = new SequenceHttpMessageHandler((attempt, req, _) =>
        {
            requests.Add(req);
            contents.Add(req.Content);
            if (attempt == 1)
            {
                var tracked = new TrackedHttpResponseMessage(
                    HttpStatusCode.ServiceUnavailable,
                    () => disposedResponses.Add(true));
                return Task.FromResult<HttpResponseMessage>(tracked);
            }

            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("{\"answer\":\"Open Create Ticket.\",\"canAnswer\":true,\"suggestCreateTicket\":false,\"citedArticleIds\":[\"kb-raise-ticket\"]}")));
        });

        var options = CreateOptions(maxRetries: 2, baseDelayMs: 100, maxDelayMs: 500, timeoutMs: 90_000);
        options.Model = "gemini-4-hydrogen";

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(options),
            logger,
            delayAsync: (ms, _) =>
            {
                recordedDelays.Add(ms);
                return Task.CompletedTask;
            },
            jitterProvider: (min, _) => min + 10);

        var result = await provider.AnswerKnowledgeQuestionAsync(
            new AiKnowledgeAssistantInput(
                "How do I raise a support ticket?",
                [],
                [new AiKnowledgeArticleInput("kb-raise-ticket", "Raising a Support Ticket", "Ticket Creation", "Guide")]));

        Assert.True(result.CanAnswer);
        Assert.Equal(2, handler.CallCount);
        Assert.Equal(2, requests.Count);
        Assert.NotSame(requests[0], requests[1]);
        Assert.NotSame(contents[0], contents[1]);
        Assert.Single(disposedResponses);
        Assert.Equal([110], recordedDelays);
        Assert.Contains(logger.Messages, m => m.Contains("attempt 1/2 started"));
        Assert.Contains(logger.Messages, m => m.Contains("scheduling retry after HTTP 503 on attempt 1/2"));
        Assert.Contains(logger.Messages, m => m.Contains("attempt 2/2 succeeded"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("test-secret-key"));
    }

    private sealed class TrackedHttpResponseMessage : HttpResponseMessage
    {
        private readonly Action _onDispose;

        public TrackedHttpResponseMessage(HttpStatusCode statusCode, Action onDispose)
            : base(statusCode)
        {
            _onDispose = onDispose;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _onDispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotImplemented)]
    [InlineData(HttpStatusCode.HttpVersionNotSupported)]
    public async Task PermanentHttpErrors_AreNotRetried(HttpStatusCode permanentStatus)
    {
        var handler = new SequenceHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(permanentStatus)));

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 3, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D")));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task OverallTimeoutBudget_StopsFurtherAttempts_WithTimeoutException()
    {
        var handler = new SequenceHttpMessageHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 3, baseDelayMs: 10, maxDelayMs: 20, timeoutMs: 1_000)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            provider.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D")));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task CallerCancellation_DuringRequestOrRetryDelay_StopsImmediatelyWithoutConversion()
    {
        // 1. Cancelled during HTTP send
        using var cts1 = new CancellationTokenSource();
        var handler1 = new SequenceHttpMessageHandler((_, _, _) =>
        {
            cts1.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(cts1.Token);
        });

        var provider1 = new OpenAiCompatibleAiProvider(
            new HttpClient(handler1),
            Options.Create(CreateOptions(maxRetries: 3, baseDelayMs: 10, maxDelayMs: 20)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider1.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D"), cts1.Token));
        Assert.Equal(1, handler1.CallCount);

        // 2. Cancelled during retry delay
        using var cts2 = new CancellationTokenSource();
        var handler2 = new SequenceHttpMessageHandler((_, _, _) =>
        {
            cts2.CancelAfter(20);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });

        var provider2 = new OpenAiCompatibleAiProvider(
            new HttpClient(handler2),
            Options.Create(CreateOptions(maxRetries: 3, baseDelayMs: 2_000, maxDelayMs: 2_000)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider2.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D"), cts2.Token));
        Assert.Equal(1, handler2.CallCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":null}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"\"}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":123}}]}")]
    public async Task MalformedOuterResponses_ThrowInvalidOperationWithoutRetrying(string rawOuterBody)
    {
        var handler = new SequenceHttpMessageHandler((_, _, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, rawOuterBody)));

        var provider = new OpenAiCompatibleAiProvider(
            new HttpClient(handler),
            Options.Create(CreateOptions(maxRetries: 2, baseDelayMs: 1, maxDelayMs: 10)),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D")));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task MarkdownFencedJson_IsParsed_AndInvalidInnerJsonOrFieldsFailSafely()
    {
        // 1. Valid Markdown-fenced JSON
        var validHandler = new SequenceHttpMessageHandler((_, _, _) =>
            Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                WrapOpenAiContent("```json\n{\"recommendedPriority\":\"Medium\",\"explanation\":\"Normal request.\"}\n```"))));

        var validProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(validHandler),
            Options.Create(CreateOptions()),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var parsed = await validProvider.RecommendPriorityAsync(
            new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D"));
        Assert.Equal(TicketPriority.Medium, parsed.RecommendedPriority);

        // 2. Malformed inner JSON, missing fields, invalid enum
        foreach (var badInner in new[]
        {
            "{broken-json",
            "{\"explanation\":\"Missing priority\"}",
            "{\"recommendedPriority\":\"Urgent\",\"explanation\":\"Invalid enum\"}",
            "{\"recommendedPriority\":\"High\"}"
        })
        {
            var badHandler = new SequenceHttpMessageHandler((_, _, _) =>
                Task.FromResult(JsonResponse(HttpStatusCode.OK, WrapOpenAiContent(badInner))));

            var badProvider = new OpenAiCompatibleAiProvider(
                new HttpClient(badHandler),
                Options.Create(CreateOptions(maxRetries: 2)),
                NullLogger<OpenAiCompatibleAiProvider>.Instance);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                badProvider.RecommendPriorityAsync(new AiPriorityRecommendationInput("C", "S", TicketPriority.Low, "T", "D")));
            Assert.Equal(1, badHandler.CallCount);
        }
    }
}
