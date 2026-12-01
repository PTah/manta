using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using Manta.Models;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfComboBoxItem = System.Windows.Controls.ComboBoxItem;
using WpfControl = System.Windows.Controls.Control;
using WpfDataGrid = System.Windows.Controls.DataGrid;
using WpfGroupBox = System.Windows.Controls.GroupBox;
using WpfLabel = System.Windows.Controls.Label;
using WpfListBox = System.Windows.Controls.ListBox;
using WpfListBoxItem = System.Windows.Controls.ListBoxItem;
using WpfPasswordBox = System.Windows.Controls.PasswordBox;
using WpfStatusBar = System.Windows.Controls.Primitives.StatusBar;
using WpfTabControl = System.Windows.Controls.TabControl;
using WpfTextBlock = System.Windows.Controls.TextBlock;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Manta.Services;

public static class ThemeService
{
    public const string ModeSystem = "System";
    public const string ModeLight = "Light";
    public const string ModeNight = "Night";
    public const string ModeCustom = "Custom";

    public static string CurrentMode { get; private set; } = ModeSystem;
    public static ThemeDefinition CurrentDefinition { get; private set; } = ThemeDefinition.CreateLight();

    private static bool _watchingSystem;

    public static void ApplyFromSettings(AppSettings settings)
    {
        EnsureSystemWatch();
        var mode = NormalizeMode(settings.ThemeMode, settings.Theme);
        CurrentMode = mode;

        ThemeDefinition def = mode switch
        {
            ModeNight => ThemeDefinition.CreateNight(),
            ModeLight => ThemeDefinition.CreateLight(),
            ModeCustom => ThemeCatalog.LoadCustom(settings.CustomThemeId ?? "")
                          ?? ThemeDefinition.CreateLight(),
            _ => IsSystemLight() ? ThemeDefinition.CreateLight() : ThemeDefinition.CreateNight()
        };

        Apply(def);
    }

    public static void Apply(ThemeDefinition def)
    {
        CurrentDefinition = def.Clone();
        var app = Application.Current;
        if (app is null)
            return;

        var dict = BuildDictionary(def);

        if (app.Resources.MergedDictionaries.Count == 0)
            app.Resources.MergedDictionaries.Add(dict);
        else
            app.Resources.MergedDictionaries[0] = dict;
    }

    public static bool IsSystemLight()
    {
        try
        {
            var v = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1);
            return v is int i ? i != 0 : true;
        }
        catch
        {
            return true;
        }
    }

    public static string NormalizeMode(string? mode, string? legacyTheme)
    {
        if (!string.IsNullOrWhiteSpace(mode))
        {
            if (mode.Equals(ModeLight, StringComparison.OrdinalIgnoreCase)) return ModeLight;
            if (mode.Equals(ModeNight, StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("Dark", StringComparison.OrdinalIgnoreCase)) return ModeNight;
            if (mode.Equals(ModeCustom, StringComparison.OrdinalIgnoreCase)) return ModeCustom;
            return ModeSystem;
        }

        if (string.Equals(legacyTheme, "Light", StringComparison.OrdinalIgnoreCase))
            return ModeLight;
        if (string.Equals(legacyTheme, "Dark", StringComparison.OrdinalIgnoreCase))
            return ModeNight;
        return ModeSystem;
    }

    private static void EnsureSystemWatch()
    {
        if (_watchingSystem)
            return;
        _watchingSystem = true;
        try
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category != UserPreferenceCategory.General)
                    return;
                if (!string.Equals(CurrentMode, ModeSystem, StringComparison.OrdinalIgnoreCase))
                    return;
                var app = Application.Current;
                if (app is null) return;
                void Go() => Apply(IsSystemLight() ? ThemeDefinition.CreateLight() : ThemeDefinition.CreateNight());
                if (app.Dispatcher.CheckAccess()) Go();
                else app.Dispatcher.BeginInvoke(Go);
            };
        }
        catch
        {
            /* ignore */
        }
    }

    private static ResourceDictionary BuildDictionary(ThemeDefinition d)
    {
        var dict = new ResourceDictionary();
        Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(NormalizeHex(hex)));

        dict["App.Bg"] = B(d.Bg);
        dict["App.BgAlt"] = B(d.BgAlt);
        dict["App.BgElevated"] = B(d.BgElevated);
        dict["App.Border"] = B(d.Border);
        dict["App.Fg"] = B(d.Fg);
        dict["App.FgMuted"] = B(d.FgMuted);
        dict["App.FgDim"] = B(d.FgDim);
        dict["App.Accent"] = B(d.Accent);
        dict["App.InputBg"] = B(d.InputBg);
        dict["App.InputFg"] = B(d.InputFg);
        dict["App.ButtonBg"] = B(d.ButtonBg);
        dict["App.ButtonFg"] = B(d.ButtonFg);
        dict["App.FontSizeUi"] = d.FontSizeUi;
        dict["App.FontSizeButton"] = d.FontSizeButton;
        dict["App.FontSizeInput"] = d.FontSizeInput;
        dict["App.FontSizeSmall"] = d.FontSizeSmall;

        dict[typeof(Window)] = StyleOf(typeof(Window), s =>
        {
            s.Setters.Add(new Setter(Window.BackgroundProperty, dict["App.Bg"]));
            s.Setters.Add(new Setter(Window.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(TextElement.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(TextElement.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfTextBlock)] = StyleOf(typeof(WpfTextBlock), s =>
        {
            s.Setters.Add(new Setter(WpfTextBlock.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfTextBlock.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfLabel)] = StyleOf(typeof(WpfLabel), s =>
        {
            s.Setters.Add(new Setter(WpfLabel.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfLabel.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfTextBox)] = StyleOf(typeof(WpfTextBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.InputBg"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.InputFg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.PaddingProperty, new Thickness(4)));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeInput));
            s.Setters.Add(new Setter(WpfTextBox.CaretBrushProperty, dict["App.InputFg"]));
        });

        dict[typeof(WpfPasswordBox)] = StyleOf(typeof(WpfPasswordBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.InputBg"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.InputFg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.PaddingProperty, new Thickness(4)));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeInput));
            s.Setters.Add(new Setter(WpfPasswordBox.CaretBrushProperty, dict["App.InputFg"]));
        });

        dict[typeof(WpfComboBox)] = StyleOf(typeof(WpfComboBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.InputBg"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.InputFg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.PaddingProperty, new Thickness(4)));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeInput));
        });

        dict[typeof(WpfComboBoxItem)] = StyleOf(typeof(WpfComboBoxItem), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.InputBg"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.InputFg"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeInput));
        });

        dict[typeof(WpfCheckBox)] = StyleOf(typeof(WpfCheckBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfButton)] = StyleOf(typeof(WpfButton), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.ButtonBg"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.ButtonFg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.PaddingProperty, new Thickness(10, 4, 10, 4)));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeButton));
        });

        dict[typeof(WpfListBox)] = StyleOf(typeof(WpfListBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.BgAlt"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfListBoxItem)] = StyleOf(typeof(WpfListBoxItem), s =>
        {
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfStatusBar)] = StyleOf(typeof(WpfStatusBar), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.BgElevated"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.FgMuted"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeSmall));
        });

        dict[typeof(WpfTabControl)] = StyleOf(typeof(WpfTabControl), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.Bg"]));
            s.Setters.Add(new Setter(WpfControl.BorderThicknessProperty, new Thickness(0)));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfGroupBox)] = StyleOf(typeof(WpfGroupBox), s =>
        {
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        dict[typeof(WpfDataGrid)] = StyleOf(typeof(WpfDataGrid), s =>
        {
            s.Setters.Add(new Setter(WpfControl.BackgroundProperty, dict["App.BgAlt"]));
            s.Setters.Add(new Setter(WpfControl.ForegroundProperty, dict["App.Fg"]));
            s.Setters.Add(new Setter(WpfDataGrid.RowBackgroundProperty, dict["App.BgAlt"]));
            s.Setters.Add(new Setter(WpfDataGrid.AlternatingRowBackgroundProperty, dict["App.BgElevated"]));
            s.Setters.Add(new Setter(WpfControl.BorderBrushProperty, dict["App.Border"]));
            s.Setters.Add(new Setter(WpfControl.FontSizeProperty, d.FontSizeUi));
        });

        return dict;
    }

    private static Style StyleOf(Type target, Action<Style> configure)
    {
        var s = new Style(target);
        configure(s);
        return s;
    }

    private static string NormalizeHex(string hex)
    {
        hex = (hex ?? "").Trim();
        if (hex.Length == 0) return "#808080";
        if (!hex.StartsWith('#')) hex = "#" + hex;
        return hex;
    }
}
