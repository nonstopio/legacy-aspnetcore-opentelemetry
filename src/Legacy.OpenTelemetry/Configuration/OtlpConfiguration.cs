namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;

    internal static class OtlpConfiguration
    {
        internal static string GetAssemblyVersion(Version version)
        {
            return version?.ToString() ?? "1.0.0";
        }

        internal static Uri TryParseEndpoint(string endpoint, bool allowInsecureHttp = false)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttps &&
                 (!allowInsecureHttp || parsed.Scheme != Uri.UriSchemeHttp)))
            {
                return null;
            }

            return new Uri(parsed.OriginalString.TrimEnd('/') + "/");
        }

        internal static IList<KeyValuePair<string, string>> ParseHeaders(string headers)
        {
            var parsedHeaders = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(headers))
            {
                return parsedHeaders;
            }

            foreach (var pair in headers.Split(','))
            {
                var separatorIndex = pair.IndexOf('=');
                if (separatorIndex <= 0)
                {
                    continue;
                }

                var key = pair.Substring(0, separatorIndex).Trim();
                var value = Uri.UnescapeDataString(pair.Substring(separatorIndex + 1).Trim());

                if (string.IsNullOrWhiteSpace(key) ||
                    ContainsControlCharacters(key) ||
                    ContainsControlCharacters(value))
                {
                    continue;
                }

                parsedHeaders.Add(new KeyValuePair<string, string>(key, value));
            }

            return parsedHeaders;
        }

        internal static void ConfigureHeaders(HttpClient client, string headers)
        {
            foreach (var header in ParseHeaders(headers))
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        private static bool ContainsControlCharacters(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
