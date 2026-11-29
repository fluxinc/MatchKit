using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MatchKit.Core
{
    /// <summary>
    /// Orchestrates the complete automation workflow: text extraction, URL calling, and JSON parsing.
    /// Used by both console and tray applications.
    /// </summary>
    public class AutomationOrchestrator
    {
        private readonly ITextExtractor _textExtractor;
        private readonly HttpUtilityService _httpService;
        private readonly Action<string>? _defaultDebugLog;

        public ITextExtractor AutomationService => _textExtractor;

        public AutomationOrchestrator(
            bool debugMode = false,
            ITextExtractor? textExtractor = null,
            HttpUtilityService? httpService = null,
            Action<string>? debugLog = null)
        {
            _defaultDebugLog = debugLog ?? (debugMode ? (Action<string>)Console.WriteLine : null);
            _textExtractor = textExtractor ?? new TextAutomationService(debugMode);
            _httpService = httpService ?? HttpUtilityService.Shared;
        }

        public class AutomationConfig
        {
            public string WindowIdentifier { get; set; } = string.Empty;
            public string RegexPattern { get; set; } = string.Empty;
            public string? UrlTemplate { get; set; }
            public string? JsonKey { get; set; }
            public bool DebugMode { get; set; }
            public TimeSpan? RequestTimeout { get; set; }
        }

        public class AutomationResult
        {
            public bool Success { get; set; }
            public string? Value { get; set; }
            public string? Error { get; set; }
            public AutomationErrorCode ErrorCode { get; set; }
            public AutomationStep FailedStep { get; set; }
            public string? UserMessage { get; set; }
            public string? TechnicalDetail { get; set; }
            public int? HttpStatusCode { get; set; }
            public string? ExtractedText { get; set; }
            public string? RawResponse { get; set; }
            public TimeSpan Duration { get; set; }

            public DiagnosticEntry ToDiagnosticEntry(DateTime? timestampUtc = null)
            {
                return new DiagnosticEntry(
                    timestampUtc ?? DateTime.UtcNow,
                    Success,
                    FailedStep,
                    ErrorCode,
                    UserMessage ?? (Success ? "Success" : Error ?? "Unknown error"),
                    TechnicalDetail ?? (Success ? "Completed successfully." : Error ?? "Unknown error"),
                    Duration);
            }
        }

        public async Task<AutomationResult> ExecuteAsync(
            AutomationConfig config,
            CancellationToken cancellationToken = default,
            Action<string>? debugLog = null)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Action<string>? logger = debugLog ?? (config?.DebugMode == true ? (_defaultDebugLog ?? Console.WriteLine) : _defaultDebugLog);

            if (config == null ||
                string.IsNullOrWhiteSpace(config.WindowIdentifier) ||
                string.IsNullOrWhiteSpace(config.RegexPattern))
            {
                return Fail(
                    sw,
                    AutomationErrorCode.InvalidConfiguration,
                    AutomationStep.Validation,
                    "Window identifier and regex pattern are required.");
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger?.Invoke($"[AutomationOrchestrator] Starting run for window '{config.WindowIdentifier}' with regex '{config.RegexPattern}'");

                // Step 1: Extract and match text from target window
                TextExtractionResult extraction = await _textExtractor
                    .ExtractAndMatchAsync(config.WindowIdentifier, config.RegexPattern, logger, cancellationToken)
                    .ConfigureAwait(false);

                if (!extraction.Success || extraction.MatchedText == null)
                {
                    return Fail(
                        sw,
                        extraction.ErrorCode != AutomationErrorCode.None ? extraction.ErrorCode : AutomationErrorCode.RegexNoMatch,
                        extraction.FailedStep != AutomationStep.None ? extraction.FailedStep : AutomationStep.RegexMatch,
                        extraction.TechnicalDetail ?? "Failed to extract matching text from window.");
                }

                string value = extraction.MatchedText;
                string? rawResponse = null;

                // Step 2: Optional HTTP request
                if (!string.IsNullOrWhiteSpace(config.UrlTemplate))
                {
                    string urlTemplate = config.UrlTemplate!;
                    string actualUrl = urlTemplate.Replace("$1", Uri.EscapeDataString(extraction.MatchedText));

                    HttpFetchResult httpResult = await _httpService
                        .GetUrlContentAsync(actualUrl, urlTemplate, config.RequestTimeout, logger, cancellationToken)
                        .ConfigureAwait(false);

                    if (!httpResult.Success)
                    {
                        return Fail(
                            sw,
                            httpResult.ErrorCode,
                            AutomationStep.HttpRequest,
                            httpResult.TechnicalDetail ?? "HTTP request failed.",
                            httpResult.StatusCode);
                    }

                    rawResponse = httpResult.ResponseBody ?? string.Empty;
                    value = rawResponse;

                    // Step 3: Optional JSON extraction (supports both root objects and root arrays)
                    if (!string.IsNullOrWhiteSpace(config.JsonKey))
                    {
                        string jsonKey = config.JsonKey!;
                        if (string.IsNullOrWhiteSpace(rawResponse))
                        {
                            return Fail(
                                sw,
                                AutomationErrorCode.JsonParseError,
                                AutomationStep.JsonExtraction,
                                $"Server returned an empty response body when extracting JSON key '{jsonKey}'.");
                        }

                        try
                        {
                            JToken root = JToken.Parse(rawResponse);
                            JToken? token = root.SelectToken(jsonKey);

                            if (token == null || token.Type == JTokenType.Null)
                            {
                                return Fail(
                                    sw,
                                    AutomationErrorCode.JsonKeyNotFound,
                                    AutomationStep.JsonExtraction,
                                    $"JSON key/path '{jsonKey}' was not found in server response.");
                            }

                            value = token.ToString();
                        }
                        catch (JsonReaderException ex)
                        {
                            // Omit ex.Message to avoid leaking response body snippets (potential PHI) into diagnostics.
                            return Fail(
                                sw,
                                AutomationErrorCode.JsonParseError,
                                AutomationStep.JsonExtraction,
                                $"Server response was not valid JSON (line {ex.LineNumber}, position {ex.LinePosition}).");
                        }
                        catch (JsonException)
                        {
                            return Fail(
                                sw,
                                AutomationErrorCode.JsonParseError,
                                AutomationStep.JsonExtraction,
                                $"Failed to evaluate JSON key/path '{jsonKey}'.");
                        }
                    }
                }

                if (string.IsNullOrEmpty(value))
                {
                    AutomationStep emptyStep = string.IsNullOrWhiteSpace(config.UrlTemplate)
                        ? AutomationStep.RegexMatch
                        : (string.IsNullOrWhiteSpace(config.JsonKey) ? AutomationStep.HttpRequest : AutomationStep.JsonExtraction);

                    return Fail(
                        sw,
                        AutomationErrorCode.EmptyResult,
                        emptyStep,
                        "The automation completed without error, but produced an empty value.");
                }

                sw.Stop();
                return new AutomationResult
                {
                    Success = true,
                    Value = value,
                    ExtractedText = extraction.MatchedText,
                    RawResponse = rawResponse,
                    ErrorCode = AutomationErrorCode.None,
                    FailedStep = AutomationStep.None,
                    UserMessage = UserFriendlyErrors.GetMessage(AutomationErrorCode.None),
                    TechnicalDetail = $"Completed successfully ({value.Length} chars).",
                    Duration = sw.Elapsed
                };
            }
            catch (OperationCanceledException)
            {
                return Fail(
                    sw,
                    AutomationErrorCode.Cancelled,
                    AutomationStep.None,
                    "Operation was cancelled.");
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[AutomationOrchestrator] Exception caught: {ex}");
                return Fail(
                    sw,
                    AutomationErrorCode.UnexpectedError,
                    AutomationStep.None,
                    $"Unexpected error ({ex.GetType().Name}): {ex.Message}");
            }
        }

        public IReadOnlyList<WindowInfo> ListAvailableWindows(Action<string>? debugLog = null)
        {
            return _textExtractor.ListAvailableWindows(debugLog ?? _defaultDebugLog);
        }

        private static AutomationResult Fail(
            Stopwatch sw,
            AutomationErrorCode code,
            AutomationStep step,
            string technicalDetail,
            int? httpStatusCode = null)
        {
            sw.Stop();
            string userMessage = UserFriendlyErrors.GetMessage(code, httpStatusCode);
            return new AutomationResult
            {
                Success = false,
                ErrorCode = code,
                FailedStep = step,
                UserMessage = userMessage,
                Error = userMessage,
                TechnicalDetail = technicalDetail,
                HttpStatusCode = httpStatusCode,
                Duration = sw.Elapsed
            };
        }
    }
}
