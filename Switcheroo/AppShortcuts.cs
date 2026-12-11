using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using Switcheroo.Core;

namespace Switcheroo
{
    internal static class AppShortcuts
    {
        private const string SlotKeys = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        private const int DigitCount = 10;
        internal static IEnumerable<int> DisplaySlots =>
            Enumerable.Range(1, DigitCount - 1).Append(0).Concat(Enumerable.Range(DigitCount, SlotKeys.Length - DigitCount));

        internal static string GetLabel(int slot) => $"Alt+{SlotKeys[slot]}";

        internal static int? GetSlot(Key key) => key switch
        {
            >= Key.D0 and <= Key.D9 => key - Key.D0,
            >= Key.A and <= Key.Z => DigitCount + (key - Key.A),
            _ => null
        };
        internal static readonly StringComparer AppComparer = StringComparer.OrdinalIgnoreCase;

        internal static string[] Read(StringCollection values)
        {
            var slots = new string[SlotKeys.Length];
            var seen = new HashSet<string>(AppComparer);
            for (int slot = 0; slot < Math.Min(values?.Count ?? 0, slots.Length); slot++)
            {
                var app = values[slot]?.Trim();
                if (!string.IsNullOrEmpty(app) && seen.Add(app))
                    slots[slot] = app;
            }
            return slots;
        }

        internal static bool IsValid(StringCollection values) => values != null && values.Count <= SlotKeys.Length &&
            values.Cast<string>().All(app => app != null) &&
            values.Cast<string>().Count(app => !string.IsNullOrWhiteSpace(app)) == Read(values).Count(app => app != null);

        internal static string GetAppKey(AppWindow window)
        {
            try
            {
                // Store apps can share one frame-host process; use the underlying app when available.
                using var underlying = window.UwpUnderlyingProcess;
                var app = (underlying?.ProcessName ?? window.ProcessTitle)?.Trim();
                return string.IsNullOrEmpty(app) || AppComparer.Equals(app, "UWP") ||
                       AppComparer.Equals(app, "ApplicationFrameHost") ? null : app;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return null; // The window can close while the picker or switcher is being populated.
            }
        }
    }
}
