using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Fluid.Values;

/// <summary>
/// JSON converter for all FluidValue types.
/// </summary>
/// <remarks>
/// This converter can be overridden by registering a custom JsonConverter for specific FluidValue types
/// in the JsonSerializerOptions before the json filter is called.
/// </remarks>
public sealed class FluidValueJsonConverter : JsonConverter<FluidValue>
{
    /// <summary>
    /// Creates a new instance of FluidValueJsonConverter without a context.
    /// The context will be extracted from SerializableFluidValue instances.
    /// </summary>
    public FluidValueJsonConverter()
    {
    }

    public override FluidValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        throw new NotSupportedException("Deserialization of FluidValue is not supported.");
    }

    public override void Write(Utf8JsonWriter writer, FluidValue value, JsonSerializerOptions options)
    {
        TemplateContext context;
        FluidValue actualValue = value;

        if (value is SerializableFluidValue serializableValue)
        {
            context = serializableValue.Context;
            actualValue = serializableValue.InnerValue;
        }
        else
        {
            // No context available
            context = null;
        }

        // The same value can be repeated in nested arrays, so the size is checked before each of them. A UTF-16 char is
        // three UTF-8 bytes at most: this is the least the JSON can be, the json filter checks its exact length.
        context?.EnsureOutputSize((writer.BytesCommitted + writer.BytesPending) / 3);

        switch (actualValue.Type)
        {
            case FluidValues.Array:
                if (context == null)
                {
                    throw new InvalidOperationException("A TemplateContext is required to serialize FluidValue instances. Please wrap the FluidValue in a SerializableFluidValue.");
                }
                writer.WriteStartArray();
                var items = actualValue.EnumerateAsync(context).ToEnumerable();
                foreach (var item in items)
                {
                    var wrapped = SerializableFluidValue.Create(item, context);
                    JsonSerializer.Serialize<FluidValue>(writer, wrapped, options);
                }
                writer.WriteEndArray();
                break;
            case FluidValues.Boolean:
                writer.WriteBooleanValue(actualValue.ToBooleanValue(context));
                break;
            case FluidValues.Nil:
                writer.WriteNullValue();
                break;
            case FluidValues.Number:
                // Like Shopify's json filter, an integer out of the range of a long is a string, which keeps its digits
                // in JavaScript, and a float too large for a decimal has the shortest exponent form: 1e+29 for 1.0e+29.
                if (actualValue is BigNumberValue { IsIntegral: true } bigInteger)
                {
                    writer.WriteStringValue(bigInteger.ToStringValue(context));
                }
                else if (actualValue is BigNumberValue { IsInfinity: false } bigFloat)
                {
                    writer.WriteRawValue(bigFloat.ToStringValue(context).Replace(".0e", "e"), skipInputValidation: true);
                }
                else
                {
                    var number = actualValue.ToNumberValue(context);

                    if ((number > long.MaxValue || number < long.MinValue) && NumberValue.GetScale(number) == 0)
                    {
                        writer.WriteStringValue(number.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        writer.WriteNumberValue(number);
                    }
                }
                break;
            case FluidValues.Dictionary:
                if (actualValue.ToObjectValue(context) is not IFluidIndexable dict)
                {
                    writer.WriteNullValue();
                    break;
                }

                writer.WriteStartObject();
                foreach (var key in dict.Keys)
                {
                    writer.WritePropertyName(key);

                    if (dict.TryGetValue(key, out var fluidValue) && fluidValue is not null)
                    {
                        var wrapped = SerializableFluidValue.Create(fluidValue, context);
                        JsonSerializer.Serialize<FluidValue>(writer, wrapped, options);
                    }
                    else
                    {
                        writer.WriteNullValue();
                    }
                }
                writer.WriteEndObject();
                break;
            case FluidValues.Object:
                WriteObject(writer, actualValue.ToObjectValue(context), context, options);
                break;
            case FluidValues.DateTime:
                switch (actualValue.ToObjectValue(context))
                {
                    case DateTimeOffset dateTimeOffset:
                        writer.WriteStringValue(dateTimeOffset);
                        break;
                    case DateTime dateTime:
                        // A date and time without time zone, in ISO 8601 without offset: "2026-03-04T13:00:00".
                        writer.WriteStringValue(dateTime);
                        break;
                    default:
                        // A time span, a date or a time of day is written like it renders: "13:00:00", "2026-03-04".
                        writer.WriteStringValue(actualValue.ToStringValue(context));
                        break;
                }
                break;
            case FluidValues.String:
                writer.WriteStringValue(actualValue.ToStringValue(context));
                break;
            case FluidValues.Blank:
                writer.WriteStringValue(string.Empty);
                break;
            case FluidValues.Empty:
                writer.WriteStringValue(string.Empty);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static void WriteObject(Utf8JsonWriter writer, object value, TemplateContext context, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        var type = value.GetType();
        var typeInfo = options.GetTypeInfo(type);

        // Values that System.Text.Json doesn't write as a set of members, like scalars or types with a
        // custom converter, have nothing for the member access strategy to filter.
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            JsonSerializer.Serialize(writer, value, typeInfo);
            return;
        }

        if (context == null)
        {
            throw new InvalidOperationException("A TemplateContext is required to serialize FluidValue instances. Please wrap the FluidValue in a SerializableFluidValue.");
        }

        // Members are read like a template reads them, through the member access strategy, so the
        // output never contains a member the template couldn't access. System.Text.Json still
        // provides the names, the order and the ignored members.
        var strategy = context.Options.MemberAccessStrategy;
        var comparer = context.Options.ModelNamesComparer;

        writer.WriteStartObject();

        foreach (var property in typeInfo.Properties)
        {
            if (property.Get == null)
            {
                continue;
            }

            var memberName = property.AttributeProvider is MemberInfo member ? member.Name : property.Name;
            var accessor = strategy.GetAccessor(type, memberName, comparer);

            if (accessor == null)
            {
                continue;
            }

            if (property.ShouldSerialize != null && !property.ShouldSerialize(value, property.Get(value)))
            {
                continue;
            }

            var task = accessor.GetAsync(value, memberName, context);
            var memberValue = (task.IsCompletedSuccessfully ? task.Result : task.AsTask().GetAwaiter().GetResult()) ?? NilValue.Instance;

            if (memberValue.IsNil() && options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingNull)
            {
                continue;
            }

            writer.WritePropertyName(property.Name);
            JsonSerializer.Serialize<FluidValue>(writer, SerializableFluidValue.Create(memberValue, context), options);
        }

        writer.WriteEndObject();
    }
}
