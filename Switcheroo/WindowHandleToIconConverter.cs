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
using System.Globalization;
using System.Runtime.Caching;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Switcheroo.Core;

namespace Switcheroo
{
    public class WindowHandleToIconConverter : IValueConverter
    {
        private readonly IconToBitmapImageConverter _iconToBitmapConverter;

        public WindowHandleToIconConverter()
        {
            _iconToBitmapConverter = new IconToBitmapImageConverter();
        }

        internal static void Forget(AppWindowViewModel row)
        {
            row.AppWindow.ForgetExecutablePath(row.OriginalProcessId);
            var key = $"IconImage-{row.HWnd}-{row.OriginalProcessId}";
            MemoryCache.Default.Remove(key + "-shortCache");
            MemoryCache.Default.Remove(key + "-longCache");
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not IntPtr handle || handle == IntPtr.Zero)
                return null;

            var window = new AppWindow(handle);
            int pid = window.ProcessId;
            if (pid == 0) return null;
            var key = $"IconImage-{handle}-{pid}";
            var shortCacheKey = key + "-shortCache";
            var longCacheKey = key + "-longCache";
            var iconImage = MemoryCache.Default.Get(shortCacheKey) as BitmapSource;
            if (iconImage == null)
            {
                // Console.WriteLine($"[DEBUG] Cache miss for window icon: {handle}");
                using var icon = ShouldUseSmallTaskbarIcons() ? window.SmallWindowIcon : window.LargeWindowIcon;
                iconImage = _iconToBitmapConverter.Convert(icon) ?? new BitmapImage();
                if (window.ProcessId != pid) return null;
                MemoryCache.Default.Set(shortCacheKey, iconImage, DateTimeOffset.Now.AddSeconds(60));
                MemoryCache.Default.Set(longCacheKey, iconImage, DateTimeOffset.Now.AddMinutes(120));
            }
            return iconImage;
        }

        private static bool ShouldUseSmallTaskbarIcons()
        {
            var cacheKey = "SmallTaskbarIcons";

            var cachedSetting = MemoryCache.Default.Get(cacheKey) as bool?;
            if (cachedSetting != null)
            {
                return cachedSetting.Value;
            }

            using (
                var registryKey =
                    Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
            {
                if (registryKey == null)
                {
                    return false;
                }

                var value = registryKey.GetValue("TaskbarSmallIcons");
                if (value == null)
                {
                    return false;
                }

                int intValue;
                int.TryParse(value.ToString(), out intValue);
                var smallTaskbarIcons = intValue == 1;
                MemoryCache.Default.Set(cacheKey, smallTaskbarIcons, DateTimeOffset.Now.AddMinutes(120));
                return smallTaskbarIcons;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
