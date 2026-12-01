using System.Security.Cryptography;
using System.Text;

namespace Manta.Services;

public sealed class KnownHostsStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    public KnownHostsStore()
    {
        AppPaths.EnsureCreated();
        Reload();
    }

    public void Reload()
    {
        lock (_gate)
        {
            _entries.Clear();
            if (!File.Exists(AppPaths.KnownHostsFile))
                return;

            foreach (var line in File.ReadAllLines(AppPaths.KnownHostsFile))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                    continue;
                var parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                    _entries[parts[0]] = parts[1];
            }
        }
    }

    public TrustDecision Evaluate(string host, byte[] hostKey)
    {
        var fp = Fingerprint(hostKey);
        lock (_gate)
        {
            if (!_entries.TryGetValue(host, out var known))
                return new TrustDecision(TrustStatus.Unknown, fp);

            return string.Equals(known, fp, StringComparison.OrdinalIgnoreCase)
                ? new TrustDecision(TrustStatus.Trusted, fp)
                : new TrustDecision(TrustStatus.Changed, fp);
        }
    }

    public void Remember(string host, byte[] hostKey)
    {
        var fp = Fingerprint(hostKey);
        lock (_gate)
        {
            _entries[host] = fp;
            PersistUnlocked();
        }
    }

    private void PersistUnlocked()
    {
        AppPaths.EnsureCreated();
        var lines = _entries.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}");
        File.WriteAllLines(AppPaths.KnownHostsFile, lines);
    }

    public static string Fingerprint(byte[] hostKey)
    {
        var hash = SHA256.HashData(hostKey);
        return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
    }
}

public enum TrustStatus
{
    Trusted,
    Unknown,
    Changed
}

public readonly record struct TrustDecision(TrustStatus Status, string Fingerprint);
