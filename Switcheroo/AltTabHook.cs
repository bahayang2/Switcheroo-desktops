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
using System.Windows.Forms;
using ManagedWinapi;
using ManagedWinapi.Hooks;
using Switcheroo.Properties;

namespace Switcheroo
{
    public delegate void AltTabHookEventHandler(object sender, AltTabHookEventArgs args);

    public class AltTabHookEventArgs : EventArgs
    {
        public bool CtrlDown { get; set; }
        public bool ShiftDown { get; set; }
        public bool Handled { get; set; }
    }

    public class AltTabHook : IDisposable
    {
        public event AltTabHookEventHandler Pressed;
        internal event Action<bool> Released;
        internal event Func<bool, bool> SameAppPressed;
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

        // ReSharper disable once PrivateFieldCanBeConvertedToLocalVariable
        private readonly LowLevelKeyboardHook _lowLevelKeyboardHook;

        public AltTabHook()
        {
            var settings = Settings.Default;
            var key = (Keys)settings.SameAppHotKey;
            if (Settings.IsSameAppKey(key) && MatchesSameAppKey(key) && !SameAppKeyAvailable(key))
                _unavailableKey = key;
            settings.SettingsSaving += OnSettingsSaving;
            _lowLevelKeyboardHook = new LowLevelKeyboardHook();
            _lowLevelKeyboardHook.MessageIntercepted += OnMessageIntercepted;
            _lowLevelKeyboardHook.StartHook();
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
            var keyboardMessage = lowLevelMessage as LowLevelKeyboardMessage;
            if (handled || keyboardMessage == null)
            {
                return;
            }

            var key = (Keys)keyboardMessage.VirtualKeyCode;
            if (keyboardMessage.Message is WM_KEYUP or WM_SYSKEYUP)
            {
                if (key == Keys.LMenu)
                    Released?.Invoke(IsKeyDown(_ctrlKey));
                else if (key != Keys.None && key == _capturedKey)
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

            if ((key != Keys.Tab && !Settings.IsSameAppKey(key)) || !IsKeyDown(_altKey))
                return;

            var shiftKeyDown = IsKeyDown(_leftShiftKey) || IsKeyDown(_rightShiftKey);
            var ctrlKeyDown = IsKeyDown(_ctrlKey);

            if (key == Keys.Tab)
                handled = OnPressed(shiftKeyDown, ctrlKeyDown).Handled;
            else if (key != _unavailableKey && !ctrlKeyDown && !IsKeyDown(_leftWinKey) && !IsKeyDown(_rightWinKey) &&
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

        private AltTabHookEventArgs OnPressed(bool shiftDown, bool ctrlDown)
        {
            var altTabHookEventArgs = new AltTabHookEventArgs { ShiftDown = shiftDown, CtrlDown = ctrlDown };
            var handler = Pressed;
            if (handler != null)
            {
                handler(this, altTabHookEventArgs);
            }
            return altTabHookEventArgs;
        }

        public void Dispose()
        {
            Settings.Default.SettingsSaving -= OnSettingsSaving;
            if (_lowLevelKeyboardHook != null)
            {
                _lowLevelKeyboardHook.Dispose();
            }
        }
    }
}
