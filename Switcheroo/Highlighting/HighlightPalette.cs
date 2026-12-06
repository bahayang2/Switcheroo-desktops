using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace Switcheroo.Highlighting
{
    public sealed record HighlightPreset(string Name, string Marker, Color? Color = null);

    public static class HighlightPalette
    {
        public static IReadOnlyList<HighlightPreset> Markers { get; } = Array.AsReadOnly<HighlightPreset>(
        [
            new("Flag", "🚩"), new("Star", "⭐"), new("Warn", "⚠️"), new("Fire", "🔥"), new("Check", "✅"),
            new("Cross", "❌"), new("Heart", "❤️"), new("Bolt", "⚡"), new("Sparkles", "✨"), new("Target", "🎯"),
            new("Bell", "🔔"), new("Clock", "⏰"), new("Lock", "🔒"), new("Key", "🔑"), new("Bookmark", "🔖"),
            new("Work", "💼"), new("Note", "📝"), new("Tools", "🔧"), new("Idea", "💡"), new("Rocket", "🚀")
        ]);

        internal static IReadOnlyList<ConfiguredColor> Colors { get; } = Array.AsReadOnly(
            new[] { "None", "Red", "Orange", "Green", "Blue", "Purple", "Gold", "Cyan", "HotPink", "Teal", "Silver" }
                .Select(name => new ConfiguredColor(name, name == "None" ? "#00000000" : name)).ToArray());

        public static HighlightPreset Find(object tag) => tag as HighlightPreset ??
            (tag is string name && Colors.FirstOrDefault(color => color.Name == name) is { } color
                ? new HighlightPreset(name, null, color.Color)
                : null);
    }
}
