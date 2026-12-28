using Fluid.Utils;
using Parlot;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;

namespace Fluid.Values
{
    public sealed class StringValue : FluidValue, IEquatable<StringValue>
    {
        public static readonly StringValue Empty = new StringValue("");

        private static readonly StringValue[] CharToString = new StringValue[256];

        // The value of _rawRanges when no part of the text is encoded.
        private static readonly int[] AllRaw = [];

        private readonly string _value;

        // Null when the text is encoded, which is the default, and empty when it isn't. A filter that combines both kinds
        // of text sets the ranges that are not encoded, as pairs of start (inclusive) and end (exclusive) indexes.
        private int[] _rawRanges;

        static StringValue()
        {
            for (var i = 0; i < CharToString.Length; ++i)
            {
                var c = (char)i;
                CharToString[i] = new StringValue(c.ToString());
            }
        }

        public StringValue(string value)
        {
            // Returns a StringValue instance and not NilValue since this is what is asked for.
            // However FluidValue.Create(null) returns NilValue.

            _value = value ?? NilValue.Instance.ToStringValue();
        }

        public StringValue(string value, bool encode) : this(value)
        {
            Encode = encode;
        }

        private StringValue(string value, int[] rawRanges) : this(value)
        {
            _rawRanges = rawRanges;
        }

        /// <summary>
        /// Gets or sets whether the string is encoded (default) or not when rendered.
        /// </summary>
        /// <remarks>
        /// A string that combines encoded and raw text, like the result of <c>append</c> on a captured string, returns
        /// <see langword="true"/>: only the raw parts are written as they are, and a custom filter that creates a new
        /// string from its text gets one that is entirely encoded.
        /// </remarks>
        public bool Encode
        {
            get => _rawRanges is null || _rawRanges.Length != 0;
            set => _rawRanges = value ? null : AllRaw;
        }

        /// <summary>
        /// Gets the ranges that are not encoded: null for none, empty for the whole string, or pairs of start and end indexes.
        /// </summary>
        internal int[] RawRanges => _rawRanges;

        public override FluidValues Type => FluidValues.String;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static StringValue Create(char c)
        {
            var temp = CharToString;
            if ((uint)c < (uint)temp.Length)
            {
                return temp[c];
            }
            return new StringValue(c.ToString());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static StringValue Create(string s)
        {
            if (String.IsNullOrEmpty(s))
            {
                return Empty;
            }

            return s.Length == 1
                ? Create(s[0])
                : new StringValue(s);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static StringValue Create(string s, bool encode)
        {
            return new StringValue(s, encode);
        }

        /// <summary>
        /// Creates a string whose text is encoded except for some ranges, see <see cref="RawRangesBuilder"/>.
        /// </summary>
        internal static StringValue CreateWithRawRanges(string s, int[] rawRanges) => new StringValue(s, rawRanges);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static StringValue Create(in TextSpan span)
        {
            if (span.Length == 0)
            {
                return Empty;
            }

            return span.Length == 1
                ? Create(span.Buffer[span.Offset])
                : new StringValue(span.ToString());
        }

        public override bool Equals(FluidValue other)
        {
            // Delegating special cases to other types
            if (other == BlankValue.Instance || other == NilValue.Instance || other == EmptyValue.Instance)
            {
                return other.Equals(this);
            }

            if (other.Type != FluidValues.String)
            {
                return false;
            }

            return _value == other.ToStringValue();
        }

        public override ValueTask<FluidValue> GetIndexAsync(FluidValue index, TemplateContext context)
        {
            // Indexer on string values should return nil.
            return NilValue.Instance;
        }

        public override ValueTask<FluidValue> GetValueAsync(string name, TemplateContext context)
        {
            return name switch
            {
                "size" => NumberValue.Create(_value.Length),
                "first" => _value.Length > 0 ? Create(_value[0]) : NilValue.Instance,
                "last" => _value.Length > 0 ? Create(_value[^1]) : NilValue.Instance,
                _ => NilValue.Instance,
            };
        }

        public override bool ToBooleanValue()
        {
            return true;
        }

        public override decimal ToNumberValue()
        {
            if (_value == "")
            {
                return 0;
            }

            if (decimal.TryParse(_value, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
            {
                return d;
            }

            return 0;
        }

        public override string ToStringValue()
        {
            return _value;
        }

        [Obsolete("WriteTo is obsolete, prefer the WriteToAsync method.")]
        public override void WriteTo(TextWriter writer, TextEncoder encoder, CultureInfo cultureInfo)
        {
            AssertWriteToParameters(writer, encoder, cultureInfo);
            if (string.IsNullOrEmpty(_value))
            {
                return;
            }

            writer.Write(GetOutput(encoder));
        }

        private string GetOutput(TextEncoder encoder)
        {
            if (_rawRanges is null)
            {
                // perf: Don't use this overload
                // encoder.Encode(writer, _value);

                // Use a transient string instead of calling
                // encoder.Encode(TextWriter) since it would
                // call writer.Write on each char if the string
                // has even a single char to encode
                return encoder.Encode(_value);
            }

            return _rawRanges.Length == 0 ? _value : EncodeRanges(encoder);
        }

        private string EncodeRanges(TextEncoder encoder)
        {
            using var pooled = StringBuilderPool.GetInstance();
            var builder = pooled.Builder;
            var position = 0;

            for (var i = 0; i < _rawRanges.Length; i += 2)
            {
                var start = _rawRanges[i];
                var end = _rawRanges[i + 1];

                if (start > position)
                {
                    builder.Append(encoder.Encode(_value.Substring(position, start - position)));
                }

                builder.Append(_value, start, end - start);
                position = end;
            }

            if (position < _value.Length)
            {
                builder.Append(encoder.Encode(_value.Substring(position)));
            }

            return builder.ToString();
        }

        public override ValueTask WriteToAsync(TextWriter writer, TextEncoder encoder, CultureInfo cultureInfo)
        {
            AssertWriteToParameters(writer, encoder, cultureInfo);
            if (string.IsNullOrEmpty(_value))
            {
                return default;
            }

            var task = writer.WriteAsync(GetOutput(encoder));

            if (task.IsCompletedSuccessfully())
            {
                return default;
            }

            return Awaited(task);

            static async ValueTask Awaited(Task t)
            {
                await t;
                return;
            }
        }

        public override object ToObjectValue()
        {
            return _value;
        }

        public override bool Contains(FluidValue value)
        {
            return _value.Contains(value.ToStringValue());
        }

        public override IEnumerable<FluidValue> Enumerate(TemplateContext context)
        {
            yield return this;
        }

        public override bool Equals(object obj)
        {
            return obj is StringValue s && Equals(s);
        }

        public bool Equals(StringValue other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return _value == other._value;
        }

        public override int GetHashCode()
        {
            return _value.GetHashCode();
        }
    }
}
