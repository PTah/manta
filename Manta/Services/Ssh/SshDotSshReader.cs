using System.Text.RegularExpressions;

namespace Manta.Services.Ssh;

/// <summary>Чтение локального каталога OpenSSH (~/.ssh): config и known_hosts.</summary>
public static class SshDotSshReader
{
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

    public static IReadOnlyList<SshConfigHost> ReadConfig(string sshDir)
    {
        var configPath = Path.Combine(sshDir, "config");
        if (!File.Exists(configPath))
            return Array.Empty<SshConfigHost>();

        return ParseConfig(File.ReadAllLines(configPath), sshDir);
    }

    public static IReadOnlyList<SshConfigHost> ParseConfig(IEnumerable<string> lines, string sshDir)
    {
        var result = new List<SshConfigHost>();
        string? currentAlias = null;
        string? hostName = null;
        string? user = null;
        int port = 22;
        string? identity = null;

        void Flush()
        {
            if (string.IsNullOrWhiteSpace(currentAlias))
                return;
            if (IsPattern(currentAlias))
                return;

            result.Add(new SshConfigHost
            {
                Alias = currentAlias.Trim(),
                HostName = string.IsNullOrWhiteSpace(hostName) ? currentAlias.Trim() : hostName.Trim(),
                User = string.IsNullOrWhiteSpace(user) ? null : user.Trim(),
                Port = port is >= 1 and <= 65535 ? port : 22,
                IdentityFile = ResolveIdentity(identity, sshDir)
            });
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            // убрать inline-комментарий после пробела+ #
            var hash = line.IndexOf(" #", StringComparison.Ordinal);
            if (hash >= 0)
                line = line[..hash].TrimEnd();

            var parts = SplitKv(line);
            if (parts is null)
                continue;

            var key = parts.Value.Key;
            var value = parts.Value.Value;

            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Match", StringComparison.OrdinalIgnoreCase))
            {
                Flush();
                currentAlias = key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                    ? value.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
                    : null;
                hostName = null;
                user = null;
                port = 22;
                identity = null;
                continue;
            }

            if (currentAlias is null)
                continue;

            if (key.Equals("HostName", StringComparison.OrdinalIgnoreCase))
                hostName = value;
            else if (key.Equals("User", StringComparison.OrdinalIgnoreCase))
                user = value;
            else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var p))
                port = p;
            else if (key.Equals("IdentityFile", StringComparison.OrdinalIgnoreCase))
                identity = value;
        }

        Flush();
        return result;
    }

    public static int ImportKnownHosts(string sshDir, KnownHostsStore store)
    {
        var path = Path.Combine(sshDir, "known_hosts");
        if (!File.Exists(path))
            return 0;

        var imported = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            // OpenSSH: markers @cert-authority / @revoked
            if (line.StartsWith('@'))
            {
                var sp = line.IndexOf(' ');
                if (sp < 0) continue;
                line = line[(sp + 1)..].TrimStart();
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                continue;

            var hostsField = parts[0];
            if (hostsField.StartsWith("|1|", StringComparison.Ordinal)) // hashed
                continue;

            byte[] keyBytes;
            try
            {
                keyBytes = Convert.FromBase64String(parts[2]);
            }
            catch
            {
                continue;
            }

            foreach (var host in ExpandHosts(hostsField))
            {
                store.Remember(host, keyBytes);
                imported++;
            }
        }

        return imported;
    }

    private static IEnumerable<string> ExpandHosts(string hostsField)
    {
        foreach (var token in hostsField.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var h = token.Trim();
            if (h.Length == 0) continue;
            yield return h;
        }
    }

    private static bool IsPattern(string alias) =>
        alias.Contains('*') || alias.Contains('?') || alias.Contains('!');

    private static string? ResolveIdentity(string? identity, string sshDir)
    {
        if (string.IsNullOrWhiteSpace(identity))
            return null;

        var path = identity.Trim().Trim('"');
        if (path.StartsWith("~/") || path.StartsWith("~\\"))
        {
            path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                path[2..].Replace('/', Path.DirectorySeparatorChar));
        }
        else if (!Path.IsPathRooted(path))
        {
            path = Path.GetFullPath(Path.Combine(sshDir, path));
        }

        return File.Exists(path) ? path : path; // оставляем путь даже если файла нет — пользователь увидит
    }

    private static (string Key, string Value)? SplitKv(string line)
    {
        // "Key value" или "Key=value"
        var m = Regex.Match(line, @"^(?<k>[A-Za-z][A-Za-z0-9]*)\s*(?:=\s*|\s+)(?<v>.+)$");
        if (!m.Success)
            return null;
        return (m.Groups["k"].Value, m.Groups["v"].Value.Trim().Trim('"'));
    }
}
