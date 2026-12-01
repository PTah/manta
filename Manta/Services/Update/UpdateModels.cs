using System.Text.Json.Serialization;

namespace Manta.Services.Update;

public sealed class UpdateConfig
{
    public string ApiBase { get; set; } = "https://git.kalinamall.ru/api/v1";
    public string Owner { get; set; } = "PapaTramp";
    public string Repo { get; set; } = "manta";
    /// <summary>Опциональный token / пароль Basic. Лучше хранить в update-config.json вне git.</summary>
    public string? Username { get; set; }
    public string? Token { get; set; }
}

public sealed class UpdateInfo
{
    public bool Available { get; set; }
    public string Current { get; set; } = "";
    public string Edition { get; set; } = "portable";
    public string? Latest { get; set; }
    public string? Notes { get; set; }
    public string? HtmlUrl { get; set; }
    public string? AssetName { get; set; }
    public string? AssetUrl { get; set; }
    public string? Sha256Url { get; set; }
    public string? RemoteHash { get; set; }
    public string? LocalHash { get; set; }
    public bool SameVersion { get; set; }
    public string? Error { get; set; }
}

public sealed class GiteaRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("assets")]
    public List<GiteaAsset> Assets { get; set; } = [];
}

public sealed class GiteaAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }
}
