using System;
using System.Collections.Generic;
using System.Configuration;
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
                return items?.Where(item => item?.DesktopIds != null && Valid(item.Name, item.Query))
                    .Select(item => item.RestoreBindings())
                    .Where(item => item != null && names.Add(item.Name.Trim()))
                    .Take(Limit).ToList() ?? [];
            }
            catch (JsonException) { return []; }
        }

        private SavedSearch RestoreBindings()
        {
            var filters = DesktopFilters(Query).ToArray();
            if (DesktopIds.Length == filters.Count(FixedDesktop)) return this;
            var legacy = DesktopIds.Length == filters.Length ? this : null;
            // Older versions recognized filters after an unfinished phrase. Keep their desktop IDs.
            if (Query.Count(c => c == '"') % 2 == 0) return legacy;
            int start = Query.LastIndexOf('"') + 1;
            var first = new WindowSearchQuery(Query[start..]).Filters.FirstOrDefault(f => f.Start > 0);
            if (first.Start == 0) return legacy;
            var repaired = Query.Insert(start + first.Start - 1, "\"");
            if (!Valid(Name, repaired))
                repaired = Query.Remove(start - 1, 1);
            var restored = DesktopFilters(repaired).ToArray();
            return DesktopIds.Length == restored.Count(FixedDesktop) || DesktopIds.Length == restored.Length
                ? this with { Query = repaired } : legacy;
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
            var target = WindowSearchQuery.DesktopTarget(token);
            if (target.Number is not int number)
                return desktops.FindIndex(d => string.Equals(d.Name, target.Name, StringComparison.OrdinalIgnoreCase));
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
