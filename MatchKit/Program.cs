using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MatchKit.Core;

namespace MatchKit
{
    internal class Program
    {
        private static Mutex? _configMutex;
        private const string ConfigMutexName = "Global\\MatchKitConsoleConfigMutex";

        public static async Task<int> Main(string[] args)
        {
            ElevationHelper.ElevateIfConfigAndNotAdmin(args, includeSaveFlag: true);

            Option<bool> configOption = new Option<bool>(
                aliases: new[] { "--config", "-c" },
                description: "Interactively set and save default settings to the registry.");

            Option<bool> saveOption = new Option<bool>(
                aliases: new[] { "--save", "-s" },
                description: "Save the provided operational arguments (window-identifier, regex-pattern, etc.) as default settings to the registry. Requires administrator privileges.");

            Option<string?> windowIdentifierOption = new Option<string?>(
                aliases: new[] { "--window-identifier", "--window", "-w" },
                description: "Process name (exact match) or main window title (regex match) of the target application.");

            Option<string?> regexPatternOption = new Option<string?>(
                aliases: new[] { "--regex-pattern", "--regex", "-r" },
                description: "Regular expression to search for within the window's controls.");

            Option<string?> urlTemplateOption = new Option<string?>(
                aliases: new[] { "--url-template", "--url", "-u" },
                description: "URL template with $1 placeholder for the found text (e.g., http://host/api?text=$1).");

            Option<bool> listWindowsOption = new Option<bool>(
                aliases: new[] { "--list-windows", "-l" },
                description: "Lists the titles and process IDs of available top-level windows.");

            Option<bool> debugOption = new Option<bool>(
                aliases: new[] { "--debug", "-d" },
                description: "Enable detailed debug logging.",
                getDefaultValue: () => false);

            Option<string?> jsonKeyOption = new Option<string?>(
                aliases: new[] { "--json-key", "-j" },
                description: "The key or dot-separated path of the value to extract from the JSON response (e.g., 'data.details.color').");

            Option<string?> hotkeyOption = new Option<string?>(
                aliases: new[] { "--hotkey", "-k" },
                description: "Hotkey to be saved for the tray application (e.g., Ctrl+D). Not used by the console app during normal operation.");

            Option<int> timeoutOption = new Option<int>(
                aliases: new[] { "--timeout", "-t" },
                description: "HTTP request timeout in seconds (default: 15).",
                getDefaultValue: () => (int)HttpUtilityService.DefaultTimeout.TotalSeconds);

            RootCommand rootCommand = new RootCommand("A tool to extract text from a window and apply a regex pattern.");
            rootCommand.AddOption(configOption);
            rootCommand.AddOption(saveOption);
            rootCommand.AddOption(windowIdentifierOption);
            rootCommand.AddOption(regexPatternOption);
            rootCommand.AddOption(urlTemplateOption);
            rootCommand.AddOption(listWindowsOption);
            rootCommand.AddOption(debugOption);
            rootCommand.AddOption(jsonKeyOption);
            rootCommand.AddOption(hotkeyOption);
            rootCommand.AddOption(timeoutOption);

            rootCommand.SetHandler(async (InvocationContext context) =>
            {
                bool showConfig = context.ParseResult.GetValueForOption(configOption);
                bool saveSettings = context.ParseResult.GetValueForOption(saveOption);
                string? windowIdentifier = context.ParseResult.GetValueForOption(windowIdentifierOption);
                string? regexPattern = context.ParseResult.GetValueForOption(regexPatternOption);
                string? urlTemplate = context.ParseResult.GetValueForOption(urlTemplateOption);
                bool listWindows = context.ParseResult.GetValueForOption(listWindowsOption);
                bool debugEnabled = context.ParseResult.GetValueForOption(debugOption);
                string? jsonKey = context.ParseResult.GetValueForOption(jsonKeyOption);
                string? hotkeyCliValue = context.ParseResult.GetValueForOption(hotkeyOption);
                int timeoutSeconds = context.ParseResult.GetValueForOption(timeoutOption);

                bool WasExplicitlyProvided(Option option) =>
                    context.ParseResult.FindResultFor(option) is { IsImplicit: false };

                if (saveSettings && showConfig)
                {
                    WriteError("Error: --save and --config options are mutually exclusive.");
                    context.ExitCode = 1;
                    return;
                }

                if (saveSettings)
                {
                    if (!ElevationHelper.IsAdmin())
                    {
                        WriteError("Error: Administrator privileges are required to save configuration with --save.");
                        context.ExitCode = 1;
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(windowIdentifier) || string.IsNullOrWhiteSpace(regexPattern))
                    {
                        WriteError("Error: --window-identifier (-w) and --regex-pattern (-r) are required when using --save.");
                        context.ExitCode = 1;
                        return;
                    }

                    if (!TryValidateConfigValues(regexPattern!, urlTemplate, hotkeyCliValue, out string? validationError, out string canonicalHotkey))
                    {
                        WriteError($"Error: {validationError}");
                        context.ExitCode = 1;
                        return;
                    }

                    ConfigData? currentConfig = ConfigurationService.LoadConfiguration();
                    string hotkeyToSave = !string.IsNullOrWhiteSpace(hotkeyCliValue)
                        ? canonicalHotkey
                        : (currentConfig?.Hotkey ?? "Ctrl+D");

                    ConfigData configToSave = new ConfigData
                    {
                        WindowIdentifier = windowIdentifier!.Trim(),
                        RegexPattern = regexPattern!,
                        UrlTemplate = urlTemplate?.Trim(),
                        JsonKey = jsonKey?.Trim(),
                        Hotkey = hotkeyToSave
                    };

                    try
                    {
                        ConfigurationService.SaveConfiguration(configToSave);
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine("Configuration saved successfully from command-line arguments to the registry.");
                        Console.ResetColor();
                    }
                    catch (Exception ex)
                    {
                        WriteError($"Error saving configuration: {ex.Message}");
                        context.ExitCode = 1;
                    }
                    return;
                }

                if (showConfig)
                {
                    if (!ElevationHelper.IsAdmin())
                    {
                        WriteError("Error: Administrator privileges are required to save configuration.");
                        context.ExitCode = 1;
                        return;
                    }

                    _configMutex = new Mutex(true, ConfigMutexName, out bool createdNew);
                    if (!createdNew)
                    {
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine("Another instance of MatchKit console configuration is already running.");
                        Console.ResetColor();
                        context.ExitCode = 1;
                        return;
                    }

                    Console.WriteLine("Interactive Configuration Mode (Administrator):");
                    Console.Write("Enter Window Identifier (Process name or window title regex): ");
                    string inputWindow = Console.ReadLine() ?? string.Empty;

                    Console.Write("Enter Regex Pattern: ");
                    string inputRegex = Console.ReadLine() ?? string.Empty;

                    Console.Write("Enter URL Template (optional, e.g., http://api/$1): ");
                    string inputUrl = Console.ReadLine() ?? string.Empty;

                    Console.Write("Enter JSON Key for response (optional, e.g., data.value): ");
                    string inputJsonKey = Console.ReadLine() ?? string.Empty;

                    string hotkeyPromptDefault = !string.IsNullOrWhiteSpace(hotkeyCliValue) ? hotkeyCliValue! : "Ctrl+D";
                    Console.Write($"Enter Hotkey for Tray App (e.g., Ctrl+D, optional, default: {hotkeyPromptDefault}): ");
                    string hotkeyInput = Console.ReadLine() ?? string.Empty;
                    string chosenHotkey = string.IsNullOrWhiteSpace(hotkeyInput) ? hotkeyPromptDefault : hotkeyInput;

                    if (string.IsNullOrWhiteSpace(inputWindow) || string.IsNullOrWhiteSpace(inputRegex))
                    {
                        WriteError("Error: Window Identifier and Regex Pattern are required.");
                        context.ExitCode = 1;
                        return;
                    }

                    if (!TryValidateConfigValues(inputRegex, inputUrl, chosenHotkey, out string? validationError, out string canonicalHotkey))
                    {
                        WriteError($"Error: {validationError}");
                        context.ExitCode = 1;
                        return;
                    }

                    ConfigData newConfig = new ConfigData
                    {
                        WindowIdentifier = inputWindow.Trim(),
                        RegexPattern = inputRegex,
                        UrlTemplate = inputUrl.Trim(),
                        JsonKey = inputJsonKey.Trim(),
                        Hotkey = canonicalHotkey
                    };

                    try
                    {
                        ConfigurationService.SaveConfiguration(newConfig);
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine("Configuration saved successfully to the registry.");
                        Console.ResetColor();
                    }
                    catch (Exception ex)
                    {
                        WriteError($"Error saving configuration: {ex.Message}");
                        context.ExitCode = 1;
                    }
                    return;
                }

                if (timeoutSeconds <= 0)
                {
                    WriteError("Error: --timeout (-t) must be a positive number of seconds.");
                    context.ExitCode = 1;
                    return;
                }

                bool operationalArgsProvided =
                    WasExplicitlyProvided(windowIdentifierOption) ||
                    WasExplicitlyProvided(regexPatternOption) ||
                    WasExplicitlyProvided(urlTemplateOption) ||
                    WasExplicitlyProvided(jsonKeyOption) ||
                    WasExplicitlyProvided(hotkeyOption);

                if (!operationalArgsProvided && !listWindows)
                {
                    if (debugEnabled) Console.WriteLine("[MatchKit] No command-line arguments. Attempting to load from registry...");
                    ConfigData? loadedConfig = ConfigurationService.LoadConfiguration();
                    if (loadedConfig != null)
                    {
                        if (debugEnabled) Console.WriteLine("[MatchKit] Configuration loaded from registry.");
                        windowIdentifier = loadedConfig.WindowIdentifier;
                        regexPattern = loadedConfig.RegexPattern;
                        urlTemplate = loadedConfig.UrlTemplate;
                        jsonKey = loadedConfig.JsonKey;
                    }
                    else
                    {
                        WriteError("Error: No configuration found in registry and no arguments provided.\nPlease run with --config to set defaults, provide command-line arguments, or use --list-windows.");
                        await rootCommand.InvokeAsync("--help");
                        context.ExitCode = 1;
                        return;
                    }
                }
                else if (operationalArgsProvided && debugEnabled)
                {
                    Console.WriteLine("[MatchKit] Command-line arguments provided, overriding registry settings.");
                }

                AutomationOrchestrator orchestrator = new AutomationOrchestrator(debugEnabled);

                if (listWindows)
                {
                    IReadOnlyList<WindowInfo> windows = orchestrator.ListAvailableWindows();
                    Console.WriteLine("Available Windows (Title - Process Name - Process ID):");
                    if (windows.Count == 0)
                    {
                        Console.WriteLine("  (no visible top-level windows found)");
                    }
                    else
                    {
                        foreach (WindowInfo w in windows)
                        {
                            Console.WriteLine($"Title: {w.Title} - Process: {w.ProcessName} (ID: {w.ProcessId})");
                        }
                    }
                    return;
                }

                if (string.IsNullOrWhiteSpace(windowIdentifier) || string.IsNullOrWhiteSpace(regexPattern))
                {
                    WriteError("Error: --window-identifier (-w) and --regex-pattern (-r) are required when --list-windows (-l) is not used and no registry config is found.");
                    await rootCommand.InvokeAsync("--help");
                    context.ExitCode = 1;
                    return;
                }

                AutomationOrchestrator.AutomationConfig autoConfig = new AutomationOrchestrator.AutomationConfig
                {
                    WindowIdentifier = windowIdentifier!,
                    RegexPattern = regexPattern!,
                    UrlTemplate = urlTemplate,
                    JsonKey = jsonKey,
                    DebugMode = debugEnabled,
                    RequestTimeout = TimeSpan.FromSeconds(timeoutSeconds)
                };

                AutomationOrchestrator.AutomationResult result = await orchestrator.ExecuteAsync(autoConfig);

                if (!result.Success)
                {
                    WriteError($"Error [{result.ErrorCode}] at {result.FailedStep}: {result.TechnicalDetail}");
                    context.ExitCode = 1;
                }
                else
                {
                    if (debugEnabled)
                    {
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine($"Operation completed successfully in {(int)result.Duration.TotalMilliseconds}ms:");
                        Console.ResetColor();
                        if (!string.IsNullOrEmpty(result.ExtractedText))
                        {
                            Console.WriteLine($"Extracted text: {result.ExtractedText}");
                        }
                        if (!string.IsNullOrEmpty(result.RawResponse) && result.RawResponse != result.Value)
                        {
                            Console.WriteLine($"Raw response length: {result.RawResponse!.Length} characters");
                        }
                    }
                    Console.WriteLine(result.Value);
                }
            });

            try
            {
                return await rootCommand.InvokeAsync(args);
            }
            finally
            {
                if (_configMutex != null)
                {
                    try { _configMutex.ReleaseMutex(); } catch (ApplicationException) { }
                    _configMutex.Dispose();
                    _configMutex = null;
                }
            }
        }

        private static bool TryValidateConfigValues(
            string regexPattern,
            string? urlTemplate,
            string? hotkey,
            out string? error,
            out string canonicalHotkey)
        {
            canonicalHotkey = "Ctrl+D";

            try
            {
                _ = new Regex(regexPattern, RegexOptions.Multiline | RegexOptions.IgnoreCase, TextAutomationService.DefaultRegexTimeout);
            }
            catch (ArgumentException ex)
            {
                error = $"Invalid regex pattern: {ex.Message}";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(urlTemplate))
            {
                string sampleUrl = urlTemplate!.Trim().Replace("$1", "test");
                if (!Uri.TryCreate(sampleUrl, UriKind.Absolute, out Uri? uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    error = "URL template must be an absolute http:// or https:// URL.";
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(hotkey))
            {
                if (!HotkeyParser.TryParse(hotkey!, out HotkeyBinding? parsed, out string? hotkeyError) || parsed == null)
                {
                    error = $"Invalid hotkey: {hotkeyError}";
                    return false;
                }
                canonicalHotkey = parsed.ToDisplayString();
            }

            error = null;
            return true;
        }

        private static void WriteError(string message)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine(message);
            Console.ResetColor();
        }
    }
}
