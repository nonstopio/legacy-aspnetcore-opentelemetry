namespace Legacy.OpenTelemetry.Tests.Infrastructure
{
    using System;
    using System.Linq;
    using System.Text.Json;
    using Xunit;

    internal static class JsonAssert
    {
        public static void Equivalent(string expected, string actual)
        {
            using (var expectedDocument = JsonDocument.Parse(expected))
            using (var actualDocument = JsonDocument.Parse(actual))
            {
                AssertEquivalent(expectedDocument.RootElement, actualDocument.RootElement, "$");
            }
        }

        private static void AssertEquivalent(JsonElement expected, JsonElement actual, string path)
        {
            Assert.True(expected.ValueKind == actual.ValueKind,
                $"JSON kind mismatch at {path}: expected {expected.ValueKind}, actual {actual.ValueKind}.");

            switch (expected.ValueKind)
            {
                case JsonValueKind.Object:
                    var expectedProperties = expected.EnumerateObject().ToList();
                    var actualProperties = actual.EnumerateObject().ToList();
                    Assert.True(expectedProperties.Count == actualProperties.Count,
                        $"JSON property count mismatch at {path}.");
                    foreach (var property in expectedProperties)
                    {
                        Assert.True(actual.TryGetProperty(property.Name, out var actualValue),
                            $"Missing JSON property {path}.{property.Name}.");
                        AssertEquivalent(property.Value, actualValue, path + "." + property.Name);
                    }

                    break;

                case JsonValueKind.Array:
                    var expectedItems = expected.EnumerateArray().ToList();
                    var actualItems = actual.EnumerateArray().ToList();
                    Assert.True(expectedItems.Count == actualItems.Count,
                        $"JSON array length mismatch at {path}.");
                    for (var index = 0; index < expectedItems.Count; index++)
                    {
                        AssertEquivalent(expectedItems[index], actualItems[index], $"{path}[{index}]");
                    }

                    break;

                case JsonValueKind.Number:
                    if (expected.TryGetDecimal(out var expectedDecimal) && actual.TryGetDecimal(out var actualDecimal))
                    {
                        Assert.Equal(expectedDecimal, actualDecimal);
                    }
                    else
                    {
                        Assert.Equal(expected.GetDouble(), actual.GetDouble());
                    }

                    break;

                case JsonValueKind.String:
                    Assert.Equal(expected.GetString(), actual.GetString());
                    break;

                case JsonValueKind.True:
                case JsonValueKind.False:
                    Assert.Equal(expected.GetBoolean(), actual.GetBoolean());
                    break;

                case JsonValueKind.Null:
                    break;

                default:
                    throw new InvalidOperationException($"Unsupported JSON kind at {path}: {expected.ValueKind}.");
            }
        }
    }
}
