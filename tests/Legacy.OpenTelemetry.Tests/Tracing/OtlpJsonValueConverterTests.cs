namespace Legacy.OpenTelemetry.Exporter.Tests
{
    using Legacy.OpenTelemetry.Tests.Infrastructure;
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.Json;
    using Xunit;

    public sealed class OtlpJsonValueConverterTests
    {
        [Fact]
        public void ScalarTypeClassification_HandlesNullAndSupportedTypes()
        {
            Assert.False(OtlpScalarValueTypes.IsIntegral(null));
            Assert.True(OtlpScalarValueTypes.IsIntegral(42));
            Assert.False(OtlpScalarValueTypes.IsFloatingPoint(null));
            Assert.True(OtlpScalarValueTypes.IsFloatingPoint(1.5));
        }

        [Theory]
        [InlineData(null, "{}")]
        [InlineData(true, "{\"boolValue\":true}")]
        [InlineData(42, "{\"intValue\":\"42\"}")]
        [InlineData(1.5, "{\"doubleValue\":1.5}")]
        [InlineData("text", "{\"stringValue\":\"text\"}")]
        public void WriteAnyValue_EncodesScalarValues(object value, string expected)
        {
            JsonAssert.Equivalent(expected, Serialize(value));
        }

        [Fact]
        public void WriteAnyValue_EncodesBytesAndUnsignedBoundaries()
        {
            JsonAssert.Equivalent("{\"bytesValue\":\"AQID\"}", Serialize(new byte[] { 1, 2, 3 }));
            JsonAssert.Equivalent("{\"intValue\":\"9223372036854775807\"}", Serialize((ulong)long.MaxValue));
            JsonAssert.Equivalent("{\"stringValue\":\"18446744073709551615\"}", Serialize(ulong.MaxValue));
        }

        [Fact]
        public void WriteAnyValue_EncodesEveryIntegralTypeAsAnInt64String()
        {
            var values = new object[] { (byte)1, (sbyte)-2, (short)-3, (ushort)4, -5, (uint)6, (long)-7 };

            foreach (var value in values)
            {
                using (var document = JsonDocument.Parse(Serialize(value)))
                {
                    Assert.Equal(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                        document.RootElement.GetProperty("intValue").GetString());
                }
            }
        }

        [Theory]
        [InlineData(double.NaN, "NaN")]
        [InlineData(double.PositiveInfinity, "Infinity")]
        [InlineData(double.NegativeInfinity, "-Infinity")]
        public void WriteAnyValue_PreservesNonFiniteNumbersAsStrings(double value, string expected)
        {
            using (var document = JsonDocument.Parse(Serialize(value)))
            {
                Assert.Equal(expected, document.RootElement.GetProperty("doubleValue").GetString());
            }
        }

        [Fact]
        public void WriteAnyValue_PreservesEscapedAndUnicodeStrings()
        {
            const string value = "quotes: \" slash: \\ newline:\n unicode: नमस्ते";

            using (var document = JsonDocument.Parse(Serialize(value)))
            {
                Assert.Equal(value, document.RootElement.GetProperty("stringValue").GetString());
            }
        }

        [Fact]
        public void WriteAnyValue_EncodesDatesInvariantly()
        {
            var dateTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var offset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(5.5));

            Assert.Equal("2026-01-02T03:04:05.0000000Z", ReadStringValue(dateTime));
            Assert.Equal("2026-01-02T03:04:05.0000000+05:30", ReadStringValue(offset));
        }

        [Fact]
        public void WriteAnyValue_EncodesNestedArrays()
        {
            var json = Serialize(new object[] { 1, "two", new[] { true } });

            Assert.Contains("arrayValue", json);
            Assert.Contains("\"intValue\":\"1\"", json);
            Assert.Contains("\"stringValue\":\"two\"", json);
            Assert.Contains("\"boolValue\":true", json);
        }

        [Fact]
        public void WriteAnyValue_HandlesCircularArrays()
        {
            var array = new object[1];
            array[0] = array;

            Assert.Contains("[Circular array]", Serialize(array));
        }

        [Fact]
        public void WriteAnyValue_LimitsArrayDepth()
        {
            object value = "leaf";
            for (var index = 0; index < 33; index++)
            {
                value = new[] { value };
            }

            Assert.Contains("[Maximum array depth exceeded]", Serialize(value));
        }

        private static string Serialize(object value)
        {
            using (var stream = new MemoryStream())
            using (var writer = new Utf8JsonWriter(stream))
            {
                OtlpJsonValueConverter.WriteAnyValue(writer, value);
                writer.Flush();
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static string ReadStringValue(object value)
        {
            using (var document = JsonDocument.Parse(Serialize(value)))
            {
                return document.RootElement.GetProperty("stringValue").GetString();
            }
        }
    }
}
