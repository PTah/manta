using System.Security.Cryptography;
using System.Text;

namespace Manta.Services;

/// <summary>Секреты профилей через DPAPI (CurrentUser).</summary>
public sealed class CredentialStore
{
    public string? GetPassword(Guid profileId) => Read(SecretPath(profileId, "password"));

    public string? GetPassphrase(Guid profileId) => Read(SecretPath(profileId, "passphrase"));

    public string? GetProxyPassword(Guid profileId) => Read(SecretPath(profileId, "proxy"));

    public void SetPassword(Guid profileId, string? password)
    {
        if (string.IsNullOrEmpty(password))
            Delete(SecretPath(profileId, "password"));
        else
            Write(SecretPath(profileId, "password"), password);
    }

    public void SetPassphrase(Guid profileId, string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase))
            Delete(SecretPath(profileId, "passphrase"));
        else
            Write(SecretPath(profileId, "passphrase"), passphrase);
    }

    public void SetProxyPassword(Guid profileId, string? password)
    {
        if (string.IsNullOrEmpty(password))
            Delete(SecretPath(profileId, "proxy"));
        else
            Write(SecretPath(profileId, "proxy"), password);
    }

    public void DeleteAll(Guid profileId)
    {
        Delete(SecretPath(profileId, "password"));
        Delete(SecretPath(profileId, "passphrase"));
        Delete(SecretPath(profileId, "proxy"));
    }

    private static string SecretPath(Guid profileId, string kind) =>
        Path.Combine(AppPaths.SecretsDir, $"{profileId:N}.{kind}.bin");

    private static void Write(string path, string plaintext)
    {
        AppPaths.EnsureCreated();
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, protectedBytes);
    }

    private static string? Read(string path)
    {
        if (!File.Exists(path))
            return null;

        var protectedBytes = File.ReadAllBytes(path);
        if (protectedBytes.Length == 0)
            return null;

        var bytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void Delete(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
