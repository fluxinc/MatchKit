using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MatchKit.Core;

namespace MatchKit.Tray
{
    /// <summary>
    /// Message-only NativeWindow that registers a system-wide hotkey without creating a visible Form.
    /// Dispatches WM_HOTKEY callbacks directly on the WinForms UI thread.
    /// </summary>
    internal sealed class GlobalHotkeyWindow : NativeWindow, IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModNoRepeat = 0x4000;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12; // Alt
        private const int VkLWin = 0x5B;
        private const int VkRWin = 0x5C;
        private static readonly IntPtr HwndMessage = new IntPtr(-3);

        private static int _nextHotkeyId = 1000;

        private readonly Action _onHotkeyPressed;
        private readonly int _hotkeyId;
        private bool _isRegistered;
        private bool _disposed;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        public GlobalHotkeyWindow(Action onHotkeyPressed)
        {
            _onHotkeyPressed = onHotkeyPressed ?? throw new ArgumentNullException(nameof(onHotkeyPressed));
            _hotkeyId = Interlocked.Increment(ref _nextHotkeyId);

            CreateParams cp = new CreateParams
            {
                Caption = "MatchKitHotkeyListener",
                Parent = HwndMessage
            };
            CreateHandle(cp);
        }

        public bool TryRegister(HotkeyBinding binding, out int win32Error)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (_disposed) throw new ObjectDisposedException(nameof(GlobalHotkeyWindow));

            if (_isRegistered)
            {
                UnregisterHotKey(Handle, _hotkeyId);
                _isRegistered = false;
            }

            uint modifiers = (uint)binding.Modifiers | ModNoRepeat;
            if (RegisterHotKey(Handle, _hotkeyId, modifiers, (uint)binding.VirtualKey))
            {
                _isRegistered = true;
                win32Error = 0;
                return true;
            }

            win32Error = Marshal.GetLastWin32Error();
            return false;
        }

        /// <summary>
        /// Waits briefly for hotkey modifier keys (Ctrl/Alt/Shift/Win) to be released so SendKeys("^v")
        /// does not collide with keys the user is still holding down from WM_HOTKEY key-down.
        /// </summary>
        public static async Task WaitForModifiersReleasedAsync(
            HotkeyBinding binding,
            TimeSpan maxWait,
            CancellationToken cancellationToken)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.Elapsed < maxWait)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!AreBindingKeysPressed(binding))
                {
                    return;
                }
                await Task.Delay(15, cancellationToken).ConfigureAwait(true);
            }
        }

        private static bool AreBindingKeysPressed(HotkeyBinding binding)
        {
            if (IsKeyDown(binding.VirtualKey)) return true;
            if ((binding.Modifiers & HotkeyModifiers.Alt) != 0 && IsKeyDown(VkMenu)) return true;
            if ((binding.Modifiers & HotkeyModifiers.Shift) != 0 && IsKeyDown(VkShift)) return true;
            if ((binding.Modifiers & HotkeyModifiers.Win) != 0 && (IsKeyDown(VkLWin) || IsKeyDown(VkRWin))) return true;
            if ((binding.Modifiers & HotkeyModifiers.Control) != 0 && IsKeyDown(VkControl)) return true;
            return false;
        }

        private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam == (IntPtr)_hotkeyId)
            {
                _onHotkeyPressed();
                return;
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (Handle != IntPtr.Zero)
            {
                if (_isRegistered)
                {
                    UnregisterHotKey(Handle, _hotkeyId);
                    _isRegistered = false;
                }
                DestroyHandle();
            }
        }
    }
}
