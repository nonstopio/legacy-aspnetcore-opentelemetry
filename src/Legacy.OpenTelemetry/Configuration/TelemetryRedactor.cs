namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;

    internal static class TelemetryRedactor
    {
        private static readonly ISet<string> SensitiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "authorization",
            "password",
            "passwd",
            "secret",
            "token",
            "access_token",
            "access-token",
            "refresh_token",
            "refresh-token",
            "client_secret",
            "client-secret",
            "api_key",
            "api-key",
            "apikey",
            "connection_string",
            "connection-string",
            "cookie",
            "set-cookie"
        };

        private static readonly Regex SensitiveTextPattern = new Regex(
            @"(?<prefix>\b(?:authorization|password|passwd|secret|token|access[_-]?token|refresh[_-]?token|client[_-]?secret|api[_-]?key|apikey|connection[_-]?string|cookie|set-cookie)\b\s*[:=]\s*)(?<value>[^\r\n,;]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        internal static bool IsSensitiveKey(string key)
        {
            return !string.IsNullOrWhiteSpace(key) && SensitiveKeys.Contains(key.Trim());
        }

        internal static string RedactText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return SensitiveTextPattern.Replace(
                value,
                match => match.Groups["prefix"].Value + "[REDACTED]");
        }
    }
}
