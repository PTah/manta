using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Manta.Services.Update;

public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Regex Sha256Token = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);

    private readonly UpdateConfig _config;

    public UpdateService(UpdateConfig? config = null) => _config = config ?? LoadConfig();

    public static string CurrentVersion
    {
        get
        {
            var v = typeof(UpdateService).Assembly.GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static UpdateConfig LoadConfig()
    {
        AppPaths.EnsureCreated();
        var path = AppPaths.UpdateConfigFile;
        if (!File.Exists(path))
        {
            var defaults = new UpdateConfig();
            File.WriteAllText(path, JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true }));
            return defaults;
        }

        try
        {
            return JsonSerializer.Deserialize<UpdateConfig>(File.ReadAllText(path)) ?? new UpdateConfig();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"update-config.json: {ex.Message}");
            return new UpdateConfig();
        }
    }

    public async Task<UpdateInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        var info = new UpdateInfo
        {
            Current = CurrentVersion,
            Edition = AppEdition.Label,
            LocalHash = LocalExeHash()
        };

        try
        {
            var url = $"{_config.ApiBase.TrimEnd('/')}/repos/{_config.Owner}/{_config.Repo}/releases/latest";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyAuth(req);
            using var res = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                info.Error = $"HTTP {(int)res.StatusCode}";
                return info;
            }

            await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var release = await JsonSerializer.DeserializeAsync<GiteaRelease>(stream, cancellationToken: cancellationToken)
                           .ConfigureAwait(false);
            if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            {
                info.Error = "Пустой ответ releases/latest";
                return info;
            }

            info.Latest = release.TagName.TrimStart('v', 'V');
            info.Notes = release.Body;
            info.HtmlUrl = release.HtmlUrl;

            var asset = PickAsset(release.Assets, info.Latest!, AppEdition.Current);
            if (asset is not null)
            {
                info.AssetName = asset.Name;
                info.AssetUrl = asset.BrowserDownloadUrl;
                var side = release.Assets.FirstOrDefault(a =>
                    string.Equals(a.Name, asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
                if (side is not null)
                {
                    info.Sha256Url = side.BrowserDownloadUrl;
                    info.RemoteHash = await FetchSha256Async(side.BrowserDownloadUrl, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                info.Error = $"Нет артефакта для edition={AppEdition.Label}";
            }

            var cmp = CompareVersions(info.Latest!, info.Current);
            var buildDiffers = cmp == 0
                               && !string.IsNullOrEmpty(info.RemoteHash)
                               && !string.IsNullOrEmpty(info.LocalHash)
                               && !string.Equals(info.RemoteHash, info.LocalHash, StringComparison.OrdinalIgnoreCase);

            // /releases/latest — источник истины (сброс схемы 0.14 → 0.4.0: числово «ниже», но канал новее).
            var different = !string.Equals(
                NormalizeVersion(info.Latest!),
                NormalizeVersion(info.Current),
                StringComparison.OrdinalIgnoreCase);
            info.Available = cmp > 0 || buildDiffers || (different && cmp < 0);
            info.SameVersion = cmp == 0 && buildDiffers;
            return info;
        }
        catch (Exception ex)
        {
            info.Error = ex.Message;
            AppLog.Warn($"Update check failed: {ex.Message}");
            return info;
        }
    }

    public async Task ApplyAsync(UpdateInfo info, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(info.AssetUrl))
            throw new InvalidOperationException($"В релизе нет пакета для edition={AppEdition.Label}");

        var stage = Path.Combine(AppPaths.Root, "update-stage");
        if (Directory.Exists(stage))
            Directory.Delete(stage, recursive: true);
        Directory.CreateDirectory(stage);

        var zipPath = Path.Combine(stage, info.AssetName ?? "update.zip");
        progress?.Report($"Скачивание ({AppEdition.Label})…");
        await DownloadAsync(info.AssetUrl!, zipPath, cancellationToken).ConfigureAwait(false);

        progress?.Report("Распаковка…");
        var unpacked = Path.Combine(stage, "unpacked");
        ZipFile.ExtractToDirectory(zipPath, unpacked);

        var newExe = Directory.EnumerateFiles(unpacked, "Manta.exe", SearchOption.AllDirectories).FirstOrDefault()
                     ?? throw new FileNotFoundException("В архиве нет Manta.exe");

        // Проверяем, что пакет той же edition.
        var expectFlag = AppEdition.Current == AppEditionKind.Installed
            ? AppEdition.InstalledFlagName
            : AppEdition.PortableFlagName;
        var flagPath = Path.Combine(Path.GetDirectoryName(newExe)!, expectFlag);
        if (!File.Exists(flagPath))
            throw new InvalidOperationException($"В пакете нет {expectFlag} — отказ обновлять «чужую» edition.");

        if (!string.IsNullOrWhiteSpace(info.RemoteHash))
        {
            var hash = await HashFileAsync(newExe, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(hash, info.RemoteHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SHA256 exe не совпал с подписью релиза.");
        }

        var target = Environment.ProcessPath
                     ?? throw new InvalidOperationException("Не удалось определить путь текущего exe.");

        progress?.Report("Запуск подмены…");

        // SpawnSwap/Shutdown должны уйти на UI-диспетчер (после ConfigureAwait(false) мы на пуле).
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            await dispatcher.InvokeAsync(() =>
                UpdateApplier.SpawnSwap(stage, Path.GetDirectoryName(newExe)!, target));
        }
        else
        {
            UpdateApplier.SpawnSwap(stage, Path.GetDirectoryName(newExe)!, target);
        }

        AppLog.Info($"Update helper spawned (edition={AppEdition.Label}); exiting for swap.");
    }

    private async Task DownloadAsync(string url, string dest, CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuth(req);
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        await using var input = await res.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = File.Create(dest);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> FetchSha256Async(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyAuth(req);
            using var res = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                return null;
            var text = await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var m = Sha256Token.Match(text);
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }
        catch
        {
            return null;
        }
    }

    private void ApplyAuth(HttpRequestMessage req)
    {
        if (string.IsNullOrWhiteSpace(_config.Token))
            return;

        if (!string.IsNullOrWhiteSpace(_config.Username))
        {
            var raw = $"{_config.Username}:{_config.Token}";
            req.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)));
        }
        else
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("token", _config.Token);
        }
    }

    private static GiteaAsset? PickAsset(IEnumerable<GiteaAsset> assets, string version, AppEditionKind edition)
    {
        var suffix = edition == AppEditionKind.Installed
            ? "-windows-amd64-install.zip"
            : "-windows-amd64-portable.zip";
        var want = $"manta-{version}{suffix}";
        return assets.FirstOrDefault(a => string.Equals(a.Name, want, StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    public static int CompareVersions(string a, string b)
    {
        var av = ParseVersion(a);
        var bv = ParseVersion(b);
        var n = Math.Max(av.Count, bv.Count);
        for (var i = 0; i < n; i++)
        {
            var x = i < av.Count ? av[i] : 0;
            var y = i < bv.Count ? bv[i] : 0;
            if (x < y) return -1;
            if (x > y) return 1;
        }
        return 0;
    }

    public static string NormalizeVersion(string s)
    {
        s = s.Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(['-', '+']);
        return cut >= 0 ? s[..cut] : s;
    }

    private static List<int> ParseVersion(string s)
    {
        s = NormalizeVersion(s);
        var parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<int>();
        foreach (var p in parts)
        {
            if (int.TryParse(p, out var n))
                list.Add(n);
            else
                break;
        }
        return list;
    }

    public static string LocalExeHash()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                return "";
            return HashFileAsync(exe).GetAwaiter().GetResult();
        }
        catch
        {
            return "";
        }
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var fs = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Manta-updater/1.0");
        return c;
    }
}
