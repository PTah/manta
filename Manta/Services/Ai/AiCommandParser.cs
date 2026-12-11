using System.Text.RegularExpressions;

namespace Manta.Services.Ai;

public static partial class AiCommandParser
{
    public static IReadOnlyList<string> ExtractCommands(string reply)
    {
        var list = new List<string>();
        foreach (Match m in Fence().Matches(reply))
        {
            var body = m.Groups[1].Value.Replace("\r\n", "\n").Trim();
            if (string.IsNullOrWhiteSpace(body))
                continue;
            foreach (var line in body.Split('\n'))
            {
                var t = line.Trim();
                if (t.Length == 0 || t.StartsWith('#'))
                    continue;
                list.Add(t);
            }
        }

        if (list.Count == 0)
        {
            foreach (Match m in PromptLine().Matches(reply))
            {
                var cmd = m.Groups[1].Value.Trim();
                if (cmd.Length > 0)
                    list.Add(cmd);
            }
        }

        return list.Distinct(StringComparer.Ordinal).ToList();
    }

    [GeneratedRegex(@"```(?:bash|sh|shell|zsh)?\s*\n([\s\S]*?)```", RegexOptions.IgnoreCase)]
    private static partial Regex Fence();

    [GeneratedRegex(@"(?m)^[\$#]\s+(.+)$")]
    private static partial Regex PromptLine();
}
