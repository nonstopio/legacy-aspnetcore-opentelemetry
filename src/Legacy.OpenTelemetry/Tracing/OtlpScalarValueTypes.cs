namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;

    internal static class OtlpScalarValueTypes
    {
        private static readonly ISet<Type> IntegralTypes = new HashSet<Type>
        {
            typeof(byte),
            typeof(sbyte),
            typeof(short),
            typeof(ushort),
            typeof(int),
            typeof(uint),
            typeof(long)
        };

        private static readonly ISet<Type> FloatingPointTypes = new HashSet<Type>
        {
            typeof(float),
            typeof(double),
            typeof(decimal)
        };

        internal static bool IsIntegral(object value)
        {
            return value != null && IntegralTypes.Contains(value.GetType());
        }

        internal static bool IsFloatingPoint(object value)
        {
            return value != null && FloatingPointTypes.Contains(value.GetType());
        }
    }
}
