using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Switcheroo.Core;
using Switcheroo.Properties;

namespace Switcheroo
{
    internal sealed record SavedSearch(string Name, string Query, Guid[] DesktopIds)
    {
        internal const int Limit = 64;

        internal static bool Valid(string name, string query) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= 64 && !name.Any(char.IsControl) &&
            !string.IsNullOrWhiteSpace(query) && query.Length <= 1024 && !query.Any(char.IsControl);

        private static IEnumerable<WindowSearchQuery.Filter> DesktopFilters(string query) =>
            new WindowSearchQuery(query).Filters.Where(f => f.Kind == "desktop");

        private static bool FixedDesktop(WindowSearchQuery.Filter filter) =>
            !filter.Token.Equals("desktop:current", StringComparison.OrdinalIgnoreCase) &&
            !filter.Token.Equals("desktop:other", StringComparison.OrdinalIgnoreCase);

        internal static bool SameDesktopFilters(string a, string b) =>
            DesktopFilters(a).Select(f => f.Token).SequenceEqual(DesktopFilters(b).Select(f => f.Token),
                StringComparer.OrdinalIgnoreCase);

        internal static List<SavedSearch> Read()
        {
            var data = Settings.Default.SavedSearches;
            if (string.IsNullOrEmpty(data) || data.Length > 1024 * 1024)
                return [];
            try
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var items = JsonSerializer.Deserialize<List<SavedSearch>>(data);
                return items?.Where(item => item?.DesktopIds != null && Valid(item.Name, item.Query) &&
                    (item.DesktopIds.Length == DesktopFilters(item.Query).Count(FixedDesktop) ||
                     item.DesktopIds.Length == DesktopFilters(item.Query).Count()) && names.Add(item.Name.Trim()))
                    .Take(Limit).ToList() ?? [];
            }
            catch (JsonException) { return []; }
        }

        internal static bool Write(List<SavedSearch> items)
        {
            var settings = Settings.Default;
            var provider = settings.Properties[nameof(Settings.SavedSearches)].Provider as PortableSettingsProvider;
            if (provider?.WriteBlockReason != null)
                return false;
            var original = settings.SavedSearches;
            try
            {
                settings.SavedSearches = JsonSerializer.Serialize(items);
                settings.Save();
                if (provider?.LastSaveError == null)
                    return true;
            }
            catch (Exception ex) when (ex is ConfigurationErrorsException || PortableSettingsProvider.IsSettingsError(ex))
            {
                Console.WriteLine(ex.Message);
            }
            settings.SavedSearches = original;
            return false;
        }

        // Keep the user's spelling and quoted names, but bind positions to the original desktop.
        private static int Index(string token, List<VirtualDesktop> desktops)
        {
            var operand = token["desktop:".Length..].Trim('"');
            if (!int.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                return desktops.FindIndex(d => string.Equals(d.Name, operand, StringComparison.OrdinalIgnoreCase));
            return number > 0 && number <= desktops.Count ? number - 1 : -1;
        }

        internal static SavedSearch Create(string name, string query, List<VirtualDesktop> desktops)
        {
            var ids = new List<Guid>();
            foreach (var filter in DesktopFilters(query).Where(FixedDesktop))
            {
                int index = Index(filter.Token, desktops);
                if (index < 0)
                    return null;
                ids.Add(desktops[index].Id);
            }
            return new(name, query, ids.ToArray());
        }

        internal string Resolve(List<VirtualDesktop> desktops)
        {
            var query = Query;
            int i = DesktopIds.Length;
            var filters = DesktopFilters(Query).ToArray();
            // Older searches may have bound a desktop literally named Current or Other.
            bool legacy = i == filters.Length;
            foreach (var filter in filters.Reverse())
            {
                if (!legacy && !FixedDesktop(filter)) continue;
                var id = DesktopIds[--i];
                int index = desktops.FindIndex(d => d.Id == id);
                if (index < 0)
                    return null;
                if (!FixedDesktop(filter) || Index(filter.Token, desktops) != index)
                    query = query.Remove(filter.Start, filter.Token.Length).Insert(filter.Start, $"desktop:{index + 1}");
            }
            return query;
        }
    }
}
