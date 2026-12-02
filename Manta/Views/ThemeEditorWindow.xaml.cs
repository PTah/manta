using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Manta.Models;
using Manta.Services;

namespace Manta.Views;

public partial class ThemeEditorWindow : Window
{
    private readonly Dictionary<string, TextBox> _colorBoxes = new(StringComparer.Ordinal);
    private readonly ThemeDefinition _draft;

    public ThemeDefinition? Result { get; private set; }

    public ThemeEditorWindow(ThemeDefinition? source = null)
    {
        InitializeComponent();
        _draft = (source ?? ThemeDefinition.CreateLight()).Clone();
        if (_draft.IsBuiltIn || string.IsNullOrWhiteSpace(_draft.Id) || _draft.Id.StartsWith("builtin-", StringComparison.Ordinal))
        {
            _draft.Id = Guid.NewGuid().ToString("N");
            _draft.IsBuiltIn = false;
            if (source?.IsBuiltIn == true)
                _draft.Name = source.Name + " (копия)";
        }

        NameBox.Text = _draft.Name;
        FontUiBox.Text = _draft.FontSizeUi.ToString("0.##");
        FontButtonBox.Text = _draft.FontSizeButton.ToString("0.##");
        FontInputBox.Text = _draft.FontSizeInput.ToString("0.##");
        FontSmallBox.Text = _draft.FontSizeSmall.ToString("0.##");

        AddColorRow("Фон окна", nameof(ThemeDefinition.Bg), _draft.Bg);
        AddColorRow("Фон панелей", nameof(ThemeDefinition.BgAlt), _draft.BgAlt);
        AddColorRow("Фон приподнятый", nameof(ThemeDefinition.BgElevated), _draft.BgElevated);
        AddColorRow("Рамки", nameof(ThemeDefinition.Border), _draft.Border);
        AddColorRow("Текст", nameof(ThemeDefinition.Fg), _draft.Fg);
        AddColorRow("Текст приглушённый", nameof(ThemeDefinition.FgMuted), _draft.FgMuted);
        AddColorRow("Текст мелкий", nameof(ThemeDefinition.FgDim), _draft.FgDim);
        AddColorRow("Акцент", nameof(ThemeDefinition.Accent), _draft.Accent);
        AddColorRow("Поле: фон", nameof(ThemeDefinition.InputBg), _draft.InputBg);
        AddColorRow("Поле: текст", nameof(ThemeDefinition.InputFg), _draft.InputFg);
        AddColorRow("Кнопка: фон", nameof(ThemeDefinition.ButtonBg), _draft.ButtonBg);
        AddColorRow("Кнопка: текст", nameof(ThemeDefinition.ButtonFg), _draft.ButtonFg);
    }

    private void AddColorRow(string label, string key, string value)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var pick = new Button { Content = "…", Width = 32, Margin = new Thickness(6, 0, 0, 0) };
        var box = new TextBox { Text = value };
        var swatch = new Border
        {
            Width = 28,
            Height = 22,
            Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center
        };
        TrySetSwatch(swatch, value);
        box.TextChanged += (_, _) => TrySetSwatch(swatch, box.Text);
        pick.Click += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.ColorDialog();
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(NormalizeHex(box.Text));
                dlg.Color = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
            }
            catch { /* ignore */ }

            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var c = dlg.Color;
                box.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        };

        DockPanel.SetDock(pick, Dock.Right);
        DockPanel.SetDock(swatch, Dock.Left);
        row.Children.Add(pick);
        row.Children.Add(swatch);
        row.Children.Add(box);

        ColorPanel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 2) });
        ColorPanel.Children.Add(row);
        _colorBoxes[key] = box;
    }

    private static void TrySetSwatch(Border swatch, string hex)
    {
        try
        {
            swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(NormalizeHex(hex)));
        }
        catch
        {
            swatch.Background = Brushes.Transparent;
        }
    }

    private static string NormalizeHex(string hex)
    {
        hex = (hex ?? "").Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        return hex;
    }

    private ThemeDefinition Capture()
    {
        _draft.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? "Своя тема" : NameBox.Text.Trim();
        _draft.Bg = _colorBoxes[nameof(ThemeDefinition.Bg)].Text.Trim();
        _draft.BgAlt = _colorBoxes[nameof(ThemeDefinition.BgAlt)].Text.Trim();
        _draft.BgElevated = _colorBoxes[nameof(ThemeDefinition.BgElevated)].Text.Trim();
        _draft.Border = _colorBoxes[nameof(ThemeDefinition.Border)].Text.Trim();
        _draft.Fg = _colorBoxes[nameof(ThemeDefinition.Fg)].Text.Trim();
        _draft.FgMuted = _colorBoxes[nameof(ThemeDefinition.FgMuted)].Text.Trim();
        _draft.FgDim = _colorBoxes[nameof(ThemeDefinition.FgDim)].Text.Trim();
        _draft.Accent = _colorBoxes[nameof(ThemeDefinition.Accent)].Text.Trim();
        _draft.InputBg = _colorBoxes[nameof(ThemeDefinition.InputBg)].Text.Trim();
        _draft.InputFg = _colorBoxes[nameof(ThemeDefinition.InputFg)].Text.Trim();
        _draft.ButtonBg = _colorBoxes[nameof(ThemeDefinition.ButtonBg)].Text.Trim();
        _draft.ButtonFg = _colorBoxes[nameof(ThemeDefinition.ButtonFg)].Text.Trim();

        if (double.TryParse(FontUiBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fui))
            _draft.FontSizeUi = ClampFont(fui);
        if (double.TryParse(FontButtonBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fb))
            _draft.FontSizeButton = ClampFont(fb);
        if (double.TryParse(FontInputBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fi))
            _draft.FontSizeInput = ClampFont(fi);
        if (double.TryParse(FontSmallBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var fs))
            _draft.FontSizeSmall = ClampFont(fs);

        return _draft.Clone();
    }

    private static double ClampFont(double v) => Math.Clamp(v, 9, 28);

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ThemeService.Apply(Capture());
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Некорректный цвет или размер: " + ex.Message, "Manta",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Result = Capture();
            // Быстрая проверка парсинга цветов
            ThemeService.Apply(Result);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Некорректный цвет или размер: " + ex.Message, "Manta",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
