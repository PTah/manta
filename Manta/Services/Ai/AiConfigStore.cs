using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Manta.Services.Ai;

public sealed class AiConfig
{
    public bool EnabledGlobally { get; set; }
    /// <summary>Если true — предложенные команды выполняются без Run/Skip (consent на вкладку всё равно нужен).</summary>
    public bool AutoExecuteCommands { get; set; }
    public string Endpoint { get; set; } = "http://127.0.0.1:11434/v1";
    public string Model { get; set; } = "llama3.2";
    public int MaxContextChars { get; set; } = 8000;
    public double Temperature { get; set; } = 0.2;
    public bool HasApiKey { get; set; }
}

public sealed class AiConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public AiConfig Load()
    {
        AppPaths.EnsureCreated();
        AiConfig cfg;
        if (!File.Exists(AppPaths.AiConfigFile))
            cfg = new AiConfig();
        else
        {
            try
            {
                cfg = JsonSerializer.Deserialize<AiConfig>(File.ReadAllText(AppPaths.AiConfigFile)) ?? new AiConfig();
            }
            catch
            {
                cfg = new AiConfig();
            }
        }

        cfg.HasApiKey = !string.IsNullOrEmpty(GetApiKey());
        cfg.MaxContextChars = Math.Clamp(cfg.MaxContextChars <= 0 ? 8000 : cfg.MaxContextChars, 1000, 100_000);
        if (string.IsNullOrWhiteSpace(cfg.Endpoint))
            cfg.Endpoint = "http://127.0.0.1:11434/v1";
        if (string.IsNullOrWhiteSpace(cfg.Model))
            cfg.Model = "llama3.2";
        return cfg;
    }

    public void Save(AiConfig cfg, string? apiKey, bool clearApiKey)
    {
        AppPaths.EnsureCreated();
        var copy = new AiConfig
        {
            EnabledGlobally = cfg.EnabledGlobally,
            AutoExecuteCommands = cfg.AutoExecuteCommands,
            Endpoint = cfg.Endpoint.Trim().TrimEnd('/'),
            Model = cfg.Model.Trim(),
            MaxContextChars = Math.Clamp(cfg.MaxContextChars, 1000, 100_000),
            Temperature = Math.Clamp(cfg.Temperature, 0, 2)
        };
        File.WriteAllText(AppPaths.AiConfigFile, JsonSerializer.Serialize(copy, JsonOpts));

        if (clearApiKey)
            DeleteApiKey();
        else if (!string.IsNullOrEmpty(apiKey))
            SetApiKey(apiKey);
    }

    public string? GetApiKey()
    {
        var path = AppPaths.AiApiKeyFile;
        if (!File.Exists(path))
            return null;
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static void SetApiKey(string key)
    {
        AppPaths.EnsureCreated();
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppPaths.AiApiKeyFile, protectedBytes);
    }

    private static void DeleteApiKey()
    {
        if (File.Exists(AppPaths.AiApiKeyFile))
            File.Delete(AppPaths.AiApiKeyFile);
    }
}
