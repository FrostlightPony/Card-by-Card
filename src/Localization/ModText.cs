using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Localization;

namespace CombatStatistics;

internal static class ModText
{
    private const string Prefix = "CombatStatistics.Localization.";
    private static readonly Assembly Assembly = typeof(ModText).Assembly;
    private static readonly Dictionary<string, Lazy<Dictionary<string, string>>> Catalogs = FindCatalogs();

    private static Dictionary<string, Lazy<Dictionary<string, string>>> FindCatalogs()
    {
        var catalogs = new Dictionary<string, Lazy<Dictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal)) continue;
            string language = name[Prefix.Length..^5];
            catalogs.Add(language, new(() =>
            {
                using var input = Assembly.GetManifestResourceStream(name)!;
                return JsonSerializer.Deserialize<Dictionary<string, string>>(input)
                    ?? throw new JsonException($"Empty localization catalog: {name}");
            }));
        }
        return catalogs;
    }

    private static string? Lookup(string language, string key) =>
        Catalogs.TryGetValue(language, out var catalog) && catalog.Value.TryGetValue(key, out var value) ? value : null;

    public static string Get(string key)
    {
        string language = LocManager.Instance?.Language ?? "eng";
        return Lookup(language, key)
            ?? (language == "zht" ? Lookup("zhs", key) : null)
            ?? Lookup("eng", key)
            ?? key;
    }

    public static string Get(string key, params object?[] arguments) =>
        string.Format(LocManager.Instance?.CultureInfo ?? CultureInfo.CurrentCulture, Get(key), arguments);
}
