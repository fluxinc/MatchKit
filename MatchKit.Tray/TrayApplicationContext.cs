using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MatchKit.Core;

namespace MatchKit.Tray
{
    public class TrayApplicationContext : ApplicationContext
    {
        private const int ErrorHotkeyAlreadyRegistered = 1409;
        private const int MaxNotifyIconTextLength = 63;

        private readonly AutomationOrchestrator _orchestrator;
        private readonly AutomationOrchestrator.AutomationConfig _config;
        private readonly HotkeyBinding _hotkeyBinding;
        private readonly DiagnosticLog _diagnostics = new DiagnosticLog(50);
        private readonly CancellationTokenSource _shutdownCts = new CancellationTokenSource();
        private readonly string _idleTooltip;

        private NotifyIcon? _trayIcon;
        private ContextMenuStrip? _contextMenu;
        private Icon? _trayIconGraphic;
        private GlobalHotkeyWindow? _hotkeyWindow;
        private Mutex? _hotkeyMutex;
        private string _hotkeyMutexName = string.Empty;
        private int _isExecuting;
        private bool _lastBalloonWasError;
        private bool _disposed;

        public TrayApplicationContext(
            string windowIdentifier,
            string regexPattern,
            string? urlTemplate,
            string? jsonKey,
            HotkeyBinding hotkeyBinding,
            bool debugMode,
            TimeSpan? requestTimeout = null)
        {
            _hotkeyBinding = hotkeyBinding ?? throw new ArgumentNullException(nameof(hotkeyBinding));
            string canonicalHotkey = _hotkeyBinding.ToDisplayString();
            _idleTooltip = TruncateTooltip($"MatchKit - Press {canonicalHotkey}");

            _hotkeyMutexName = Program.TrayAppMutexPrefix + SanitizeMutexSegment(canonicalHotkey);
            bool createdNewMutex;

            try
            {
                _hotkeyMutex = new Mutex(true, _hotkeyMutexName, out createdNewMutex);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to initialize single-instance lock for hotkey '{canonicalHotkey}'.\n\nError: {ex.Message}",
                    "MatchKit Startup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                throw;
            }

            if (!createdNewMutex)
            {
                _hotkeyMutex.Dispose();
                _hotkeyMutex = null;
                MessageBox.Show(
                    $"An instance of MatchKit.Tray with the hotkey '{canonicalHotkey}' is already running.\nOnly one instance per hotkey is allowed.",
                    "MatchKit Already Running",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                throw new InvalidOperationException($"Another instance for hotkey '{canonicalHotkey}' is already running.");
            }

            _config = new AutomationOrchestrator.AutomationConfig
            {
                WindowIdentifier = windowIdentifier,
                RegexPattern = regexPattern,
                UrlTemplate = urlTemplate,
                JsonKey = jsonKey,
                DebugMode = debugMode,
                RequestTimeout = requestTimeout ?? HttpUtilityService.DefaultTimeout
            };

            _orchestrator = new AutomationOrchestrator(debugMode, debugLog: LogDebug);

            try
            {
                InitializeTrayIcon();

                _hotkeyWindow = new GlobalHotkeyWindow(OnHotkeyPressed);
                if (!_hotkeyWindow.TryRegister(_hotkeyBinding, out int win32Error))
                {
                    string reason = win32Error == ErrorHotkeyAlreadyRegistered
                        ? $"The hotkey '{canonicalHotkey}' is already registered by another application."
                        : $"Windows could not register hotkey '{canonicalHotkey}' (Win32 error {win32Error}).";

                    Dispose();
                    MessageBox.Show(
                        $"{reason}\n\nRun MatchKit.Tray with --config to choose a different hotkey.",
                        "MatchKit Hotkey Registration Failed",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    throw new InvalidOperationException(reason);
                }
            }
            catch
            {
                Dispose();
                throw;
            }

            LogDebug($"[TrayApplicationContext] Started with hotkey {canonicalHotkey}.");
        }

        private void InitializeTrayIcon()
        {
            _trayIconGraphic = AppIconLoader.LoadTrayIcon();
            _contextMenu = new ContextMenuStrip();
            _contextMenu.Items.Add("Show Configuration", null, ShowConfiguration);
            _contextMenu.Items.Add("Test Automation", null, OnTestAutomationClicked);
            _contextMenu.Items.Add("View Diagnostics / Last Error...", null, ShowDiagnostics);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add("Exit", null, Exit);

            _trayIcon = new NotifyIcon
            {
                Icon = _trayIconGraphic,
                Visible = true,
                Text = _idleTooltip,
                ContextMenuStrip = _contextMenu
            };

            _trayIcon.DoubleClick += ShowConfiguration;
            _trayIcon.BalloonTipClicked += OnBalloonTipClicked;
        }

        private async void OnHotkeyPressed()
        {
            await ExecuteAutomationAsync(triggeredByHotkey: true);
        }

        private async void OnTestAutomationClicked(object? sender, EventArgs e)
        {
            await ExecuteAutomationAsync(triggeredByHotkey: false);
        }

        private void OnBalloonTipClicked(object? sender, EventArgs e)
        {
            if (_lastBalloonWasError)
            {
                ShowDiagnostics(sender, e);
            }
        }

        private void ShowConfiguration(object? sender, EventArgs e)
        {
            MessageBox.Show(
                BuildConfigurationSummary(),
                "MatchKit Configuration",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void ShowDiagnostics(object? sender, EventArgs e)
        {
            string report = _diagnostics.FormatReport(BuildConfigurationSummary());
            using DiagnosticsForm dialog = new DiagnosticsForm(report);
            dialog.ShowDialog();
        }

        private string BuildConfigurationSummary()
        {
            TimeSpan timeout = _config.RequestTimeout ?? HttpUtilityService.DefaultTimeout;
            return $"MatchKit.Tray Configuration:\n" +
                   $"  Window: {_config.WindowIdentifier}\n" +
                   $"  Regex: {_config.RegexPattern}\n" +
                   $"  URL Template: {(string.IsNullOrWhiteSpace(_config.UrlTemplate) ? "(none)" : _config.UrlTemplate)}\n" +
                   $"  JSON Key: {(string.IsNullOrWhiteSpace(_config.JsonKey) ? "(none)" : _config.JsonKey)}\n" +
                   $"  Hotkey: {_hotkeyBinding.ToDisplayString()}\n" +
                   $"  Timeout: {timeout.TotalSeconds:0.#}s\n" +
                   $"  Debug Mode: {(_config.DebugMode ? "Enabled" : "Disabled")}";
        }

        private async Task ExecuteAutomationAsync(bool triggeredByHotkey)
        {
            if (_disposed) return;

            if (Interlocked.CompareExchange(ref _isExecuting, 1, 0) != 0)
            {
                LogDebug("[ExecuteAutomation] Ignored duplicate trigger while a request is already in flight.");
                ShowBalloonTip(
                    "MatchKit is busy",
                    "A request is already in progress. Please wait for it to finish.",
                    ToolTipIcon.Info,
                    isError: false);
                return;
            }

            try
            {
                SetTooltip("MatchKit - Working...");

                AutomationOrchestrator.AutomationResult result = await _orchestrator
                    .ExecuteAsync(_config, _shutdownCts.Token, LogDebug);

                if (_disposed || _shutdownCts.IsCancellationRequested)
                {
                    return;
                }

                if (!result.Success)
                {
                    _diagnostics.Record(result.ToDiagnosticEntry());
                    LogDebug($"[ExecuteAutomation] Failed [{result.ErrorCode}] at {result.FailedStep}: {result.TechnicalDetail}");

                    string userMessage = result.UserMessage ?? UserFriendlyErrors.GetMessage(result.ErrorCode);
                    ShowBalloonTip(
                        "Unable to complete operation",
                        $"{userMessage} (Click for diagnostics)",
                        ToolTipIcon.Error,
                        isError: true);
                    return;
                }

                string valueToPaste = result.Value ?? string.Empty;
                if (string.IsNullOrEmpty(valueToPaste))
                {
                    DiagnosticEntry emptyEntry = new DiagnosticEntry(
                        DateTime.UtcNow,
                        false,
                        AutomationStep.ClipboardPaste,
                        AutomationErrorCode.EmptyResult,
                        UserFriendlyErrors.GetMessage(AutomationErrorCode.EmptyResult),
                        "Result value was empty before clipboard paste.",
                        result.Duration);
                    _diagnostics.Record(emptyEntry);
                    ShowBalloonTip("Unable to complete operation", emptyEntry.UserMessage, ToolTipIcon.Error, isError: true);
                    return;
                }

                if (triggeredByHotkey)
                {
                    await GlobalHotkeyWindow.WaitForModifiersReleasedAsync(
                        _hotkeyBinding,
                        TimeSpan.FromMilliseconds(400),
                        _shutdownCts.Token);
                }

                try
                {
                    Clipboard.SetDataObject(valueToPaste, copy: true, retryTimes: 5, retryDelay: 40);
                }
                catch (ExternalException ex)
                {
                    DiagnosticEntry clipEntry = new DiagnosticEntry(
                        DateTime.UtcNow,
                        false,
                        AutomationStep.ClipboardPaste,
                        AutomationErrorCode.ClipboardError,
                        UserFriendlyErrors.GetMessage(AutomationErrorCode.ClipboardError),
                        $"Clipboard.SetText failed ({ex.GetType().Name}, HResult=0x{ex.HResult:X8}).",
                        result.Duration);
                    _diagnostics.Record(clipEntry);
                    LogDebug($"[ExecuteAutomation] {clipEntry.TechnicalDetail}");
                    ShowBalloonTip("Clipboard busy", clipEntry.UserMessage, ToolTipIcon.Error, isError: true);
                    return;
                }

                await Task.Delay(50, _shutdownCts.Token);

                if (_disposed || _shutdownCts.IsCancellationRequested)
                {
                    return;
                }

                SendKeys.SendWait("^v");

                _diagnostics.Record(result.ToDiagnosticEntry());
                ShowBalloonTip("Success", "Information pasted successfully.", ToolTipIcon.Info, isError: false);
            }
            catch (OperationCanceledException)
            {
                LogDebug("[ExecuteAutomation] Operation cancelled during shutdown.");
            }
            catch (Exception ex)
            {
                DiagnosticEntry entry = new DiagnosticEntry(
                    DateTime.UtcNow,
                    false,
                    AutomationStep.ClipboardPaste,
                    AutomationErrorCode.UnexpectedError,
                    UserFriendlyErrors.GetMessage(AutomationErrorCode.UnexpectedError),
                    $"Unexpected UI/paste error ({ex.GetType().Name}): {ex.Message}",
                    TimeSpan.Zero);
                _diagnostics.Record(entry);
                LogDebug($"[ExecuteAutomation] Unhandled exception: {ex}");

                if (_config.DebugMode)
                {
                    MessageBox.Show(
                        $"Error: {ex.Message}\n\n{entry.FormatLine()}",
                        "MatchKit.Tray Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                else
                {
                    ShowBalloonTip(
                        "Error",
                        "An unexpected error occurred. Click for diagnostics.",
                        ToolTipIcon.Error,
                        isError: true);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _isExecuting, 0);
                if (!_disposed)
                {
                    SetTooltip(_idleTooltip);
                }
            }
        }

        private void ShowBalloonTip(string title, string text, ToolTipIcon icon, bool isError)
        {
            if (_disposed || _trayIcon == null) return;
            _lastBalloonWasError = isError;
            _trayIcon.ShowBalloonTip(4000, title, text, icon);
        }

        private void SetTooltip(string text)
        {
            if (_disposed || _trayIcon == null) return;
            _trayIcon.Text = TruncateTooltip(text);
        }

        private static string TruncateTooltip(string text)
        {
            if (string.IsNullOrEmpty(text)) return "MatchKit";
            return text.Length <= MaxNotifyIconTextLength
                ? text
                : text.Substring(0, MaxNotifyIconTextLength - 3) + "...";
        }

        private static string SanitizeMutexSegment(string hotkey)
        {
            char[] chars = hotkey.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_')
                {
                    chars[i] = '_';
                }
            }
            return new string(chars);
        }

        private void Exit(object? sender, EventArgs e)
        {
            if (!_shutdownCts.IsCancellationRequested)
            {
                _shutdownCts.Cancel();
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
            }

            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;

                if (!_shutdownCts.IsCancellationRequested)
                {
                    _shutdownCts.Cancel();
                }

                _hotkeyWindow?.Dispose();
                _hotkeyWindow = null;

                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }

                _contextMenu?.Dispose();
                _contextMenu = null;

                _trayIconGraphic?.Dispose();
                _trayIconGraphic = null;

                if (_hotkeyMutex != null)
                {
                    try
                    {
                        _hotkeyMutex.ReleaseMutex();
                    }
                    catch (ApplicationException ex)
                    {
                        LogDebug($"[TrayApplicationContext] Mutex release warning for '{_hotkeyMutexName}': {ex.Message}");
                    }
                    _hotkeyMutex.Dispose();
                    _hotkeyMutex = null;
                }

                _shutdownCts.Dispose();
            }

            base.Dispose(disposing);
        }

        private void LogDebug(string message)
        {
            if (_config.DebugMode)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
            }
        }
    }
}
