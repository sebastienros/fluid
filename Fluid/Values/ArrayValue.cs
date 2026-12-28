using System.Globalization;
using System.Text.Encodings.Web;

namespace Fluid.Values
{
    public sealed class ArrayValue : FluidValue
    {
        public static readonly ArrayValue Empty = new ArrayValue([]);

        public override FluidValues Type => FluidValues.Array;

        private readonly ObjectValue _source;

        public ArrayValue(IReadOnlyList<FluidValue> values)
        {
            Values = values ?? [];
        }

        internal ArrayValue(IReadOnlyList<FluidValue> values, object source) : this(values)
        {
            _source = new ObjectValue(source);
        }

        public override bool Equals(FluidValue other)
        {
            if (other.IsNil())
            {
                return Values.Count == 0;
            }

            if (other is ArrayValue arrayValue)
            {
                if (Values.Count != arrayValue.Values.Count)
                {
                    return false;
                }

                for (var i = 0; i < Values.Count; i++)
                {
                    var item = Values[i];
                    var otherItem = arrayValue.Values[i];

                    if (!item.Equals(otherItem))
                    {
                        return false;
                    }
                }

                return true;
            }
            else if (other.Type == FluidValues.Empty)
            {
                return Values.Count == 0;
            }

            return false;
        }

        public override ValueTask<FluidValue> GetValueAsync(string name, TemplateContext context)
        {
            switch (name)
            {
                case "size":
                    return NumberValue.Create(Values.Count);

                case "first":
                    if (Values.Count > 0)
                    {
                        return Values[0];
                    }
                    break;

                case "last":
                    if (Values.Count > 0)
                    {
                        return Values[Values.Count - 1];
                    }
                    break;

                default:
                    return _source != null ? _source.GetValueAsync(name, context) : NilValue.Instance;
            }

            return NilValue.Instance;
        }

        public override ValueTask<FluidValue> GetIndexAsync(FluidValue index, TemplateContext context)
        {
            var i = (int)index.ToNumberValue();

            if (i >= 0 && i < Values.Count)
            {
                return FluidValue.Create(Values[i], context.Options);
            }

            return NilValue.Instance;
        }

        public override bool ToBooleanValue()
        {
            return true;
        }

        public override decimal ToNumberValue()
        {
            return Values.Count;
        }

        public IReadOnlyList<FluidValue> Values { get; }

        [Obsolete("WriteTo is obsolete, prefer the WriteToAsync method.")]
        public override void WriteTo(TextWriter writer, TextEncoder encoder, CultureInfo cultureInfo)
        {
            AssertWriteToParameters(writer, encoder, cultureInfo);

            // Each item writes itself, as it knows whether it has to be encoded.
            foreach (var v in Values)
            {
                v.WriteTo(writer, encoder, cultureInfo);
            }
        }

        public override async ValueTask WriteToAsync(TextWriter writer, TextEncoder encoder, CultureInfo cultureInfo)
        {
            AssertWriteToParameters(writer, encoder, cultureInfo);

            // Each item writes itself, as it knows whether it has to be encoded.
            foreach (var v in Values)
            {
                await v.WriteToAsync(writer, encoder, cultureInfo);
            }
        }

        public override string ToStringValue()
        {
            return String.Join("", Values.Select(x => x.ToStringValue()));
        }

        internal override string ToStringValue(TemplateContext context)
        {
            return Join("", Values, context);
        }

        internal static string Join(string separator, IEnumerable<FluidValue> values, TemplateContext context)
        {
            return context?.MaxOutputSize > 0
                ? JoinLimited(separator, values, context)
                : String.Join(separator, values.Select(static x => x.ToStringValue()));
        }

        // An array can contain the same string many times, so the size is checked while the values are enumerated.
        private static string JoinLimited(string separator, IEnumerable<FluidValue> values, TemplateContext context)
        {
            // There is one less separator than values.
            var size = -(long)separator.Length;

            return String.Join(separator, values.Select(x =>
            {
                var value = x.ToStringValue(context);

                size += (long)separator.Length + (value?.Length ?? 0);
                context.EnsureOutputSize(size);

                return value;
            }));
        }

        public override object ToObjectValue()
        {
            return Values.Select(x => x.ToObjectValue()).ToArray();
        }

        public override bool Contains(FluidValue value)
        {
            return Values.Contains(value);
        }

        public override IEnumerable<FluidValue> Enumerate(TemplateContext context)
        {
            return Values;
        }

        public override bool Equals(object obj)
        {
            // The is operator will return false if null
            if (obj is ArrayValue otherValue)
            {
                return Equals(otherValue);
            }

            return false;
        }

        public override int GetHashCode()
        {
            var hc = new HashCode();

            IReadOnlyList<FluidValue> values = Values;
            int count = values.Count;
            for (int i = 0; i < count; ++i)
            {
                hc.Add(values[i]);
            }

            return hc.ToHashCode();
        }
    }
}
