#if NETFRAMEWORK
using Microsoft.Win32;
#endif
using System;

namespace MatchKit.Core
{
    public class ConfigData
    {
        public string WindowIdentifier { get; set; } = string.Empty;
        public string RegexPattern { get; set; } = string.Empty;
        public string? UrlTemplate { get; set; }
        public string? JsonKey { get; set; }
        public string Hotkey { get; set; } = "Ctrl+D";
    }

#if NETFRAMEWORK
    public static class ConfigurationService
    {
        private const string RegistryPath = "SOFTWARE\\MatchKit";

        public static void SaveConfiguration(ConfigData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            try
            {
                // Explicitly use the 32-bit view of HKLM (Wow6432Node on 64-bit Windows) for backwards compatibility with existing installs.
                using RegistryKey hklmBase = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
                using RegistryKey? key = hklmBase.CreateSubKey(RegistryPath);

                if (key != null)
                {
                    key.SetValue("WindowIdentifier", data.WindowIdentifier ?? string.Empty);
                    key.SetValue("RegexPattern", data.RegexPattern ?? string.Empty);
                    key.SetValue("UrlTemplate", data.UrlTemplate ?? string.Empty);
                    key.SetValue("JsonKey", data.JsonKey ?? string.Empty);
                    key.SetValue("Hotkey", string.IsNullOrWhiteSpace(data.Hotkey) ? "Ctrl+D" : data.Hotkey);
                }
                else
                {
                    throw new InvalidOperationException("Failed to create or open registry key under HKLM (32-bit view). Administrator privileges are required.");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error saving configuration: {ex.Message}");
                throw;
            }
        }

        public static ConfigData? LoadConfiguration()
        {
            try
            {
                using RegistryKey hklmBase = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
                using RegistryKey? key = hklmBase.OpenSubKey(RegistryPath, writable: false);
                if (key != null)
                {
                    return new ConfigData
                    {
                        WindowIdentifier = key.GetValue("WindowIdentifier") as string ?? string.Empty,
                        RegexPattern = key.GetValue("RegexPattern") as string ?? string.Empty,
                        UrlTemplate = key.GetValue("UrlTemplate") as string,
                        JsonKey = key.GetValue("JsonKey") as string,
                        Hotkey = key.GetValue("Hotkey") as string ?? "Ctrl+D"
                    };
                }
            }
            catch (System.Security.SecurityException secEx)
            {
                Console.Error.WriteLine($"Security error loading configuration from HKLM (32-bit view): {secEx.Message}.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error loading configuration from HKLM (32-bit view): {ex.Message}");
            }
            return null;
        }
    }
#endif
}
