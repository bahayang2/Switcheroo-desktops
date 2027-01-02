/*
 * Switcheroo - The incremental-search task switcher for Windows.
 * https://github.com/coezbek/switcheroo
 * Copyright 2009, 2010 James Sulak
 * Copyright 2014 Regin Larsen
 * 
 * Switcheroo is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * Switcheroo is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with Switcheroo.  If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Threading;
using ManagedWinapi;
using ManagedWinapi.Hooks;
using ManagedWinapi.Windows;
using Switcheroo.Properties;

namespace Switcheroo
{
    public delegate void AltTabHookEventHandler(object sender, AltTabHookEventArgs args);

    public class AltTabHookEventArgs : EventArgs
    {
        public bool CtrlDown { get; set; }
        public bool ShiftDown { get; set; }
        internal bool CapsLockOn { get; init; }
        internal bool Reverse => ShiftDown || (CapsLockOn && !CtrlDown);
        public bool Handled { get; set; }
        internal SystemWindow Foreground { get; init; }
    }

    public class AltTabHook : IDisposable
    {
        public event AltTabHookEventHandler Pressed;
        internal event Action<bool> Released;
        internal event Func<bool, bool> SameAppPressed;
        internal Func<SystemWindow, bool> AcceptForeground { get; set; }
        private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        private readonly Dispatcher _input;
        private volatile bool _enabled;
        private volatile bool _disposed;
        private Keys _capturedKey;
        private Keys _unavailableKey;
        private readonly KeyboardKey _leftWinKey = new KeyboardKey(Keys.LWin);
        private readonly KeyboardKey _rightWinKey = new KeyboardKey(Keys.RWin);
        private readonly KeyboardKey _leftShiftKey = new KeyboardKey(Keys.LShiftKey);
        private readonly KeyboardKey _rightShiftKey = new KeyboardKey(Keys.RShiftKey);
        private readonly KeyboardKey _ctrlKey = new KeyboardKey(Keys.ControlKey);
        private readonly KeyboardKey _altKey = new KeyboardKey(Keys.LMenu);
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private readonly LowLevelKeyboardHook _sameAppHook = new();

        public AltTabHook()
        {
            var settings = Settings.Default;
            var key = (Keys)settings.SameAppHotKey;
            if (Settings.IsSameAppKey(key) && MatchesSameAppKey(key) && !SameAppKeyAvailable(key))
                _unavailableKey = key;
            // Same-app cycling needs a synchronous UI decision to pass through
            // shortcuts for single-window apps. Install the Tab hook last so
            // Windows consults it first, even when the panel is busy.
            _sameAppHook.MessageIntercepted += OnSameAppMessage;
            _sameAppHook.StartHook();
            var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var thread = new Thread(() => RunInput(ready)) { IsBackground = true, Name = "Switcheroo Alt+Tab" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                _input = ready.Task.GetAwaiter().GetResult();
            }
            catch
            {
                _sameAppHook.Dispose();
                throw;
            }
            _enabled = settings.AltTabHook;
            settings.PropertyChanged += OnSettingChanged;
            settings.SettingsSaving += OnSettingsSaving;
        }

        private void RunInput(TaskCompletionSource<Dispatcher> ready)
        {
            using var hook = new LowLevelKeyboardHook();
            hook.MessageIntercepted += OnMessageIntercepted;
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                hook.StartHook();
                ready.SetResult(dispatcher);
            }
            catch (Exception error)
            {
                ready.SetException(error);
                return;
            }
            Dispatcher.Run();
        }

        private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(Settings.AltTabHook))
                _enabled = Settings.Default.AltTabHook;
        }

        // Probe both registrations, but do not keep them: the normal panel and
        // single-window apps must still receive these keys when the hook declines.
        internal static bool SameAppKeyAvailable(Keys key)
        {
            try
            {
                using var forward = new HotKey { Alt = true, KeyCode = key };
                using var reverse = new HotKey { Alt = true, Shift = true, KeyCode = key };
                forward.Enabled = true;
                reverse.Enabled = true;
                return true;
            }
            catch (HotkeyAlreadyInUseException)
            {
                return false;
            }
        }

        private void OnSettingsSaving(object sender, System.ComponentModel.CancelEventArgs args)
        {
            if (_unavailableKey != Keys.None && SameAppKeyAvailable(_unavailableKey))
                _unavailableKey = Keys.None;
        }

        private void OnMessageIntercepted(LowLevelMessage lowLevelMessage, ref bool handled)
        {
            if (handled || _disposed || lowLevelMessage is not LowLevelKeyboardMessage keyboardMessage)
                return;

            var key = (Keys)keyboardMessage.VirtualKeyCode;
            if (key == Keys.LMenu && keyboardMessage.Message is WM_KEYUP or WM_SYSKEYUP)
            {
                var ctrl = IsKeyDown(_ctrlKey);
                _ui.BeginInvoke(new Action(() => { if (!_disposed) Released?.Invoke(ctrl); }));
            }
            else if (key == Keys.Tab && keyboardMessage.Message is WM_KEYDOWN or WM_SYSKEYDOWN && IsKeyDown(_altKey))
                handled = OnPressed(IsKeyDown(_leftShiftKey) || IsKeyDown(_rightShiftKey),
                    IsKeyDown(_ctrlKey), Control.IsKeyLocked(Keys.CapsLock)).Handled;
        }

        private void OnSameAppMessage(LowLevelMessage message, ref bool handled)
        {
            if (handled || message is not LowLevelKeyboardMessage keyboardMessage)
                return;
            var key = (Keys)keyboardMessage.VirtualKeyCode;
            if (keyboardMessage.Message is WM_KEYUP or WM_SYSKEYUP)
            {
                if (key != Keys.None && key == _capturedKey)
                {
                    _capturedKey = Keys.None;
                    handled = true;
                }
                return;
            }

            if (keyboardMessage.Message is not (WM_KEYDOWN or WM_SYSKEYDOWN))
                return;

            // One step per physical press, especially for the immediate two-window toggle.
            if (key != Keys.None && key == _capturedKey)
            {
                handled = true;
                return;
            }

            if (!Settings.IsSameAppKey(key) || !IsKeyDown(_altKey))
                return;

            var shiftKeyDown = IsKeyDown(_leftShiftKey) || IsKeyDown(_rightShiftKey);
            var ctrlKeyDown = IsKeyDown(_ctrlKey);

            if (key != _unavailableKey && !ctrlKeyDown && !IsKeyDown(_leftWinKey) && !IsKeyDown(_rightWinKey) &&
                     MatchesSameAppKey(key) && SameAppPressed?.Invoke(shiftKeyDown) == true)
            {
                _capturedKey = key;
                handled = true;
            }
        }

        private static bool MatchesSameAppKey(Keys key)
        {
            var settings = Settings.Default;
            return settings.EnableSameAppHotKey && settings.SameAppHotKey == (int)key &&
                !(settings.EnableHotKey && settings.Alt && !settings.Ctrl && !settings.WindowsKey &&
                  settings.HotKey == (int)key);
        }

        private static bool IsKeyDown(KeyboardKey keyboardKey)
        {
            return (keyboardKey.AsyncState & 32768) != 0;
        }

        private AltTabHookEventArgs OnPressed(bool shiftDown, bool ctrlDown, bool capsLockOn)
        {
            var args = new AltTabHookEventArgs { ShiftDown = shiftDown, CtrlDown = ctrlDown, CapsLockOn = capsLockOn,
                Foreground = SystemWindow.ForegroundWindow };
            var handler = Pressed;
            if (!_enabled || handler == null || AcceptForeground?.Invoke(args.Foreground) == false)
                return args;

            // Both edges use one FIFO. Never wait for enumeration, focus or
            // rendering in the Windows hook, even on repeated Tab presses.
            args.Handled = true;
            _ui.BeginInvoke(new Action(() => { if (!_disposed) handler(this, args); }));
            return args;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Settings.Default.PropertyChanged -= OnSettingChanged;
            Settings.Default.SettingsSaving -= OnSettingsSaving;
            _input.BeginInvokeShutdown(DispatcherPriority.Send);
            _sameAppHook.Dispose();
        }
    }
}
