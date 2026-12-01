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
        Bg = "#F3F3F3",
        BgAlt = "#FFFFFF",
        BgElevated = "#E8E8E8",
        Border = "#C8C8C8",
        Fg = "#1A1A1A",
        FgMuted = "#4A4A4A",
        FgDim = "#5A5A5A",
        Accent = "#0078D4",
        InputBg = "#FFFFFF",
        InputFg = "#1A1A1A",
        ButtonBg = "#E5E5E5",
        ButtonFg = "#1A1A1A"
    };

    public static ThemeDefinition CreateNight() => new()
    {
        Id = "builtin-night",
        Name = "Ночная",
        IsBuiltIn = true,
        Bg = "#1E1E1E",
        BgAlt = "#252526",
        BgElevated = "#2D2D30",
        Border = "#3E3E42",
        Fg = "#E8E8E8",
        FgMuted = "#B0B0B0",
        FgDim = "#9A9A9A",
        Accent = "#007ACC",
        InputBg = "#3C3C3C",
        InputFg = "#F0F0F0",
        ButtonBg = "#3E3E42",
        ButtonFg = "#F0F0F0"
    };
}
