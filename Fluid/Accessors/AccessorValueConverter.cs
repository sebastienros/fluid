using Fluid.Utils;
using Fluid.Values;

namespace Fluid.Accessors;

internal static class AccessorValueConverter
{
    public static FluidValue Convert(object value, TypeCode typeCode, bool isEnum, TemplateOptions options)
    {
        if (value == null)
        {
            return null;
        }

        if (isEnum || options.HasValueConverters)
        {
            return FluidValue.Create(value, options);
        }

        return typeCode switch
        {
            TypeCode.Boolean => (bool)value ? BooleanValue.True : BooleanValue.False,
            TypeCode.Byte => NumberValue.Create((byte)value),
            TypeCode.UInt16 => NumberValue.Create((ushort)value),
            TypeCode.UInt32 => NumberValue.Create((uint)value),
            TypeCode.SByte => NumberValue.Create((sbyte)value),
            TypeCode.Int16 => NumberValue.Create((short)value),
            TypeCode.Int32 => NumberValue.Create((int)value),
            TypeCode.UInt64 => NumberValue.Create((ulong)value),
            TypeCode.Int64 => NumberValue.Create((long)value),
            TypeCode.Double => NumberConversions.CreateNumber((double)value),
            TypeCode.Single => NumberConversions.CreateNumber((float)value),
            TypeCode.Decimal => NumberValue.Create((decimal)value),
            TypeCode.DateTime => PlainDateTimeValue.FromDateTime((DateTime)value),
            TypeCode.String => StringValue.Create((string)value),
            _ => FluidValue.Create(value, options),
        };
    }
}
