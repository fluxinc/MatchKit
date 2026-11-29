using System;
using System.Collections.Generic;
using System.Text;

namespace MatchKit.Core
{
    public enum AutomationErrorCode
    {
        None = 0,
        InvalidConfiguration,
        WindowNotFound,
        NoTextExtracted,
        InvalidRegex,
        RegexTimeout,
        RegexNoMatch,
        HttpNetworkError,
        HttpTimeout,
        HttpStatusError,
        JsonParseError,
        JsonKeyNotFound,
        EmptyResult,
        ClipboardError,
        Cancelled,
        UnexpectedError
    }

    public enum AutomationStep
    {
        None = 0,
        Validation,
        WindowLookup,
        TextExtraction,
        RegexMatch,
        HttpRequest,
        JsonExtraction,
        ClipboardPaste
    }

    public sealed class DiagnosticEntry
    {
        public DateTime TimestampUtc { get; }
        public bool Success { get; }
        public AutomationStep Step { get; }
        public AutomationErrorCode ErrorCode { get; }
        public string UserMessage { get; }
        public string TechnicalDetail { get; }
        public TimeSpan Duration { get; }

        public DiagnosticEntry(
            DateTime timestampUtc,
            bool success,
            AutomationStep step,
            AutomationErrorCode errorCode,
            string userMessage,
            string technicalDetail,
            TimeSpan duration)
        {
            TimestampUtc = timestampUtc;
            Success = success;
            Step = step;
            ErrorCode = errorCode;
            UserMessage = userMessage;
            TechnicalDetail = technicalDetail;
            Duration = duration;
        }

        public string FormatLine()
        {
            string status = Success ? "OK" : $"ERROR ({ErrorCode})";
            return $"[{TimestampUtc:yyyy-MM-dd HH:mm:ss}Z] {status} | Step: {Step} | Duration: {(int)Duration.TotalMilliseconds}ms | {TechnicalDetail}";
        }
    }

    /// <summary>
    /// Thread-safe, bounded in-memory diagnostic ring buffer.
    /// Stores sanitized operational metadata only (never extracted window text, titles, substituted values, or HTTP bodies).
    /// </summary>
    public sealed class DiagnosticLog
    {
        private readonly object _syncRoot = new object();
        private readonly Queue<DiagnosticEntry> _entries = new Queue<DiagnosticEntry>();
        private readonly int _capacity;

        public DiagnosticLog(int capacity = 50)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
            }
            _capacity = capacity;
        }

        public void Record(DiagnosticEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            lock (_syncRoot)
            {
                while (_entries.Count >= _capacity)
                {
                    _entries.Dequeue();
                }
                _entries.Enqueue(entry);
            }
        }

        public IReadOnlyList<DiagnosticEntry> GetEntries()
        {
            lock (_syncRoot)
            {
                return _entries.ToArray();
            }
        }

        public DiagnosticEntry? GetLastError()
        {
            lock (_syncRoot)
            {
                DiagnosticEntry? lastError = null;
                foreach (DiagnosticEntry entry in _entries)
                {
                    if (!entry.Success)
                    {
                        lastError = entry;
                    }
                }
                return lastError;
            }
        }

        public DiagnosticEntry? GetLastEntry()
        {
            lock (_syncRoot)
            {
                DiagnosticEntry? last = null;
                foreach (DiagnosticEntry entry in _entries)
                {
                    last = entry;
                }
                return last;
            }
        }

        public string FormatReport(string? configSummary = null)
        {
            DiagnosticEntry[] snapshot;
            lock (_syncRoot)
            {
                snapshot = _entries.ToArray();
            }

            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(configSummary))
            {
                sb.AppendLine(configSummary);
                sb.AppendLine();
            }

            if (snapshot.Length == 0)
            {
                sb.AppendLine("No operations recorded in this session yet.");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine($"Recent operations (most recent first, max {_capacity}, sanitized):");
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                sb.AppendLine(snapshot[i].FormatLine());
            }

            return sb.ToString().TrimEnd();
        }
    }

    public static class UserFriendlyErrors
    {
        public static string GetMessage(AutomationErrorCode code, int? httpStatusCode = null)
        {
            switch (code)
            {
                case AutomationErrorCode.None:
                    return "Operation completed successfully.";
                case AutomationErrorCode.InvalidConfiguration:
                    return "MatchKit configuration is incomplete or invalid.";
                case AutomationErrorCode.WindowNotFound:
                    return "Target window not found — check that the application is open.";
                case AutomationErrorCode.NoTextExtracted:
                    return "No readable text found in the target window.";
                case AutomationErrorCode.InvalidRegex:
                    return "Configured regular expression pattern is invalid.";
                case AutomationErrorCode.RegexTimeout:
                    return "Pattern matching timed out on the target window.";
                case AutomationErrorCode.RegexNoMatch:
                    return "Configured pattern was not found in the target window.";
                case AutomationErrorCode.HttpTimeout:
                    return "Server request timed out.";
                case AutomationErrorCode.HttpNetworkError:
                    return "Could not connect to the configured server.";
                case AutomationErrorCode.HttpStatusError:
                    if (httpStatusCode == 401 || httpStatusCode == 403)
                        return $"Server rejected authentication or permissions (HTTP {httpStatusCode}).";
                    if (httpStatusCode == 404)
                        return "Requested record was not found on the server (HTTP 404).";
                    if (httpStatusCode.HasValue)
                        return $"Server returned an error (HTTP {httpStatusCode.Value}).";
                    return "Server returned an error response.";
                case AutomationErrorCode.JsonParseError:
                    return "Server returned data that could not be parsed as JSON.";
                case AutomationErrorCode.JsonKeyNotFound:
                    return "Configured JSON field was not found in the server response.";
                case AutomationErrorCode.EmptyResult:
                    return "No text was returned to paste.";
                case AutomationErrorCode.ClipboardError:
                    return "Windows clipboard is busy — please try again.";
                case AutomationErrorCode.Cancelled:
                    return "Operation was cancelled.";
                default:
                    return "Unable to complete the operation. Open Diagnostics for details.";
            }
        }
    }
}
