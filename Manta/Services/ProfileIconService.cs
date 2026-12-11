using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Manta.Models;
using Svg;

namespace Manta.Services;

public sealed record ProfileIconInfo(string Id, string Title, ImageSource? Image);

/// <summary>Встроенные и пользовательские иконки профилей.</summary>
public static class ProfileIconService
{
    public const string BuiltinPrefix = "builtin:";
    public const string CustomPrefix = "custom:";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ProfileIconInfo> Builtins { get; } =
    [
        new("linux", "Linux", null),
        new("ubuntu", "Ubuntu", null),
        new("rocky", "Rocky", null),
        new("windows-server", "Windows Server", null),
        new("windows-desktop", "Windows Desktop", null),
        new("hyper-v", "Hyper-V", null),
        new("zabbix", "Zabbix", null),
        new("mail", "Mail", null),
        new("proxmox", "Proxmox", null),
        new("proxy", "Proxy", null),
        new("videoserver", "VideoServer", null),
        new("domain-controller", "Domain Controller", null),
        new("exchange", "Exchange Server", null),
        new("rdp", "RDP", null),
        new("ssh", "SSH", null),
        new("vnc", "VNC", null),
        new("ftp", "FTP", null),
        new("sftp", "SFTP", null),
        new("shell", "Shell", null)
    ];

    public static IReadOnlyList<ProfileIconInfo> BuiltinsWithImages() =>
        Builtins.Select(b => b with { Image = GetBuiltinImage(b.Id) }).ToList();

    public static string BuiltinId(string key) => BuiltinPrefix + key;

    public static string? NormalizeIconId(string? iconId)
    {
        if (string.IsNullOrWhiteSpace(iconId))
            return null;
        return iconId.Trim();
    }

    public static ImageSource Resolve(ConnectionProfile? profile)
    {
        if (profile is null)
            return GetBuiltinImage("rdp");

        var id = NormalizeIconId(profile.IconId);
        if (id is null)
            return GetBuiltinImage(DefaultIconKey(profile.Kind));

        if (id.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase))
            return GetBuiltinImage(id[BuiltinPrefix.Length..]);

        if (id.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var custom = LoadCustom(id[CustomPrefix.Length..]);
            if (custom is not null)
                return custom;
        }

        return GetBuiltinImage(DefaultIconKey(profile.Kind));
    }

    public static string DefaultIconKey(ConnectionKind kind) => kind switch
    {
        ConnectionKind.Ssh => "ssh",
        ConnectionKind.Vnc => "vnc",
        ConnectionKind.Telnet => "shell",
        ConnectionKind.Serial => "shell",
        ConnectionKind.Ftp => "ftp",
        ConnectionKind.Smb => "ftp",
        ConnectionKind.S3 => "ftp",
        _ => "rdp"
    };

    public static ImageSource GetFolderImage() => GetBuiltinImage("folder");

    public static ImageSource GetBuiltinImage(string key)
    {
        key = key.Trim().ToLowerInvariant();
        var cacheKey = BuiltinPrefix + key;
        lock (Gate)
        {
            if (Cache.TryGetValue(cacheKey, out var cached))
                return cached;
        }

        ImageSource image;
        try
        {
            var uri = new Uri($"pack://application:,,,/Assets/icons/{key}.png", UriKind.Absolute);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            image = bmp;
        }
        catch
        {
            image = CreateFallback(key);
        }

        lock (Gate)
            Cache[cacheKey] = image;
        return image;
    }

    public static string ImportCustomIcon(string sourcePath)
    {
        AppPaths.EnsureCreated();
        Directory.CreateDirectory(AppPaths.IconsDir);

        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext is not (".ico" or ".jpg" or ".jpeg" or ".png" or ".bmp" or ".svg"))
            throw new InvalidOperationException("Поддерживаются: ico, jpg, png, bmp, svg.");

        var id = Guid.NewGuid().ToString("N");
        var destExt = ext == ".jpeg" ? ".jpg" : ext;
        var dest = Path.Combine(AppPaths.IconsDir, id + destExt);

        if (ext == ".svg")
        {
            // Растеризуем SVG → PNG для стабильного показа в WPF.
            dest = Path.Combine(AppPaths.IconsDir, id + ".png");
            RasterizeSvgToPng(sourcePath, dest, 128);
        }
        else
        {
            File.Copy(sourcePath, dest, overwrite: true);
        }

        lock (Gate)
            Cache.Remove(CustomPrefix + id);

        return CustomPrefix + id;
    }

    public static void DeleteCustomIcon(string? iconId)
    {
        iconId = NormalizeIconId(iconId);
        if (iconId is null || !iconId.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
            return;

        var id = iconId[CustomPrefix.Length..];
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppPaths.IconsDir, id + ".*"))
                File.Delete(file);
        }
        catch
        {
            /* ignore */
        }

        lock (Gate)
            Cache.Remove(iconId);
    }

    private static ImageSource? LoadCustom(string id)
    {
        var cacheKey = CustomPrefix + id;
        lock (Gate)
        {
            if (Cache.TryGetValue(cacheKey, out var cached))
                return cached;
        }

        if (!Directory.Exists(AppPaths.IconsDir))
            return null;

        var file = Directory.EnumerateFiles(AppPaths.IconsDir, id + ".*").FirstOrDefault();
        if (file is null)
            return null;

        try
        {
            ImageSource image;
            if (string.Equals(Path.GetExtension(file), ".svg", StringComparison.OrdinalIgnoreCase))
            {
                var tmp = Path.Combine(Path.GetTempPath(), "manta-icon-" + id + ".png");
                RasterizeSvgToPng(file, tmp, 128);
                image = LoadBitmapFromFile(tmp);
            }
            else
            {
                image = LoadBitmapFromFile(file);
            }

            lock (Gate)
                Cache[cacheKey] = image;
            return image;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Load custom icon failed: " + ex.Message);
            return null;
        }
    }

    private static ImageSource LoadBitmapFromFile(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static void RasterizeSvgToPng(string svgPath, string pngPath, int size)
    {
        var doc = SvgDocument.Open(svgPath);
        doc.Width = size;
        doc.Height = size;
        using var bitmap = doc.Draw(size, size);
        bitmap.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static ImageSource CreateFallback(string key)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)), null, new Rect(0, 0, 32, 32));
            var text = new FormattedText(
                key.Length >= 2 ? key[..2].ToUpperInvariant() : "?",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                10,
                Brushes.White,
                96);
            dc.DrawText(text, new System.Windows.Point((32 - text.Width) / 2, (32 - text.Height) / 2));
        }

        var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
