namespace Legacy.OpenTelemetry
{
    using System;

    internal static class OtlpUrlAttributeSanitizer
    {
        public static bool TrySanitize(string key, object value, out object sanitizedValue)
        {
            sanitizedValue = value;

            if (string.Equals(key, "url.query", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!IsUrlBearingAttribute(key) || !(value is string stringValue))
            {
                return true;
            }

            sanitizedValue = StripQueryAndFragment(stringValue);
            return true;
        }

        private static bool IsUrlBearingAttribute(string key)
        {
            return string.Equals(key, "http.url", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "url.full", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "http.target", StringComparison.OrdinalIgnoreCase);
        }

        private static string StripQueryAndFragment(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            var queryIndex = value.IndexOf('?');
            var fragmentIndex = value.IndexOf('#');
            var delimiterIndex = queryIndex < 0
                ? fragmentIndex
                : fragmentIndex < 0
                    ? queryIndex
                    : Math.Min(queryIndex, fragmentIndex);

            return delimiterIndex < 0 ? value : value.Substring(0, delimiterIndex);
        }
    }
}
