using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MatchKit.Core
{
    public sealed class HttpFetchResult
    {
        public bool Success { get; }
        public string? ResponseBody { get; }
        public int? StatusCode { get; }
        public AutomationErrorCode ErrorCode { get; }
        public string? TechnicalDetail { get; }
        public string? UserMessage { get; }

        private HttpFetchResult(
            bool success,
            string? responseBody,
            int? statusCode,
            AutomationErrorCode errorCode,
            string? technicalDetail,
            string? userMessage)
        {
            Success = success;
            ResponseBody = responseBody;
            StatusCode = statusCode;
            ErrorCode = errorCode;
            TechnicalDetail = technicalDetail;
            UserMessage = userMessage;
        }

        public static HttpFetchResult Ok(string responseBody, int statusCode) =>
            new HttpFetchResult(true, responseBody, statusCode, AutomationErrorCode.None, null, null);

        public static HttpFetchResult Fail(
            AutomationErrorCode errorCode,
            string technicalDetail,
            int? statusCode = null) =>
            new HttpFetchResult(
                false,
                null,
                statusCode,
                errorCode,
                technicalDetail,
                UserFriendlyErrors.GetMessage(errorCode, statusCode));
    }

    public class HttpUtilityService
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);
        private const int ConnectionLeaseTimeoutMs = 60_000;

        private static readonly Lazy<HttpUtilityService> DefaultInstance =
            new Lazy<HttpUtilityService>(() => new HttpUtilityService());

        private readonly HttpClient _httpClient;
        private readonly TimeSpan _defaultTimeout;
        private readonly bool _configureServicePoint;

        public static HttpUtilityService Shared => DefaultInstance.Value;

        public HttpUtilityService(HttpMessageHandler? handler = null, TimeSpan? defaultTimeout = null)
        {
            _defaultTimeout = defaultTimeout ?? DefaultTimeout;
            _configureServicePoint = handler == null;

            HttpMessageHandler effectiveHandler = handler ?? new HttpClientHandler
            {
                UseDefaultCredentials = true
            };

            _httpClient = new HttpClient(effectiveHandler, disposeHandler: handler == null)
            {
                // Per-request timeouts are enforced via linked CancellationTokenSource so the shared HttpClient stays reusable.
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        public static string DescribeSanitizedEndpoint(string? urlTemplate, Uri? resolvedUri = null)
        {
            if (resolvedUri != null)
            {
                return $"{resolvedUri.Scheme}://{resolvedUri.Authority}";
            }

            if (!string.IsNullOrWhiteSpace(urlTemplate) &&
                Uri.TryCreate(urlTemplate!.Replace("$1", "placeholder"), UriKind.Absolute, out Uri? templateUri))
            {
                return $"{templateUri.Scheme}://{templateUri.Authority}";
            }

            return "(configured endpoint)";
        }

        public async Task<HttpFetchResult> GetUrlContentAsync(
            string url,
            string? urlTemplateForDiagnostics = null,
            TimeSpan? timeout = null,
            Action<string>? debugLog = null,
            CancellationToken cancellationToken = default)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return HttpFetchResult.Fail(
                    AutomationErrorCode.InvalidConfiguration,
                    $"Invalid URL template: '{urlTemplateForDiagnostics ?? "(empty)"}'. Must be an absolute http:// or https:// URL.");
            }

            string endpoint = DescribeSanitizedEndpoint(urlTemplateForDiagnostics, uri);
            TimeSpan effectiveTimeout = timeout ?? _defaultTimeout;
            if (effectiveTimeout <= TimeSpan.Zero)
            {
                return HttpFetchResult.Fail(
                    AutomationErrorCode.InvalidConfiguration,
                    "HTTP request timeout must be greater than zero.");
            }

            debugLog?.Invoke($"[CoreSvc.Http] Requesting {endpoint} (timeout {effectiveTimeout.TotalSeconds:0.#}s)");

            if (_configureServicePoint)
            {
                try
                {
                    ServicePoint sp = ServicePointManager.FindServicePoint(uri);
                    sp.ConnectionLeaseTimeout = ConnectionLeaseTimeoutMs;
                }
                catch
                {
                    // Ignore if ServicePoint configuration is unavailable in the runtime environment.
                }
            }

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(effectiveTimeout);

            try
            {
                using HttpResponseMessage response = await _httpClient.GetAsync(uri, timeoutCts.Token).ConfigureAwait(false);
                int statusCode = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    string responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    debugLog?.Invoke($"[CoreSvc.Http] Success from {endpoint}: HTTP {statusCode}, body length {responseBody.Length}");
                    return HttpFetchResult.Ok(responseBody, statusCode);
                }

                string detail = $"HTTP {statusCode} ({response.ReasonPhrase ?? response.StatusCode.ToString()}) from {endpoint}.";
                debugLog?.Invoke($"[CoreSvc.Http] Failure: {detail}");
                return HttpFetchResult.Fail(AutomationErrorCode.HttpStatusError, detail, statusCode);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                debugLog?.Invoke($"[CoreSvc.Http] Request cancelled for {endpoint}.");
                return HttpFetchResult.Fail(AutomationErrorCode.Cancelled, $"HTTP request to {endpoint} was cancelled.");
            }
            catch (OperationCanceledException)
            {
                string detail = $"HTTP request to {endpoint} timed out after {effectiveTimeout.TotalSeconds:0.#}s.";
                debugLog?.Invoke($"[CoreSvc.Http] Timeout: {detail}");
                return HttpFetchResult.Fail(AutomationErrorCode.HttpTimeout, detail);
            }
            catch (HttpRequestException ex)
            {
                string inner = ex.InnerException != null ? $" ({ex.InnerException.GetType().Name}: {ex.InnerException.Message})" : string.Empty;
                string detail = $"Network error calling {endpoint}: {ex.Message}{inner}";
                debugLog?.Invoke($"[CoreSvc.Http] Exception: {detail}");
                return HttpFetchResult.Fail(AutomationErrorCode.HttpNetworkError, detail);
            }
            catch (Exception ex)
            {
                string detail = $"Unexpected HTTP error calling {endpoint}: {ex.GetType().Name}: {ex.Message}";
                debugLog?.Invoke($"[CoreSvc.Http] Unexpected exception: {detail}");
                return HttpFetchResult.Fail(AutomationErrorCode.UnexpectedError, detail);
            }
        }
    }
}
