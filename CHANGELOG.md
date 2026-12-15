# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [v1.1.0] - 2026-11-29

### Added
- Multi-resolution MatchKit application and system tray icon (`assets/matchkit.ico`) embedded in `MatchKit.Tray.exe`, `MatchKit.exe`, forms, and the Inno Setup installer.
- Typed error codes (`AutomationErrorCode`), step tracking (`AutomationStep`), and a bounded, thread-safe in-memory diagnostics log (`DiagnosticLog`) accessible via **View Diagnostics / Last Error...** in the tray menu (and by clicking error notifications). Diagnostics exclude extracted window text, window titles, substituted URL values, and HTTP response bodies.
- `--timeout` (`-t`) option on both `MatchKit` and `MatchKit.Tray` (default 15 seconds).
- Unit test project (`MatchKit.Tests`) and Windows GitHub Actions CI/release workflows (`.github/workflows/ci.yml`, `.github/workflows/release.yml`).
- Windows Integrated Authentication (`UseDefaultCredentials = true`) for `MatchKit.Core.HttpUtilityService` API calls.

### Changed
- Migrated all projects to SDK-style `.csproj` files targeting `.NET Framework 4.8` (`net48`, Windows 7 SP1 through Windows 11) and matching the Inno Setup `.NET Framework 4.8` prerequisite check.
- Updated `Newtonsoft.Json` to `13.0.3` and removed unused `Interop.UIAutomationClient` NuGet reference.
- Reused a shared `HttpClient` with per-request timeouts and 60-second `ServicePoint.ConnectionLeaseTimeout`, keeping all UI Automation work on an MTA worker thread and dispatching tray automation cleanly on the WinForms UI thread with a single-flight concurrency guard.
- Waits briefly for hotkey modifier keys to be released before sending `Ctrl+V`, and uses `MOD_NOREPEAT` with a message-only `NativeWindow` for global hotkey registration.
- Switched JSON parsing from `JObject.Parse` to `JToken.Parse` to support root JSON arrays.
- Replaced quadratic string concatenation in UI tree text extraction with `StringBuilder` + `HashSet<string>` and added a 2-second regex match timeout.
- Replaced third-party `idp.iss` dependency in `installer/MatchKitSetup.iss` with Inno Setup 6's built-in `CreateDownloadPage` so the installer compiles cleanly locally and in GitHub Actions.

### Fixed
- Fixed `MatchKit.Tray` error mapping where missing-window errors did not match `"Could not find window"` and `--debug` discarded error details.
- Fixed `MatchKit --list-windows` producing no output unless `--debug` was also passed.
- Fixed `Win+...` hotkeys corrupting key codes in `HotkeyParser`, OEM key round-tripping, and missing `MOD_WIN` / failure checks in `RegisterHotKey`.
- Fixed `ConfigurationForm` prompting to restart instances when clicking Cancel, and added regex/URL/hotkey validation before saving.
- Fixed silent startup failures in `MatchKit.Tray`, `Clipboard.SetText` crashes on empty values, `Process` handle leaks, `ValuePattern` null dereferences, debug-mode secondary exceptions inside `ElementNotAvailableException` handlers, and Windows command-line argument quoting during UAC elevation.
- Updated `installer/MatchKitSetup.iss` for `net48` output paths, bundled `MatchKit.exe.config`, and fixed startup registry value quoting.
- Fixed the broken Mermaid workflow diagram and updated documentation in `README.md` and `installer/input/README.txt`.

## [v1.0.1] - 2025-05-30

### Changed

- Console output across the application (both `MatchKit.exe` and `MatchKit.Tray.exe` debug console) is now conditional on the debug flag (`-d` or `--debug`). Standard operation for `MatchKit.exe` will only output the final extracted value, unless in debug mode.
- Error messages, interactive configuration prompts, and help output remain unconditional.

### Removed

- Numerous unnecessary code comments left by previous automated tooling, improving code readability.

## [v1.0.0] - 2025-05-29

### Added

- **Application-Driven Configuration**:
  - `MatchKit.Core.ConfigurationService` to manage settings in the Windows Registry (`HKEY_LOCAL_MACHINE` via `RegistryView.Registry32`).
  - `--config` command-line flag for `MatchKit.exe` (console) to interactively set and save registry defaults via CLI prompts.
  - `--config` command-line flag for `MatchKit.Tray.exe` to launch a GUI form (`ConfigurationForm.cs`) for managing registry defaults.
  - `--save` command-line flag for `MatchKit.exe` (console) to silently save provided operational arguments (window, regex, URL, JSON key, hotkey) to the registry.

### Changed

- **Configuration Storage**: Moved from command-line only or installer-wizard based configuration to persistent registry-based storage for `MatchKit.Tray.exe` and `MatchKit.exe`.
- **Installer `installer/MatchKitSetup.iss` (Generic "MatchKit" version)**:
  - Removed Inno Setup wizard pages for argument collection.
  - Now runs `MatchKit.Tray.exe --config` post-installation for user setup.
  - Desktop shortcut and HKLM startup entry for `MatchKit.Tray.exe` launch without arguments, relying on registry configuration.
  - No Start Menu shortcuts are created (`DisableProgramGroupPage=yes`).
  - "All Users" desktop shortcut (`{commondesktop}`) created for `MatchKit.Tray.exe` (launches without arguments).
  - Installer now requires admin privileges.
- **Application Behavior**:
  - `MatchKit.Tray.exe` and `MatchKit.exe` now load their primary operational settings from the registry if no overriding command-line arguments are provided.
  - Clarified that `MatchKit.Tray.exe` does not handle the `--save` parameter; this is handled by `MatchKit.exe`.

### Removed

- Inno Setup wizard pages for argument collection from `installer/MatchKitSetup.iss`.
- Start Menu shortcut creation from the installer.

### Fixed

- (Implicitly) Previous installer flows that relied on wizard-based argument collection.
- Addressed potential inconsistencies in how application defaults were managed by centralizing to registry via `--config` and `--save` (for `MatchKit.exe`).
