using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Nijirank.Features.Tracking
{
    internal static class CliArgs
    {
        public static void Only(JObject args, params string[] allowed)
        {
            foreach (var pair in args)
                if (Array.IndexOf(allowed, pair.Key) < 0) throw new ArgumentException("Unknown option " + pair.Key);
        }

        public static bool Has(JObject a, string key) => a.Property(key) != null;

        static string Scalar(JObject a, string key)
        {
            if (a[key] is not JValue value || value.Value == null)
                throw new ArgumentException("Expected a value for " + key);
            return Convert.ToString(value.Value, CultureInfo.InvariantCulture);
        }

        public static string Str(JObject a, string key, string defaultValue = null)
        {
            if (!Has(a, key)) return defaultValue ?? throw new ArgumentException("Missing " + key);
            var value = Scalar(a, key);
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Empty " + key);
            return value;
        }

        public static int Int(JObject a, string key, int? fallback = null, int min = int.MinValue, int max = int.MaxValue)
        {
            if (!Has(a, key) && fallback.HasValue) return fallback.Value;
            if (int.TryParse(Str(a, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max) return n;
            throw new ArgumentException($"{key} must be an integer in [{min}, {max}]");
        }

        public static float Num(JObject a, string key, float? fallback = null, float min = float.MinValue, float max = float.MaxValue)
        {
            if (!Has(a, key) && fallback.HasValue) return fallback.Value;
            if (float.TryParse(Str(a, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
                && float.IsFinite(n) && n >= min && n <= max) return n;
            throw new ArgumentException($"{key} must be a finite number in [{min}, {max}]");
        }

        public static bool Bool(JObject a, string key, bool? fallback = null)
        {
            if (!Has(a, key) && fallback.HasValue) return fallback.Value;
            if (bool.TryParse(Str(a, key), out bool v)) return v;
            throw new ArgumentException(key + " must be true or false");
        }
    }
}
