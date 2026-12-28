namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using System.Text.Json;

    // Streaming OTLP AnyValue JSON encoding used by the trace exporter.
    internal static class OtlpJsonValueConverter
    {
        private const int MaximumArrayNestingDepth = 32;
        private const string CircularArrayValue = "[Circular array]";
        private const string MaximumArrayDepthExceededValue = "[Maximum array depth exceeded]";

        public static void WriteAnyValue(Utf8JsonWriter writer, object rawValue)
        {
            WriteAnyValue(
                writer,
                rawValue,
                new HashSet<Array>(ArrayReferenceComparer.Instance),
                0);
        }

        private static void WriteAnyValue(
            Utf8JsonWriter writer,
            object rawValue,
            ISet<Array> activeArrays,
            int arrayNestingDepth)
        {
            writer.WriteStartObject();
            if (rawValue == null)
            {
            }
            else if (rawValue is bool boolValue)
            {
                WriteBooleanValue(writer, boolValue);
            }
            else if (rawValue is byte[] bytesValue)
            {
                WriteBytesValue(writer, bytesValue);
            }
            else if (rawValue is Array arrayValue)
            {
                WriteArrayValue(writer, arrayValue, activeArrays, arrayNestingDepth);
            }
            else
            {
                WriteScalarOrStringValue(writer, rawValue);
            }

            writer.WriteEndObject();
        }

        private static void WriteScalarOrStringValue(Utf8JsonWriter writer, object rawValue)
        {
            if (OtlpScalarValueTypes.IsIntegral(rawValue))
            {
                WriteIntegralValue(writer, rawValue);
            }
            else if (rawValue is ulong ulongValue)
            {
                WriteUnsignedValue(writer, ulongValue);
            }
            else if (OtlpScalarValueTypes.IsFloatingPoint(rawValue))
            {
                WriteFloatingPointValue(writer, rawValue);
            }
            else if (rawValue is DateTime dateTime)
            {
                WriteDateTimeValue(writer, dateTime);
            }
            else if (rawValue is DateTimeOffset dateTimeOffset)
            {
                WriteDateTimeOffsetValue(writer, dateTimeOffset);
            }
            else
            {
                WriteStringValue(writer, Convert.ToString(rawValue, CultureInfo.InvariantCulture));
            }
        }

        private static void WriteBooleanValue(Utf8JsonWriter writer, bool value)
        {
            writer.WritePropertyName("boolValue");
            writer.WriteBooleanValue(value);
        }

        private static void WriteBytesValue(Utf8JsonWriter writer, byte[] value)
        {
            writer.WritePropertyName("bytesValue");
            writer.WriteBase64StringValue(value);
        }

        private static void WriteArrayValue(
            Utf8JsonWriter writer,
            Array value,
            ISet<Array> activeArrays,
            int arrayNestingDepth)
        {
            if (arrayNestingDepth >= MaximumArrayNestingDepth)
            {
                WriteStringValue(writer, MaximumArrayDepthExceededValue);
                return;
            }

            if (!activeArrays.Add(value))
            {
                WriteStringValue(writer, CircularArrayValue);
                return;
            }

            writer.WritePropertyName("arrayValue");
            writer.WriteStartObject();
            writer.WritePropertyName("values");
            writer.WriteStartArray();
            try
            {
                foreach (var element in value)
                {
                    WriteAnyValue(writer, element, activeArrays, arrayNestingDepth + 1);
                }
            }
            finally
            {
                activeArrays.Remove(value);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static void WriteIntegralValue(Utf8JsonWriter writer, object value)
        {
            writer.WritePropertyName("intValue");
            writer.WriteStringValue(Convert.ToInt64(value, CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteUnsignedValue(Utf8JsonWriter writer, ulong value)
        {
            writer.WritePropertyName(value <= long.MaxValue ? "intValue" : "stringValue");
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteFloatingPointValue(Utf8JsonWriter writer, object value)
        {
            writer.WritePropertyName("doubleValue");
            WriteDoubleValue(writer, Convert.ToDouble(value, CultureInfo.InvariantCulture));
        }

        private static void WriteDateTimeValue(Utf8JsonWriter writer, DateTime value)
        {
            WriteStringValue(writer, value.ToString("O", CultureInfo.InvariantCulture));
        }

        private static void WriteDateTimeOffsetValue(Utf8JsonWriter writer, DateTimeOffset value)
        {
            WriteStringValue(writer, value.ToString("O", CultureInfo.InvariantCulture));
        }

        private static void WriteStringValue(Utf8JsonWriter writer, string value)
        {
            writer.WritePropertyName("stringValue");
            writer.WriteStringValue(value);
        }

        private static void WriteDoubleValue(Utf8JsonWriter writer, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
                return;
            }

            writer.WriteNumberValue(value);
        }

        private sealed class ArrayReferenceComparer : IEqualityComparer<Array>
        {
            public static readonly ArrayReferenceComparer Instance = new ArrayReferenceComparer();

            private ArrayReferenceComparer()
            {
            }

            public bool Equals(Array x, Array y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(Array value)
            {
                return RuntimeHelpers.GetHashCode(value);
            }
        }
    }
}
