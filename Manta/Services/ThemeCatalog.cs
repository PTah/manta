using System.Text.Json;
using Manta.Models;

namespace Manta.Services;

public static class ThemeCatalog
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static IReadOnlyList<ThemeDefinition> ListCustom()
    {
        AppPaths.EnsureCreated();
        if (!Directory.Exists(AppPaths.ThemesDir))
            return Array.Empty<ThemeDefinition>();

        var list = new List<ThemeDefinition>();
        foreach (var file in Directory.EnumerateFiles(AppPaths.ThemesDir, "*.json"))
        {
            try
            {
                var t = JsonSerializer.Deserialize<ThemeDefinition>(File.ReadAllText(file), JsonOpts);
                if (t is null || string.IsNullOrWhiteSpace(t.Id))
                    continue;
                t.IsBuiltIn = false;
                list.Add(t);
            }
            catch
            {
                /* skip broken */
            }
        }

        return list.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static ThemeDefinition? LoadCustom(string id)
    {
        var path = Path.Combine(AppPaths.ThemesDir, SanitizeFileName(id) + ".json");
        if (!File.Exists(path))
            return null;
        try
        {
            var t = JsonSerializer.Deserialize<ThemeDefinition>(File.ReadAllText(path), JsonOpts);
            if (t is not null)
                t.IsBuiltIn = false;
            return t;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveCustom(ThemeDefinition theme)
    {
        if (string.IsNullOrWhiteSpace(theme.Id))
            theme.Id = Guid.NewGuid().ToString("N");
        theme.IsBuiltIn = false;
        AppPaths.EnsureCreated();
        var path = Path.Combine(AppPaths.ThemesDir, SanitizeFileName(theme.Id) + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(theme, JsonOpts));
    }

    public static bool DeleteCustom(string id)
    {
        var path = Path.Combine(AppPaths.ThemesDir, SanitizeFileName(id) + ".json");
        if (!File.Exists(path))
            return false;
        File.Delete(path);
        return true;
    }

    private static string SanitizeFileName(string id)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            id = id.Replace(c, '_');
        return id;
    }
}
