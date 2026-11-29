using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using MatchKit.Core;
using Microsoft.Win32.SafeHandles;

namespace MatchKit.Tray
{
    static class Program
    {
        private static Mutex? _configMutex;
        private const string ConfigMutexName = "Global\\MatchKitTrayConfigMutex";
        public const string TrayAppMutexPrefix = "Global\\MatchKitTrayAppMutex_";

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        private const uint GENERIC_WRITE = 0x40000000;
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint OPEN_EXISTING = 0x00000003;

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            ElevationHelper.ElevateIfConfigAndNotAdmin(
                args,
                includeSaveFlag: false,
                onError: msg => MessageBox.Show(msg, "MatchKit Elevation Error", MessageBoxButtons.OK, MessageBoxIcon.Error));

            Option<bool> configOption = new Option<bool>(
                aliases: new[] { "--config", "-c" },
                description: "Show the configuration panel to set and save default settings to the registry.");

            Option<string?> windowIdentifierOption = new Option<string?>(
                aliases: new[] { "--window", "-w" },
                description: "Process name or window title regex of the target application.");

            Option<string?> regexPatternOption = new Option<string?>(
                aliases: new[] { "--regex", "-r" },
                description: "Regular expression to search for within the window's controls.");

            Option<string?> urlTemplateOption = new Option<string?>(
                aliases: new[] { "--url", "-u" },
                description: "URL template with $1 placeholder for the found text (e.g., http://api/endpoint/$1).");

            Option<string?> jsonKeyOption = new Option<string?>(
                aliases: new[] { "--json-key", "-j" },
                description: "The key or dot-separated path of the value to extract from the JSON response.");

            Option<string> hotkeyOption = new Option<string>(
                aliases: new[] { "--hotkey", "-k" },
                description: "Hotkey combination (e.g., 'Ctrl+R', 'Alt+F1', 'Win+Shift+D').",
                getDefaultValue: () => "Ctrl+D");

            Option<int> timeoutOption = new Option<int>(
                aliases: new[] { "--timeout", "-t" },
                description: "HTTP request timeout in seconds (default: 15).",
                getDefaultValue: () => (int)HttpUtilityService.DefaultTimeout.TotalSeconds);

            Option<bool> debugOption = new Option<bool>(
                aliases: new[] { "--debug", "-d" },
                description: "Enable detailed debug console logging.",
                getDefaultValue: () => false);

            RootCommand rootCommand = new RootCommand("MatchKit.Tray - A system tray application for hotkey-triggered text extraction and automation.");
            rootCommand.AddOption(configOption);
            rootCommand.AddOption(windowIdentifierOption);
            rootCommand.AddOption(regexPatternOption);
            rootCommand.AddOption(urlTemplateOption);
            rootCommand.AddOption(jsonKeyOption);
            rootCommand.AddOption(hotkeyOption);
            rootCommand.AddOption(timeoutOption);
            rootCommand.AddOption(debugOption);

            rootCommand.SetHandler((InvocationContext context) =>
            {
                bool showConfig = context.ParseResult.GetValueForOption(configOption);
                string? windowIdentifier = context.ParseResult.GetValueForOption(windowIdentifierOption);
                string? regexPattern = context.ParseResult.GetValueForOption(regexPatternOption);
                string? urlTemplate = context.ParseResult.GetValueForOption(urlTemplateOption);
                string? jsonKey = context.ParseResult.GetValueForOption(jsonKeyOption);
                string hotkeyString = context.ParseResult.GetValueForOption(hotkeyOption) ?? "Ctrl+D";
                int timeoutSeconds = context.ParseResult.GetValueForOption(timeoutOption);
                bool debugMode = context.ParseResult.GetValueForOption(debugOption);

                bool WasExplicitlyProvided(Option option) =>
                    context.ParseResult.FindResultFor(option) is { IsImplicit: false };

                if (showConfig)
                {
                    if (!ElevationHelper.IsAdmin())
                    {
                        MessageBox.Show(
                            "Administrator privileges are required for configuration. Please re-run with --config as an administrator.",
                            "MatchKit Configuration Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        context.ExitCode = 1;
                        return;
                    }

                    _configMutex = new Mutex(true, ConfigMutexName, out bool createdNewConfigMutex);
                    if (!createdNewConfigMutex)
                    {
                        _configMutex.Dispose();
                        _configMutex = null;
                        MessageBox.Show(
                            "Another instance of MatchKit Tray configuration is already running. Please close it and try again.",
                            "Configuration Active",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        context.ExitCode = 1;
                        return;
                    }

                    try
                    {
                        if (debugMode)
                        {
                            AllocateDebugConsole();
                        }

                        DialogResult formResult;
                        using (ConfigurationForm form = new ConfigurationForm())
                        {
                            formResult = form.ShowDialog();
                        }

                        if (formResult == DialogResult.OK)
                        {
                            DialogResult killResult = MessageBox.Show(
                                "Configuration saved. Do you want to close any existing MatchKit.Tray instances so they can be restarted with the new settings?",
                                "Restart Instances?",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question);

                            if (killResult == DialogResult.Yes)
                            {
                                KillOtherMatchKitTrayInstances();
                            }
                        }
                    }
                    finally
                    {
                        _configMutex.ReleaseMutex();
                        _configMutex.Dispose();
                        _configMutex = null;
                    }

                    return;
                }

                if (timeoutSeconds <= 0)
                {
                    ShowStartupError("Timeout must be a positive number of seconds.", debugMode);
                    context.ExitCode = 1;
                    return;
                }

                bool operationalArgsProvided =
                    WasExplicitlyProvided(windowIdentifierOption) ||
                    WasExplicitlyProvided(regexPatternOption) ||
                    WasExplicitlyProvided(urlTemplateOption) ||
                    WasExplicitlyProvided(jsonKeyOption) ||
                    WasExplicitlyProvided(hotkeyOption);

                if (debugMode) AllocateDebugConsole();

                if (!operationalArgsProvided)
                {
                    if (debugMode) Console.WriteLine("No command-line arguments provided. Attempting to load from registry...");
                    ConfigData? loadedConfig = ConfigurationService.LoadConfiguration();
                    if (loadedConfig != null)
                    {
                        if (debugMode) Console.WriteLine("Configuration loaded from registry.");
                        windowIdentifier = loadedConfig.WindowIdentifier;
                        regexPattern = loadedConfig.RegexPattern;
                        urlTemplate = loadedConfig.UrlTemplate;
                        jsonKey = loadedConfig.JsonKey;
                        hotkeyString = string.IsNullOrWhiteSpace(loadedConfig.Hotkey) ? "Ctrl+D" : loadedConfig.Hotkey;
                    }
                    else
                    {
                        ShowStartupError(
                            "Failed to load configuration from registry and no arguments provided.\nPlease run with --config to set defaults or provide arguments directly.",
                            debugMode);
                        context.ExitCode = 1;
                        return;
                    }
                }
                else if (debugMode)
                {
                    Console.WriteLine("Command-line arguments provided, overriding registry settings.");
                }

                if (string.IsNullOrWhiteSpace(windowIdentifier) ||
                    string.IsNullOrWhiteSpace(regexPattern) ||
                    string.IsNullOrWhiteSpace(hotkeyString))
                {
                    ShowStartupError(
                        "Window identifier, regex pattern, and hotkey are required.\nPlease provide them as command-line arguments or run with --config to set defaults.",
                        debugMode);
                    context.ExitCode = 1;
                    return;
                }

                try
                {
                    HotkeyBinding hotkey = HotkeyParser.Parse(hotkeyString);
                    using TrayApplicationContext appContext = new TrayApplicationContext(
                        windowIdentifier!,
                        regexPattern!,
                        urlTemplate,
                        jsonKey,
                        hotkey,
                        debugMode,
                        TimeSpan.FromSeconds(timeoutSeconds));

                    Application.Run(appContext);
                }
                catch (ArgumentException ex)
                {
                    ShowStartupError($"Invalid configuration: {ex.Message}", debugMode);
                    context.ExitCode = 1;
                }
                catch (InvalidOperationException)
                {
                    // Already reported to the user by TrayApplicationContext (e.g. duplicate instance or hotkey conflict).
                    context.ExitCode = 1;
                }
                catch (Exception ex)
                {
                    ShowStartupError($"Failed to start MatchKit.Tray: {ex.Message}", debugMode);
                    context.ExitCode = 1;
                }
            });

            return rootCommand.InvokeAsync(args).GetAwaiter().GetResult();
        }

        private static void ShowStartupError(string message, bool debugMode)
        {
            if (debugMode)
            {
                Console.Error.WriteLine(message);
            }
            MessageBox.Show(message, "MatchKit Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static void KillOtherMatchKitTrayInstances()
        {
            using Process currentProcess = Process.GetCurrentProcess();
            Process[] processes = Process.GetProcessesByName(currentProcess.ProcessName);
            try
            {
                foreach (Process process in processes)
                {
                    if (process.Id == currentProcess.Id) continue;
                    try
                    {
                        if (process.MainWindowHandle != IntPtr.Zero) continue;
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"Failed to close process {process.Id}: {ex.Message}");
                    }
                }
            }
            finally
            {
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }
        }

        private static void AllocateDebugConsole()
        {
            if (AllocConsole())
            {
                try
                {
                    SafeFileHandle stdOutHandle = CreateFileW("CONOUT$", GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (!stdOutHandle.IsInvalid)
                    {
                        StreamWriter writer = new StreamWriter(new FileStream(stdOutHandle, FileAccess.Write)) { AutoFlush = true };
                        Console.SetOut(writer);
                    }

                    SafeFileHandle stdErrHandle = CreateFileW("CONOUT$", GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (!stdErrHandle.IsInvalid)
                    {
                        StreamWriter errorWriter = new StreamWriter(new FileStream(stdErrHandle, FileAccess.Write)) { AutoFlush = true };
                        Console.SetError(errorWriter);
                    }

                    SafeFileHandle stdInHandle = CreateFileW("CONIN$", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (!stdInHandle.IsInvalid)
                    {
                        StreamReader reader = new StreamReader(new FileStream(stdInHandle, FileAccess.Read));
                        Console.SetIn(reader);
                    }
                    Console.WriteLine("Debug console allocated and I/O redirected.");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Failed to redirect console I/O: {ex.Message}");
                }
            }
            else
            {
                Console.Error.WriteLine($"Failed to allocate debug console (Win32 error {Marshal.GetLastWin32Error()}).");
            }
        }
    }
}
