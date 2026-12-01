using System.Windows;

namespace Manta.Services;

public static class ThemeService
{
    public const string Dark = "Dark";
    public const string Light = "Light";

    public static string Current { get; private set; } = Dark;

    public static void Apply(string? theme)
    {
        var name = string.Equals(theme, Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;
        Current = name;

        var uri = new Uri($"Themes/{name}.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };

        var app = Application.Current;
        if (app is null)
            return;

        // Заменяем первую (темовую) словарь или добавляем.
        if (app.Resources.MergedDictionaries.Count > 0 &&
            app.Resources.MergedDictionaries[0].Source?.OriginalString.Contains("Themes/", StringComparison.OrdinalIgnoreCase) == true)
        {
            app.Resources.MergedDictionaries[0] = dict;
        }
        else
        {
            app.Resources.MergedDictionaries.Insert(0, dict);
        }
    }
}
