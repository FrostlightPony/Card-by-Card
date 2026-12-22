using System.IO;
using System.Text.Json;

namespace CombatStatistics.Core;

internal static class PreferenceStorage
{
    internal static T Read<T>(string directory) where T : class, new()
    {
        string path = Path.Combine(directory, "view.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T() : new T();
    }

    internal static void Write<T>(string directory, T value)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "view.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, true);
    }
}
