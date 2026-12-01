using Manta.Models;

namespace Manta.Services.Ssh;

public sealed class SshImportResult
{
    public int ProfilesAdded { get; init; }
    public int ProfilesSkipped { get; init; }
    public int KnownHostsImported { get; init; }
    public string SshDirectory { get; init; } = string.Empty;
    public int ConfigHostsFound { get; init; }
}

public static class SshDotSshImporter
{
    public static SshImportResult Import(
        string sshDir,
        ProfileRepository profiles,
        KnownHostsStore knownHosts,
        bool importConfig,
        bool importKnownHosts)
    {
        sshDir = string.IsNullOrWhiteSpace(sshDir)
            ? SshDotSshReader.DefaultDirectory
            : Environment.ExpandEnvironmentVariables(sshDir.Trim().Trim('"'));

        var added = 0;
        var skipped = 0;
        var hostsFound = 0;
        var kh = 0;

        if (importConfig && Directory.Exists(sshDir))
        {
            var hosts = SshDotSshReader.ReadConfig(sshDir);
            hostsFound = hosts.Count;
            var existing = profiles.All;

            foreach (var h in hosts)
            {
                if (string.IsNullOrWhiteSpace(h.HostName))
                {
                    skipped++;
                    continue;
                }

                var username = h.User;
                if (string.IsNullOrWhiteSpace(username))
                    username = Environment.UserName;

                var duplicate = existing.Any(p =>
                    p.Kind == ConnectionKind.Ssh &&
                    string.Equals(p.Host, h.HostName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(p.Username, username, StringComparison.OrdinalIgnoreCase) &&
                    p.Port == h.Port);

                if (duplicate)
                {
                    skipped++;
                    continue;
                }

                var draft = new ConnectionProfile
                {
                    Name = h.Alias,
                    Category = "ssh-config",
                    Kind = ConnectionKind.Ssh,
                    Host = h.HostName,
                    Port = h.Port,
                    Username = username!,
                    Auth = string.IsNullOrWhiteSpace(h.IdentityFile) ? AuthKind.Password : AuthKind.PrivateKey,
                    PrivateKeyPath = h.IdentityFile
                };

                profiles.Upsert(draft, password: null, passphrase: null, clearPassword: false, clearPassphrase: false);
                added++;
                existing = profiles.All;
            }
        }

        if (importKnownHosts && Directory.Exists(sshDir))
            kh = SshDotSshReader.ImportKnownHosts(sshDir, knownHosts);

        return new SshImportResult
        {
            SshDirectory = sshDir,
            ConfigHostsFound = hostsFound,
            ProfilesAdded = added,
            ProfilesSkipped = skipped,
            KnownHostsImported = kh
        };
    }
}
