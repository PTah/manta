using System.Text.RegularExpressions;

namespace Manta.Services.Ai;

public static partial class SecretRedactor
{
    public static string Redact(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var s = input;
        s = PemBlock().Replace(s, "[REDACTED_PRIVATE_KEY]");
        s = Bearer().Replace(s, "$1[REDACTED_TOKEN]");
        s = PasswordAssign().Replace(s, "$1[REDACTED]");
        s = BasicAuth().Replace(s, "$1[REDACTED]@");
        return s;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.IgnoreCase)]
    private static partial Regex PemBlock();

    [GeneratedRegex(@"(?i)(Bearer\s+|Authorization:\s*Bearer\s+)(\S+)")]
    private static partial Regex Bearer();

    [GeneratedRegex(@"(?i)((?:password|passwd|pwd|secret|token|api[_-]?key)\s*[=:]\s*)(\S+)")]
    private static partial Regex PasswordAssign();

    [GeneratedRegex(@"(?i)(://[^:/@]+:)([^@/]+)@")]
    private static partial Regex BasicAuth();
}
