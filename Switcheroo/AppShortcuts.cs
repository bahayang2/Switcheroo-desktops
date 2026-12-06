using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Switcheroo.Core;

namespace Switcheroo
{
    internal static class AppShortcuts
    {
        internal const int SlotCount = 10;
        internal static readonly StringComparer AppComparer = StringComparer.OrdinalIgnoreCase;

        internal static string[] Read(StringCollection values)
        {
            var slots = new string[SlotCount];
            var seen = new HashSet<string>(AppComparer);
            for (int digit = 0; digit < Math.Min(values?.Count ?? 0, SlotCount); digit++)
            {
                var app = values[digit]?.Trim();
                if (!string.IsNullOrEmpty(app) && seen.Add(app))
                    slots[digit] = app;
            }
            return slots;
        }

        internal static bool IsValid(StringCollection values) => values != null && values.Count <= SlotCount &&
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
