using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
#if NETFRAMEWORK
using System.Windows.Automation;
#endif

namespace MatchKit.Core
{
    public sealed class WindowInfo
    {
        public string Title { get; }
        public string ProcessName { get; }
        public int ProcessId { get; }

        public WindowInfo(string title, string processName, int processId)
        {
            Title = title;
            ProcessName = processName;
            ProcessId = processId;
        }
    }

    public sealed class TextExtractionResult
    {
        public bool Success { get; }
        public string? MatchedText { get; }
        public AutomationErrorCode ErrorCode { get; }
        public AutomationStep FailedStep { get; }
        public string? TechnicalDetail { get; }
        public string? UserMessage { get; }

        private TextExtractionResult(
            bool success,
            string? matchedText,
            AutomationErrorCode errorCode,
            AutomationStep failedStep,
            string? technicalDetail,
            string? userMessage)
        {
            Success = success;
            MatchedText = matchedText;
            ErrorCode = errorCode;
            FailedStep = failedStep;
            TechnicalDetail = technicalDetail;
            UserMessage = userMessage;
        }

        public static TextExtractionResult Ok(string matchedText) =>
            new TextExtractionResult(true, matchedText, AutomationErrorCode.None, AutomationStep.None, null, null);

        public static TextExtractionResult Fail(
            AutomationErrorCode errorCode,
            AutomationStep failedStep,
            string technicalDetail) =>
            new TextExtractionResult(
                false,
                null,
                errorCode,
                failedStep,
                technicalDetail,
                UserFriendlyErrors.GetMessage(errorCode));
    }

    public interface ITextExtractor
    {
        Task<TextExtractionResult> ExtractAndMatchAsync(
            string windowIdentifier,
            string regexPattern,
            Action<string>? debugLog = null,
            CancellationToken cancellationToken = default);

        IReadOnlyList<WindowInfo> ListAvailableWindows(Action<string>? debugLog = null);
    }

    public class TextAutomationService : ITextExtractor
    {
        public static readonly TimeSpan DefaultRegexTimeout = TimeSpan.FromSeconds(2);

        private readonly bool _debugMode;

        public TextAutomationService(bool debugMode = false)
        {
            _debugMode = debugMode;
        }

        /// <summary>
        /// Pure helper that validates and applies a regex against extracted text with a bounded timeout.
        /// </summary>
        public static TextExtractionResult MatchText(
            string? allText,
            string regexPattern,
            TimeSpan? regexTimeout = null,
            Action<string>? debugLog = null)
        {
            Regex regex;
            try
            {
                regex = new Regex(
                    regexPattern,
                    RegexOptions.Multiline | RegexOptions.IgnoreCase,
                    regexTimeout ?? DefaultRegexTimeout);
            }
            catch (ArgumentException ex)
            {
                debugLog?.Invoke($"[CoreSvc] Invalid regex pattern: {ex.Message}");
                return TextExtractionResult.Fail(
                    AutomationErrorCode.InvalidRegex,
                    AutomationStep.Validation,
                    $"Invalid regex pattern: {ex.Message}");
            }

            if (string.IsNullOrWhiteSpace(allText))
            {
                return TextExtractionResult.Fail(
                    AutomationErrorCode.NoTextExtracted,
                    AutomationStep.TextExtraction,
                    "No readable text was extracted from the target window.");
            }

            try
            {
                Match m = regex.Match(allText);
                if (m.Success)
                {
                    string result = m.Groups.Count > 1 && !string.IsNullOrEmpty(m.Groups[1].Value)
                        ? m.Groups[1].Value
                        : m.Value;
                    debugLog?.Invoke($"[CoreSvc] Match found (length {result.Length}).");
                    return TextExtractionResult.Ok(result);
                }

                debugLog?.Invoke("[CoreSvc] No match found.");
                return TextExtractionResult.Fail(
                    AutomationErrorCode.RegexNoMatch,
                    AutomationStep.RegexMatch,
                    $"Regex pattern '{regexPattern}' did not match extracted window text.");
            }
            catch (RegexMatchTimeoutException)
            {
                debugLog?.Invoke("[CoreSvc] Regex matching timed out.");
                return TextExtractionResult.Fail(
                    AutomationErrorCode.RegexTimeout,
                    AutomationStep.RegexMatch,
                    $"Regex matching timed out after {(regexTimeout ?? DefaultRegexTimeout).TotalSeconds:0.#}s.");
            }
        }

        /// <summary>
        /// Runs all UI Automation work inside a single background (MTA) thread so AutomationElement never crosses onto an STA UI thread.
        /// </summary>
        public Task<TextExtractionResult> ExtractAndMatchAsync(
            string windowIdentifier,
            string regexPattern,
            Action<string>? debugLog = null,
            CancellationToken cancellationToken = default)
        {
#if NETFRAMEWORK
            Action<string>? logger = debugLog ?? (_debugMode ? (Action<string>)Console.WriteLine : null);

            // Fail fast on invalid regex before walking the UI tree.
            try
            {
                _ = new Regex(regexPattern, RegexOptions.Multiline | RegexOptions.IgnoreCase, DefaultRegexTimeout);
            }
            catch (ArgumentException ex)
            {
                logger?.Invoke($"[CoreSvc] Invalid regex pattern: {ex.Message}");
                return Task.FromResult(TextExtractionResult.Fail(
                    AutomationErrorCode.InvalidRegex,
                    AutomationStep.Validation,
                    $"Invalid regex pattern: {ex.Message}"));
            }

            return Task.Run(() => ExtractAndMatchSync(windowIdentifier, regexPattern, logger, cancellationToken), cancellationToken);
#else
            throw new PlatformNotSupportedException("UI Automation extraction is only supported on Windows (.NET Framework 4.8).");
#endif
        }

#if NETFRAMEWORK
        private TextExtractionResult ExtractAndMatchSync(
            string windowIdentifier,
            string regexPattern,
            Action<string>? debugLog,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            debugLog?.Invoke($"[CoreSvc] Attempting extraction: Window '{windowIdentifier}', Regex: '{regexPattern}'");

            AutomationElement? targetWindow = FindWindow(windowIdentifier, debugLog, cancellationToken);
            if (targetWindow == null)
            {
                return TextExtractionResult.Fail(
                    AutomationErrorCode.WindowNotFound,
                    AutomationStep.WindowLookup,
                    $"Target window matching '{windowIdentifier}' was not found.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            string allText = GetTextFromElement(targetWindow, debugLog, cancellationToken);
            return MatchText(allText, regexPattern, DefaultRegexTimeout, debugLog);
        }

        private static AutomationElement? FindWindow(
            string identifier,
            Action<string>? debugLog,
            CancellationToken cancellationToken)
        {
            debugLog?.Invoke($"[CoreSvc] Attempting to find window with identifier: `{identifier}`");

            Regex? titleRegex = null;
            try
            {
                titleRegex = new Regex(identifier, RegexOptions.IgnoreCase, DefaultRegexTimeout);
            }
            catch (ArgumentException ex)
            {
                debugLog?.Invoke($"[CoreSvc] Identifier '{identifier}' is not a valid regex ({ex.Message}); will try literal/process matching.");
            }

            AutomationElementCollection windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
            foreach (AutomationElement windowElement in windows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (windowElement == null) continue;
                    string windowName = windowElement.Current.Name;
                    if (string.IsNullOrEmpty(windowName) || windowElement.Current.IsOffscreen)
                        continue;

                    bool matched = false;
                    if (titleRegex != null)
                    {
                        try
                        {
                            matched = titleRegex.IsMatch(windowName);
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            matched = false;
                        }
                    }
                    else
                    {
                        matched = windowName.IndexOf(identifier, StringComparison.OrdinalIgnoreCase) >= 0;
                    }

                    if (!matched) continue;

                    debugLog?.Invoke($"[CoreSvc] Found window by title match (PID: {windowElement.Current.ProcessId}).");
                    return windowElement;
                }
                catch (ElementNotAvailableException)
                {
                    continue;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    debugLog?.Invoke($"[CoreSvc] Skipping window during title scan: {ex.Message}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                string processNameForSearch = identifier;
                if (identifier.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    processNameForSearch = identifier.Substring(0, identifier.Length - 4);
                }

                Process[] processes = Process.GetProcessesByName(processNameForSearch);
                try
                {
                    foreach (Process p in processes)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            IntPtr handle = p.MainWindowHandle;
                            if (handle == IntPtr.Zero) continue;

                            AutomationElement? window = AutomationElement.FromHandle(handle);
                            if (window == null || string.IsNullOrEmpty(window.Current.Name)) continue;

                            debugLog?.Invoke($"[CoreSvc] Found window by process name '{processNameForSearch}' (PID: {p.Id}).");
                            return window;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            debugLog?.Invoke($"[CoreSvc] Skipping process candidate during lookup: {ex.Message}");
                        }
                    }
                }
                finally
                {
                    foreach (Process p in processes)
                    {
                        p.Dispose();
                    }
                }
            }
            catch (ArgumentException ex)
            {
                debugLog?.Invoke($"[CoreSvc] Error finding process by name '{identifier}': {ex.Message}");
            }

            debugLog?.Invoke($"[CoreSvc] Window '{identifier}' not found.");
            return null;
        }

        private static string GetTextFromElement(
            AutomationElement element,
            Action<string>? debugLog,
            CancellationToken cancellationToken)
        {
            if (element == null)
            {
                debugLog?.Invoke("[CoreSvc.GetText] Element is null, returning empty string.");
                return string.Empty;
            }

            StringBuilder accumulated = new StringBuilder();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            void AppendUnique(string? candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate)) return;
                string trimmed = candidate!.Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                {
                    if (accumulated.Length > 0) accumulated.Append('\n');
                    accumulated.Append(trimmed);
                }
            }

            try
            {
                if (element.TryGetCurrentPattern(TextPattern.Pattern, out object textPatternObj))
                {
                    string? text = ((TextPattern)textPatternObj).DocumentRange?.GetText(-1);
                    AppendUnique(text);
                }
                else if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object valuePatternObj))
                {
                    string? value = ((ValuePattern)valuePatternObj).Current.Value;
                    AppendUnique(value);
                }
                else
                {
                    AppendUnique(element.Current.Name);
                }

                cancellationToken.ThrowIfCancellationRequested();
                debugLog?.Invoke("[CoreSvc.GetText] Querying descendant elements...");
                AutomationElementCollection children = element.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                debugLog?.Invoke($"[CoreSvc.GetText] Found {children.Count} descendants.");

                foreach (AutomationElement child in children)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (child.TryGetCurrentPattern(TextPattern.Pattern, out object childTextPatternObj))
                        {
                            string? text = ((TextPattern)childTextPatternObj).DocumentRange?.GetText(-1);
                            AppendUnique(text);
                        }
                        else if (child.TryGetCurrentPattern(ValuePattern.Pattern, out object childValuePatternObj))
                        {
                            string? value = ((ValuePattern)childValuePatternObj).Current.Value;
                            AppendUnique(value);
                        }
                        else
                        {
                            AppendUnique(child.Current.Name);
                        }
                    }
                    catch (ElementNotAvailableException)
                    {
                        // Do not touch child.Current.* here — element is already unavailable.
                        debugLog?.Invoke("[CoreSvc.GetText] Skipping element that became unavailable.");
                    }
                    catch (Exception ex)
                    {
                        debugLog?.Invoke($"[CoreSvc.GetText] Error processing child element: {ex.Message}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                debugLog?.Invoke($"[CoreSvc.GetText] Error reading window elements: {ex.Message}");
            }

            debugLog?.Invoke($"[CoreSvc.GetText] Extracted {seen.Count} unique text segments ({accumulated.Length} chars).");
            return accumulated.ToString();
        }

        public IReadOnlyList<WindowInfo> ListAvailableWindows(Action<string>? debugLog = null)
        {
            Action<string>? logger = debugLog ?? (_debugMode ? (Action<string>)Console.WriteLine : null);
            List<WindowInfo> result = new List<WindowInfo>();

            AutomationElementCollection windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
            foreach (AutomationElement window in windows)
            {
                try
                {
                    string title = window.Current.Name;
                    if (string.IsNullOrEmpty(title) || window.Current.IsOffscreen)
                        continue;

                    int processId = window.Current.ProcessId;
                    string processName = "N/A";
                    try
                    {
                        using Process process = Process.GetProcessById(processId);
                        processName = process.ProcessName;
                    }
                    catch (ArgumentException)
                    {
                        processName = "Process Exited";
                    }

                    result.Add(new WindowInfo(title, processName, processId));
                }
                catch (ElementNotAvailableException)
                {
                    continue;
                }
                catch (Exception ex)
                {
                    logger?.Invoke($"[CoreSvc] Error listing window: {ex.Message}");
                }
            }

            return result;
        }
#else
        public IReadOnlyList<WindowInfo> ListAvailableWindows(Action<string>? debugLog = null)
        {
            throw new PlatformNotSupportedException("Window enumeration is only supported on Windows (.NET Framework 4.8).");
        }
#endif
    }
}
