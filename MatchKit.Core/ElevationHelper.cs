using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
#if NETFRAMEWORK
using System.Security.Principal;
#endif
using System.Text;

namespace MatchKit.Core
{
    public static class ElevationHelper
    {
#if NETFRAMEWORK
        public static bool IsAdmin()
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
#endif

        /// <summary>
        /// Escapes and quotes arguments according to Windows CommandLineToArgvW rules.
        /// Preserves spaces, quotes, and regex backslashes when re-launching elevated.
        /// </summary>
        public static string QuoteWindowsArguments(IEnumerable<string> args)
        {
            if (args == null) return string.Empty;
            return string.Join(" ", args.Select(QuoteWindowsArgument));
        }

        public static string QuoteWindowsArgument(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length == 0) return "\"\"";

            bool needsQuotes = arg.Any(c => char.IsWhiteSpace(c) || c == '"');
            if (!needsQuotes) return arg;

            StringBuilder sb = new StringBuilder();
            sb.Append('"');

            int pendingBackslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    pendingBackslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', pendingBackslashes * 2 + 1);
                    sb.Append('"');
                    pendingBackslashes = 0;
                }
                else
                {
                    if (pendingBackslashes > 0)
                    {
                        sb.Append('\\', pendingBackslashes);
                        pendingBackslashes = 0;
                    }
                    sb.Append(c);
                }
            }

            if (pendingBackslashes > 0)
            {
                sb.Append('\\', pendingBackslashes * 2);
            }

            sb.Append('"');
            return sb.ToString();
        }

#if NETFRAMEWORK
        /// <summary>
        /// Checks if the application is in configuration mode and not running as admin.
        /// If so, attempts to elevate and exits the current process.
        /// </summary>
        public static void ElevateIfConfigAndNotAdmin(
            string[] args,
            bool includeSaveFlag = true,
            Action<string>? onError = null)
        {
            bool isConfigMode = args.Any(a =>
                a.Equals("--config", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("-c", StringComparison.OrdinalIgnoreCase) ||
                (includeSaveFlag && (a.Equals("--save", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.OrdinalIgnoreCase)))
            );

            if (!isConfigMode || IsAdmin()) return;

            Action<string> reportError = onError ?? (msg => Console.Error.WriteLine(msg));

            try
            {
                string? exePath = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrEmpty(exePath))
                {
                    reportError("Unable to locate the MatchKit executable for elevation.");
                    Environment.Exit(1);
                    return;
                }

                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = QuoteWindowsArguments(args)
                };
                Process.Start(startInfo);
                Environment.Exit(0);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
            {
                reportError("Administrator privileges are required for configuration. Elevation was cancelled by the user.");
                Environment.Exit(1);
            }
            catch (Exception ex)
            {
                reportError($"Unable to restart with administrator rights for configuration: {ex.Message}");
                Environment.Exit(1);
            }
        }
#endif
    }
}
