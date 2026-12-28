using Fluid.Utils;
using Parlot;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;

namespace Fluid.Values;

public sealed class StringValue : FluidValue, IEquatable<StringValue>
{
    public static readonly StringValue Empty = new StringValue("");
    public static readonly StringValue Space = new StringValue(" ");

    private static readonly StringValue[] CharToString = new StringValue[256];

    // The value of _rawRanges when no part of the text is encoded.
    private static readonly int[] AllRaw = [];

    private readonly string _value;

    // Null when the text is encoded, which is the default, and empty when it isn't. A filter that combines both kinds
    // of text sets the ranges that are not encoded, as pairs of start (inclusive) and end (exclusive) indexes.
    private readonly int[] _rawRanges;

    static StringValue()
    {
        for (var i = 0; i < CharToString.Length; ++i)
        {
            var c = (char)i;
            CharToString[i] = c == ' ' ? Space : new StringValue(c.ToString());
        }
    }

    private StringValue(string value)
    {
        _value = value;
    }

    private StringValue(string value, int[] rawRanges) : this(value)
    {
        _rawRanges = rawRanges;
    }

    /// <summary>
    /// Gets whether the string is encoded (default) or not when rendered.
    /// </summary>
    /// <remarks>
    /// A string that combines encoded and raw text, like the result of <c>append</c> on a captured string, returns
    /// <see langword="true"/>: only the raw parts are written as they are, and a custom filter that creates a new
    /// string from its text gets one that is entirely encoded.
    /// </remarks>
    public bool Encode => _rawRanges is null || _rawRanges.Length != 0;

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
    public static FluidValue Create(string s)
    {
        if (s is null)
        {
            return NilValue.Instance;
        }

        if (String.IsNullOrEmpty(s))
        {
            return Empty;
        }

        return s.Length == 1
            ? Create(s[0])
            : new StringValue(s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FluidValue Create(string s, bool encode)
    {
        if (encode)
        {
            return Create(s);
        }

        if (s is null)
        {
            return NilValue.Instance;
        }

        return new StringValue(s, AllRaw);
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

        // Built-in values are compared directly, any other value of the same kind compares itself.
        return other is StringValue s ? _value == s._value : other.Equals(this);
    }

    public override ValueTask<FluidValue> GetIndexAsync(FluidValue index, TemplateContext context)
    {
        // Indexer on string values should return nil.
        return NilValue.Instance;
    }

    // The first and last characters are code points: a surrogate pair stays together.
    internal static StringValue FirstCharacter(string value)
    {
        if (value.Length == 0)
        {
            return Empty;
        }

        return CodePoints.Width(value, 0) == 1 ? Create(value[0]) : new StringValue(value.Substring(0, 2));
    }

    internal static StringValue LastCharacter(string value)
    {
        var last = value.Length - 1;

        if (last < 0)
        {
            return Empty;
        }

        return last > 0 && char.IsLowSurrogate(value[last]) && char.IsHighSurrogate(value[last - 1])
            ? new StringValue(value.Substring(last - 1))
            : Create(value[last]);
    }

    public override ValueTask<FluidValue> GetValueAsync(string name, TemplateContext context)
    {
        return name switch
        {
            // Like Liquid, the size is in code points.
            "size" => NumberValue.Create(CodePoints.HasSurrogates(_value.AsSpan()) ? CodePoints.Count(_value) : _value.Length),
            // Like Shopify, 'first' and 'last' return the first and last characters.
            "first" => FirstCharacter(_value),
            "last" => LastCharacter(_value),
            _ => NilValue.Instance,
        };
    }

    public override bool ToBooleanValue(TemplateContext context)
    {
        return true;
    }

    public override decimal ToNumberValue(TemplateContext context)
    {
        return ParseNumber();
    }

    private decimal ParseNumber()
    {
        return ParseNumber(_value);
    }

    /// <summary>
    /// Converts a string to a number like Liquid: a decimal number such as <c>-1.5</c> is parsed as is,
    /// anything else is read like Ruby's <c>String#to_i</c>, from the leading digits, so <c>"12abc"</c>
    /// is <c>12</c>, and <c>"abc"</c> and <c>".5"</c> are <c>0</c>.
    /// </summary>
    internal static decimal ParseNumber(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        var span = value.AsSpan();
        var trimmed = TrimAsciiWhiteSpace(span);

#if NET8_0_OR_GREATER
        if (IsDecimalLiteral(trimmed) && decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
#else
        if (IsDecimalLiteral(trimmed) && decimal.TryParse(trimmed.ToString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
#endif
        {
            return d;
        }

        return ParseLeadingInteger(span);
    }

    /// <summary>
    /// Whether Liquid converts the string to a decimal number rather than an integer.
    /// </summary>
    internal static bool IsDecimalString(string value) => IsDecimalLiteral(TrimAsciiWhiteSpace(value.AsSpan()));

    /// <summary>
    /// Removes ASCII whitespace, like Ruby's <c>String#strip</c> and <c>Integer()</c>,
    /// where <c>Trim()</c> also removes Unicode spaces like U+00A0.
    /// </summary>
    internal static ReadOnlySpan<char> TrimAsciiWhiteSpace(ReadOnlySpan<char> s)
    {
        var start = 0;
        while (start < s.Length && IsAsciiWhiteSpace(s[start]))
        {
            start++;
        }

        var end = s.Length;
        while (end > start && IsAsciiWhiteSpace(s[end - 1]))
        {
            end--;
        }

        return s.Slice(start, end - start);
    }

    private static bool IsAsciiWhiteSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    // Like Liquid's /\A-?\d+\.\d+\z/: a digit is required before the point.
    private static bool IsDecimalLiteral(ReadOnlySpan<char> s)
    {
        var i = 0;

        if (i < s.Length && s[i] == '-')
        {
            i++;
        }

        var integerStart = i;
        while (i < s.Length && IsDigit(s[i]))
        {
            i++;
        }

        if (i == integerStart || i >= s.Length || s[i] != '.')
        {
            return false;
        }

        i++;

        var fractionStart = i;
        while (i < s.Length && IsDigit(s[i]))
        {
            i++;
        }

        return i > fractionStart && i == s.Length;
    }

    // Like Ruby's String#to_i: leading whitespace, an optional sign, then digits that can be separated
    // by single underscores, up to the first other character.
    private static decimal ParseLeadingInteger(ReadOnlySpan<char> s)
    {
        var i = 0;

        while (i < s.Length && s[i] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            i++;
        }

        var negative = false;
        if (i < s.Length && s[i] is '+' or '-')
        {
            negative = s[i] == '-';
            i++;
        }

        // Digits are accumulated in an ulong, which holds any 19 digits, and only then in a decimal.
        ulong small = 0;
        var digits = 0;
        decimal result = 0;
        var hasDigit = false;

        while (i < s.Length)
        {
            var c = s[i];

            if (IsDigit(c))
            {
                if (digits < 19)
                {
                    small = small * 10 + (ulong)(c - '0');
                    digits++;
                }
                else
                {
                    if (digits == 19)
                    {
                        result = small;
                        digits++;
                    }

                    // A decimal that would overflow saturates.
                    result = result <= MaxBeforeAppendingDigit ? result * 10 + (c - '0') : decimal.MaxValue;
                }

                hasDigit = true;
            }
            else if (c != '_' || !hasDigit || i + 1 >= s.Length || !IsDigit(s[i + 1]))
            {
                break;
            }

            i++;
        }

        if (digits <= 19)
        {
            result = small;
        }

        return negative ? -result : result;
    }

    private const decimal MaxBeforeAppendingDigit = (decimal.MaxValue - 9) / 10;

    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    /// <summary>
    /// Gets the string, which doesn't depend on a <see cref="TemplateContext"/>.
    /// </summary>
    internal string Value => _value;

    public override string ToStringValue(TemplateContext context)
    {
        return _value;
    }

    public override ValueTask WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        AssertWriteToParameters(output, encoder, context);
        if (string.IsNullOrEmpty(_value))
        {
            return default;
        }

        if (_rawRanges is null)
        {
            output.Write(encoder, _value);
        }
        else if (_rawRanges.Length == 0)
        {
            output.Write(_value);
        }
        else
        {
            WriteRanges(output, encoder);
        }

        return default;
    }

    private void WriteRanges(IFluidOutput output, TextEncoder encoder)
    {
        var position = 0;

        for (var i = 0; i < _rawRanges.Length; i += 2)
        {
            var start = _rawRanges[i];
            var end = _rawRanges[i + 1];

            output.Write(encoder, _value.AsSpan(position, start - position));
            output.Write(_value.AsSpan(start, end - start));
            position = end;
        }

        output.Write(encoder, _value.AsSpan(position));
    }

    public override object ToObjectValue(TemplateContext context)
    {
        return _value;
    }

    public override ValueTask<bool> ContainsAsync(FluidValue value, TemplateContext context)
    {
        return new ValueTask<bool>(_value.Contains(value.ToStringValue(context)));
    }

    public override async IAsyncEnumerable<FluidValue> EnumerateAsync(TemplateContext context)
    {
        yield return this;
        await Task.CompletedTask;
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
