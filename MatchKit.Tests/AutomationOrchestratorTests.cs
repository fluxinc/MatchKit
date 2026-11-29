using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MatchKit.Core;
using Xunit;

namespace MatchKit.Tests
{
    public class AutomationOrchestratorTests
    {
        private sealed class FakeTextExtractor : ITextExtractor
        {
            private readonly Func<string, string, CancellationToken, Task<TextExtractionResult>> _handler;

            public FakeTextExtractor(Func<string, string, CancellationToken, Task<TextExtractionResult>> handler)
            {
                _handler = handler;
            }

            public static FakeTextExtractor FromWindowText(string? windowText) =>
                new FakeTextExtractor((_, regex, _) =>
                    Task.FromResult(TextAutomationService.MatchText(windowText, regex)));

            public static FakeTextExtractor WindowNotFound() =>
                new FakeTextExtractor((windowId, _, _) =>
                    Task.FromResult(TextExtractionResult.Fail(
                        AutomationErrorCode.WindowNotFound,
                        AutomationStep.WindowLookup,
                        $"Target window matching '{windowId}' was not found.")));

            public Task<TextExtractionResult> ExtractAndMatchAsync(
                string windowIdentifier,
                string regexPattern,
                Action<string>? debugLog = null,
                CancellationToken cancellationToken = default) =>
                _handler(windowIdentifier, regexPattern, cancellationToken);

            public IReadOnlyList<WindowInfo> ListAvailableWindows(Action<string>? debugLog = null) =>
                Array.Empty<WindowInfo>();
        }

        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
            public Uri? LastRequestUri { get; private set; }

            public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequestUri = request.RequestUri;
                return _handler(request, cancellationToken);
            }
        }

        [Fact]
        public async Task ExecuteAsync_WindowNotFound_ReturnsWindowNotFoundCodeAndSpecificMessage()
        {
            AutomationOrchestrator orchestrator = new AutomationOrchestrator(textExtractor: FakeTextExtractor.WindowNotFound());

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "MissingApp",
                RegexPattern = @"INV-(\d+)"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.WindowNotFound, result.ErrorCode);
            Assert.Equal(AutomationStep.WindowLookup, result.FailedStep);
            Assert.Contains("Target window not found", result.UserMessage);
        }

        [Fact]
        public async Task ExecuteAsync_InvalidRegex_FailsWithInvalidRegexCode()
        {
            AutomationOrchestrator orchestrator = new AutomationOrchestrator(textExtractor: FakeTextExtractor.FromWindowText("INV-123"));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = "([unclosed"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.InvalidRegex, result.ErrorCode);
            Assert.Equal(AutomationStep.Validation, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_NoTextExtracted_ReturnsNoTextExtractedCode()
        {
            AutomationOrchestrator orchestrator = new AutomationOrchestrator(textExtractor: FakeTextExtractor.FromWindowText("   "));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"INV-(\d+)"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.NoTextExtracted, result.ErrorCode);
            Assert.Equal(AutomationStep.TextExtraction, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_RegexNoMatch_ReturnsRegexNoMatchCode()
        {
            AutomationOrchestrator orchestrator = new AutomationOrchestrator(textExtractor: FakeTextExtractor.FromWindowText("No invoice here"));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"INV-(\d+)"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.RegexNoMatch, result.ErrorCode);
            Assert.Equal(AutomationStep.RegexMatch, result.FailedStep);
        }

        [Fact]
        public void MatchText_CatastrophicRegex_TimesOutCleanly()
        {
            string pathologicalInput = new string('a', 30) + "!";
            TextExtractionResult result = TextAutomationService.MatchText(
                pathologicalInput,
                @"^(a+)+$",
                regexTimeout: TimeSpan.FromMilliseconds(50));

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.RegexTimeout, result.ErrorCode);
            Assert.Equal(AutomationStep.RegexMatch, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_HttpAndJsonObject_ExtractsCaptureGroupSubstitutesUrlAndParsesJson()
        {
            var handler = new StubHttpMessageHandler((req, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"invoice\":{\"total\":\"$1,235.00\"}}", Encoding.UTF8, "application/json")
                }));

            var http = new HttpUtilityService(handler);
            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("Order header\nInvoice: INV-4299"),
                httpService: http);

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "BillingApp",
                RegexPattern = @"INV-(\d+)",
                UrlTemplate = "https://api.example.test/invoices/$1",
                JsonKey = "invoice.total"
            });

            Assert.True(result.Success);
            Assert.Equal("4299", result.ExtractedText);
            Assert.Equal("$1,235.00", result.Value);
            Assert.Equal("https://api.example.test/invoices/4299", handler.LastRequestUri?.ToString());
        }

        [Fact]
        public async Task ExecuteAsync_JsonRootArray_ExtractsElementSuccessfully()
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[{\"name\":\"First Item\"},{\"name\":\"Second Item\"}]", Encoding.UTF8, "application/json")
                }));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("ID=99"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"ID=(\d+)",
                UrlTemplate = "https://api.example.test/items/$1",
                JsonKey = "[0].name"
            });

            Assert.True(result.Success);
            Assert.Equal("First Item", result.Value);
        }

        [Fact]
        public async Task ExecuteAsync_HttpStatus404_ReturnsStatusCodeAndSanitizesSubstitutedToken()
        {
            const string sensitiveToken = "SECRET-ACCESSION-987654";
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    ReasonPhrase = "Not Found"
                }));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText($"Record: {sensitiveToken}"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"Record:\s+([A-Z0-9-]+)",
                UrlTemplate = "https://api.example.test/records/$1",
                JsonKey = "body"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.HttpStatusError, result.ErrorCode);
            Assert.Equal(404, result.HttpStatusCode);
            Assert.Contains("404", result.UserMessage);
            Assert.DoesNotContain(sensitiveToken, result.TechnicalDetail ?? string.Empty);
            Assert.DoesNotContain(sensitiveToken, result.UserMessage ?? string.Empty);
        }

        [Fact]
        public async Task ExecuteAsync_HttpTimeout_ReturnsHttpTimeoutCode()
        {
            var handler = new StubHttpMessageHandler(async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("KEY-123"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"KEY-(\d+)",
                UrlTemplate = "https://slow.example.test/$1",
                RequestTimeout = TimeSpan.FromMilliseconds(80)
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.HttpTimeout, result.ErrorCode);
            Assert.Equal(AutomationStep.HttpRequest, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_HttpNetworkError_ReturnsHttpNetworkErrorCode()
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                throw new HttpRequestException("Host unreachable"));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("KEY-123"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"KEY-(\d+)",
                UrlTemplate = "https://down.example.test/$1"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.HttpNetworkError, result.ErrorCode);
            Assert.Equal(AutomationStep.HttpRequest, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_InvalidJson_DoesNotLeakRawResponseBodyIntoDiagnostics()
        {
            const string sensitiveBody = "<html>Patient John Doe MRN 5551234</html>";
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sensitiveBody, Encoding.UTF8, "text/html")
                }));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("KEY-123"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"KEY-(\d+)",
                UrlTemplate = "https://api.example.test/$1",
                JsonKey = "report.text"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.JsonParseError, result.ErrorCode);
            Assert.DoesNotContain("John Doe", result.TechnicalDetail ?? string.Empty);
            Assert.DoesNotContain("5551234", result.TechnicalDetail ?? string.Empty);
            Assert.DoesNotContain("<html>", result.TechnicalDetail ?? string.Empty);
        }

        [Fact]
        public async Task ExecuteAsync_MissingJsonKey_ReturnsJsonKeyNotFound()
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"other\":\"value\"}", Encoding.UTF8, "application/json")
                }));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("KEY-123"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"KEY-(\d+)",
                UrlTemplate = "https://api.example.test/$1",
                JsonKey = "report.body"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.JsonKeyNotFound, result.ErrorCode);
            Assert.Equal(AutomationStep.JsonExtraction, result.FailedStep);
        }

        [Fact]
        public async Task ExecuteAsync_EmptyJsonStringValue_ReturnsEmptyResultCode()
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"body\":\"\"}", Encoding.UTF8, "application/json")
                }));

            var orchestrator = new AutomationOrchestrator(
                textExtractor: FakeTextExtractor.FromWindowText("KEY-123"),
                httpService: new HttpUtilityService(handler));

            var result = await orchestrator.ExecuteAsync(new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = "App",
                RegexPattern = @"KEY-(\d+)",
                UrlTemplate = "https://api.example.test/$1",
                JsonKey = "body"
            });

            Assert.False(result.Success);
            Assert.Equal(AutomationErrorCode.EmptyResult, result.ErrorCode);
        }
    }
}
