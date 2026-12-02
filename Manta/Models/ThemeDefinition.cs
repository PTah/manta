using System.Text.Json.Serialization;

namespace Manta.Models;

/// <summary>Полная палитра и типографика UI (как theme.json в Filee / CSS-переменные NotCursor).</summary>
public sealed class ThemeDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Своя тема";

    // Цвета (#RRGGBB)
    public string Bg { get; set; } = "#F3F3F3";
    public string BgAlt { get; set; } = "#FFFFFF";
    public string BgElevated { get; set; } = "#E8E8E8";
    public string Border { get; set; } = "#C8C8C8";
    public string Fg { get; set; } = "#1E1E1E";
    public string FgMuted { get; set; } = "#555555";
    public string FgDim { get; set; } = "#666666";
    public string Accent { get; set; } = "#0078D4";
    public string InputBg { get; set; } = "#FFFFFF";
    public string InputFg { get; set; } = "#1E1E1E";
    public string ButtonBg { get; set; } = "#E5E5E5";
    public string ButtonFg { get; set; } = "#1E1E1E";

    // Размеры шрифтов
    public double FontSizeUi { get; set; } = 13;
    public double FontSizeButton { get; set; } = 13;
    public double FontSizeInput { get; set; } = 13;
    public double FontSizeSmall { get; set; } = 11;

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    public ThemeDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Bg = Bg,
        BgAlt = BgAlt,
        BgElevated = BgElevated,
        Border = Border,
        Fg = Fg,
        FgMuted = FgMuted,
        FgDim = FgDim,
        Accent = Accent,
        InputBg = InputBg,
        InputFg = InputFg,
        ButtonBg = ButtonBg,
        ButtonFg = ButtonFg,
        FontSizeUi = FontSizeUi,
        FontSizeButton = FontSizeButton,
        FontSizeInput = FontSizeInput,
        FontSizeSmall = FontSizeSmall,
        IsBuiltIn = IsBuiltIn
    };

    public static ThemeDefinition CreateLight() => new()
    {
        Id = "builtin-light",
        Name = "Светлая",
        IsBuiltIn = true,
        Bg = "#EEF0F3",
        BgAlt = "#FFFFFF",
        BgElevated = "#E4E7EC",
        Border = "#C5CAD3",
        Fg = "#1A1D21",
        FgMuted = "#4B5563",
        FgDim = "#6B7280",
        Accent = "#0A84FF",
        InputBg = "#FFFFFF",
        InputFg = "#1A1D21",
        ButtonBg = "#E8EBF0",
        ButtonFg = "#1A1D21"
    };

    public static ThemeDefinition CreateNight() => new()
    {
        Id = "builtin-night",
        Name = "Ночная",
        IsBuiltIn = true,
        Bg = "#16181D",
        BgAlt = "#1C1F26",
        BgElevated = "#252A33",
        Border = "#3A4150",
        Fg = "#E8ECF1",
        FgMuted = "#A8B0BD",
        FgDim = "#7E8796",
        Accent = "#3B9EFF",
        InputBg = "#2A303A",
        InputFg = "#F2F5F8",
        ButtonBg = "#2E3440",
        ButtonFg = "#F2F5F8"
    };
}
