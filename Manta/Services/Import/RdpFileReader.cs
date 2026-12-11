using System.Text.RegularExpressions;
using Manta.Models;

namespace Manta.Services.Import;

public static class RdpFileReader
{
    public static ConnectionProfile? TryParse(string path)
    {
        if (!File.Exists(path))
            return null;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            // key:type:value  — type = s|i|b
            var m = Regex.Match(line, @"^([^:]+):([sib]):(.*)$");
            if (!m.Success)
                continue;
            map[m.Groups[1].Value.Trim()] = m.Groups[3].Value;
        }

        if (!map.TryGetValue("full address", out var address) || string.IsNullOrWhiteSpace(address))
            return null;

        var host = address.Trim();
        var port = 3389;
        var colon = host.LastIndexOf(':');
        if (colon > 0 && int.TryParse(host[(colon + 1)..], out var p) && p is > 0 and <= 65535)
        {
            port = p;
            host = host[..colon];
        }

        map.TryGetValue("username", out var user);
        if (string.IsNullOrWhiteSpace(user))
            user = Environment.UserName;

        var name = Path.GetFileNameWithoutExtension(path);
        if (map.TryGetValue("gatewayhostname", out var gw) && !string.IsNullOrWhiteSpace(gw))
            name = $"{name} ({host})";

        return new ConnectionProfile
        {
            Name = name,
            Kind = ConnectionKind.Rdp,
            Host = host,
            Port = port,
            Username = user.Trim(),
            Auth = AuthKind.Password,
            RdpRedirectClipboard = !map.TryGetValue("redirectclipboard", out var clip) || clip != "0",
            RdpRedirectDrives = map.TryGetValue("drivestoredirect", out var drives) && !string.IsNullOrWhiteSpace(drives)
        };
    }
}
