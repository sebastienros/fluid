using Fluid.Utils;
using Fluid.Values;
using System.Buffers;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Fluid.Filters;

public static class MiscFilters
{
    public static FilterCollection WithMiscFilters(this FilterCollection filters)
    {
        filters.AddFilter("default", Default);
        filters.AddFilter("date", Date);
        filters.AddFilter("raw", Raw);
        filters.AddFilter("compact", Compact);
        filters.AddFilter("url_encode", UrlEncode);
        filters.AddFilter("url_decode", UrlDecode);
        filters.AddFilter("base64_encode", Base64Encode);
        filters.AddFilter("base64_decode", Base64Decode);
        filters.AddFilter("base64_url_safe_encode", Base64UrlSafeEncode);
        filters.AddFilter("base64_url_safe_decode", Base64UrlSafeDecode);
        filters.AddFilter("strip_html", StripHtml);
        filters.AddFilter("escape", Escape);
        filters.AddFilter("h", Escape);
        filters.AddFilter("escape_once", EscapeOnce);
        filters.AddFilter("handle", Handleize);
        filters.AddFilter("handleize", Handleize);
        filters.AddFilter("json", Json);
        filters.AddFilter("time_zone", ChangeTimeZone);

        filters.AddFilter("format_number", FormatNumber);
        filters.AddFilter("format_string", FormatString);
        filters.AddFilter("format_date", FormatDate);

        filters.AddFilter("md5", MD5);
        filters.AddFilter("sha1", Sha1);
        filters.AddFilter("sha256", Sha256);
        filters.AddFilter("hmac_sha1", HmacSha1);
        filters.AddFilter("hmac_sha256", HmacSha256);

        return filters;
    }

    /// <summary>
    /// Converts a text to a handle like Shopify: "Health potion" is "health-potion".
    /// </summary>
    public static ValueTask<FluidValue> Handleize(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("handleize", expected: 0, arguments);

        var value = input.ToStringValue(context);

        return StringValue.Create(context.EnsureOutputSize(ShopifyHandle.Create(value), value));
    }

    public static ValueTask<FluidValue> Default(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("default", min: 0, max: 2, arguments);

        if (arguments.Count == 0)
        {
            // When called with no arguments, return empty string for nil/false/empty
            if (input.IsNil() || input == BooleanValue.False || EmptyValue.Instance.Equals(input))
            {
                return StringValue.Empty;
            }
            return input;
        }

        // Like Liquid, any truthy allow_false allows false.
        var falseCheck = arguments.HasNamed("allow_false") && arguments["allow_false"].ToBooleanValue(context);

        if (falseCheck)
        {
            if (input.IsNil() || EmptyValue.Instance.Equals(input))
            {
                return arguments.GetFirstPositional();
            }
        }
        else
        {
            if (input.IsNil() || input == BooleanValue.False || EmptyValue.Instance.Equals(input))
            {
                return arguments.GetFirstPositional();
            }
        }

        return input;
    }

    public static ValueTask<FluidValue> Raw(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("raw", expected: 0, arguments);

        var stringValue = StringValue.Create(input.ToStringValue(context), false);

        return stringValue;
    }

    public static async ValueTask<FluidValue> Compact(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("compact", min: 0, max: 1, arguments);

        var member = arguments.At(0);

        if (input.Type != FluidValues.Array && member.IsNil())
        {
            return input.IsNil() ? ArrayValue.Empty : ArrayValue.Create([input]);
        }

        var compacted = new List<FluidValue>();
        await foreach (var value in ArrayFilters.EnumerateInputAsync(input, context))
        {
            if (member.IsNil())
            {
                if (value.IsNil())
                {
                    continue;
                }
            }
            // Like Liquid, an item that can't be indexed (nil, a boolean, a float) makes the filter return nil.
            else if (!ArrayFilters.IsIndexable(value, context))
            {
                return NilValue.Instance;
            }
            else if ((await ArrayFilters.GetPropertyAsync(value, member, context)).IsNil())
            {
                continue;
            }

            compacted.Add(value);
        }

        return ArrayValue.Create(compacted);
    }

    public static ValueTask<FluidValue> UrlEncode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("url_encode", expected: 0, arguments);

        // Like Liquid, nil stays nil.
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        var value = input.ToStringValue(context);

        return StringValue.Create(context.EnsureOutputSize(UrlEncode(value), value));
    }

    /// <summary>
    /// Encodes like Ruby's <c>CGI.escape</c>, which Liquid uses: only letters, digits and <c>_ . - ~</c> are kept,
    /// a space is a <c>+</c> and any other UTF-8 byte is percent-encoded.
    /// </summary>
    private static string UrlEncode(string value)
    {
        var i = 0;
        while (i < value.Length && IsUrlUnreserved(value[i]))
        {
            i++;
        }

        if (i == value.Length)
        {
            return value;
        }

        const string hex = "0123456789ABCDEF";
        var bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder(bytes.Length + 16);

        foreach (var b in bytes)
        {
            var c = (char)b;
            if (b < 0x80 && IsUrlUnreserved(c))
            {
                builder.Append(c);
            }
            else if (c == ' ')
            {
                builder.Append('+');
            }
            else
            {
                builder.Append('%').Append(hex[b >> 4]).Append(hex[b & 0xF]);
            }
        }

        return builder.ToString();

        static bool IsUrlUnreserved(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c is '_' or '.' or '-' or '~';
    }

    public static ValueTask<FluidValue> UrlDecode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("url_decode", expected: 0, arguments);

        // Like Liquid, nil stays nil.
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        return StringValue.Create(WebUtility.UrlDecode(input.ToStringValue(context)));
    }

    // Like Liquid, whose base64_decode returns a binary string when the bytes aren't UTF-8, base64_encode
    // gets back the bytes of a decoded value. The value itself holds the text with U+FFFD for the invalid bytes.
    private static readonly ConditionalWeakTable<FluidValue, byte[]> DecodedBytes = new();
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static FluidValue CreateDecodedValue(byte[] bytes)
    {
        try
        {
            return StringValue.Create(StrictUtf8.GetString(bytes));
        }
        catch (DecoderFallbackException)
        {
        }

        // Not a cached instance: the text has at least one U+FFFD.
        var value = StringValue.Create(Encoding.UTF8.GetString(bytes));
        DecodedBytes.Add(value, bytes);
        return value;
    }

    private static byte[] GetEncodedBytes(FluidValue input, string value)
    {
        return input is StringValue && DecodedBytes.TryGetValue(input, out var bytes) ? bytes : Encoding.UTF8.GetBytes(value);
    }

    public static ValueTask<FluidValue> Base64Encode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("base64_encode", expected: 0, arguments);

        var value = input.ToStringValue(context);

        if (String.IsNullOrEmpty(value))
        {
            return StringValue.Empty;
        }

        var bytes = GetEncodedBytes(input, value);
        context.EnsureOutputSize(4L * ((bytes.Length + 2L) / 3L));
        return StringValue.Create(Convert.ToBase64String(bytes));
    }

    public static ValueTask<FluidValue> Base64Decode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("base64_decode", expected: 0, arguments);

        var value = input.ToStringValue(context);

        if (String.IsNullOrEmpty(value))
        {
            return StringValue.Empty;
        }

        byte[] bytes;

        try
        {
            bytes = Convert.FromBase64String(value);
        }
        catch (FormatException e)
        {
            throw new LiquidException("invalid base64 provided to base64_decode", e);
        }

        return CreateDecodedValue(bytes);
    }

    public static ValueTask<FluidValue> Base64UrlSafeEncode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("base64_url_safe_encode", expected: 0, arguments);

        var value = input.ToStringValue(context);
        if (String.IsNullOrEmpty(value))
        {
            return StringValue.Empty;
        }
        else
        {
            var bytes = GetEncodedBytes(input, value);
            context.EnsureOutputSize(((4L * bytes.Length) + 2L) / 3L);
            var encodedBase64StringBuilder = new StringBuilder(Convert.ToBase64String(bytes));

            encodedBase64StringBuilder.Replace('+', '-');
            encodedBase64StringBuilder.Replace('/', '_');

            if (encodedBase64StringBuilder[^1] == '=')
            {
                if (encodedBase64StringBuilder[^2] == '=')
                {
                    encodedBase64StringBuilder.Length -= 2;
                }
                else
                {
                    encodedBase64StringBuilder.Length--;
                }
            }

            return StringValue.Create(encodedBase64StringBuilder.ToString());
        }
    }

    public static ValueTask<FluidValue> Base64UrlSafeDecode(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("base64_url_safe_decode", expected: 0, arguments);

        if (input is not StringValue and not NilValue and not UndefinedValue)
        {
            throw new LiquidException("base64_url_safe_decode expects a string");
        }

        var value = input.ToStringValue(context);
        if (String.IsNullOrEmpty(value))
        {
            return StringValue.Empty;
        }
        else
        {
            var paddingCharsToAdd = (value.Length % 4) switch
            {
                0 => 0,
                2 => 2,
                3 => 1,
                _ => -1
            };

            if (paddingCharsToAdd == -1)
            {
                return StringValue.Empty;
            }

            var encodedBase64StringBuilder = new StringBuilder(value);
            encodedBase64StringBuilder.Replace('-', '+');
            encodedBase64StringBuilder.Replace('_', '/');

            // Add the padding characters back.
            for (; paddingCharsToAdd > 0; paddingCharsToAdd--)
            {
                encodedBase64StringBuilder.Append('=');
            }

            try
            {
                return CreateDecodedValue(Convert.FromBase64String(encodedBase64StringBuilder.ToString()));
            }
            catch
            {
                return StringValue.Empty;
            }
        }
    }

    public static ValueTask<FluidValue> StripHtml(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("strip_html", expected: 0, arguments);

        var html = input.ToStringValue(context);
        if (String.IsNullOrEmpty(html) || html.IndexOf('<') < 0)
        {
            return StringValue.Create(html ?? "");
        }

        // Like Liquid: first remove the <script...</script>, <!--...--> and <style...</style> blocks
        // (case-sensitive, shortest match), then any <...> tag. A '<' without a later '>' is kept.
        var withoutBlocks = new StringBuilder(html.Length);
        var i = 0;
        while (i < html.Length)
        {
            var c = html[i];
            if (c == '<')
            {
                var end = FindBlockEnd(html, i, "<script", "</script>");
                if (end < 0) end = FindBlockEnd(html, i, "<!--", "-->");
                if (end < 0) end = FindBlockEnd(html, i, "<style", "</style>");

                if (end >= 0)
                {
                    i = end;
                    continue;
                }
            }

            withoutBlocks.Append(c);
            i++;
        }

        var text = withoutBlocks.ToString();
        var result = new StringBuilder(text.Length);
        i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '<')
            {
                var close = text.IndexOf('>', i + 1);
                if (close >= 0)
                {
                    i = close + 1;
                    continue;
                }
            }

            result.Append(c);
            i++;
        }

        return StringValue.Create(result.ToString());

        // The index after the block starting at start, or -1 when there is no such block.
        static int FindBlockEnd(string html, int start, string open, string close)
        {
            if (string.CompareOrdinal(html, start, open, 0, open.Length) != 0)
            {
                return -1;
            }

            var end = html.IndexOf(close, start + open.Length, StringComparison.Ordinal);
            return end < 0 ? -1 : end + close.Length;
        }
    }

    public static ValueTask<FluidValue> Escape(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("escape", expected: 0, arguments);

        // Like Liquid, nil stays nil (escape_once returns an empty string).
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        var value = input.ToStringValue(context);

        return StringValue.Create(context.EnsureOutputSize(EscapeHtml(value, once: false), value), encode: false);
    }

    public static ValueTask<FluidValue> EscapeOnce(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("escape", expected: 0, arguments);

        var value = input.ToStringValue(context);

        return StringValue.Create(context.EnsureOutputSize(EscapeHtml(value, once: true), value), encode: false);
    }

    // Like Liquid (CGI.escapeHTML), only & < > " and ' are escaped; other characters, such as
    // accented letters, are kept as they are. With once, an & that starts a named or decimal
    // character reference is kept, as Liquid's /&(?!([a-zA-Z]+|(#\d+));)/ does.
    private static string EscapeHtml(string value, bool once)
    {
        var first = IndexOfHtmlSpecialChar(value.AsSpan());
        if (first < 0)
        {
            return value;
        }

        var result = value.Length < 200
            ? new ValueStringBuilder(stackalloc char[256])
            : new ValueStringBuilder(value.Length + 16);

        result.Append(value.AsSpan(0, first));

        for (var i = first; i < value.Length; i++)
        {
            var c = value[i];

            // All the special characters are below '>', so most characters skip the switch.
            if (c > '>')
            {
                result.Append(c);
                continue;
            }

            // Append(string) only inlines one-character strings, so the replacements are copied
            // into an AppendSpan slot, which inlines and copies a constant length.
            switch (c)
            {
                case '&' when !once || !IsCharacterReference(value.AsSpan(i + 1)):
                    "&amp;".AsSpan().CopyTo(result.AppendSpan(5));
                    break;
                case '<':
                    "&lt;".AsSpan().CopyTo(result.AppendSpan(4));
                    break;
                case '>':
                    "&gt;".AsSpan().CopyTo(result.AppendSpan(4));
                    break;
                case '"':
                    "&quot;".AsSpan().CopyTo(result.AppendSpan(6));
                    break;
                case '\'':
                    "&#39;".AsSpan().CopyTo(result.AppendSpan(5));
                    break;
                default:
                    result.Append(c);
                    break;
            }
        }

        return result.ToString();
    }

#if NET8_0_OR_GREATER
    private static readonly SearchValues<char> HtmlSpecialChars = SearchValues.Create("&<>\"'");

    private static int IndexOfHtmlSpecialChar(ReadOnlySpan<char> value) => value.IndexOfAny(HtmlSpecialChars);
#else
    private static int IndexOfHtmlSpecialChar(ReadOnlySpan<char> value) => value.IndexOfAny("&<>\"'".AsSpan());
#endif

    private static bool IsCharacterReference(ReadOnlySpan<char> value)
    {
        var numeric = value.Length > 0 && value[0] == '#';
        var start = numeric ? 1 : 0;
        var i = start;

        while (i < value.Length && (numeric ? value[i] is >= '0' and <= '9' : value[i] is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
        {
            i++;
        }

        return i > start && i < value.Length && value[i] == ';';
    }

    public static ValueTask<FluidValue> ChangeTimeZone(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("timezone", min: 0, max: 1, arguments);

        if (!input.TryGetDateTimeInput(context, out var value))
        {
            return NilValue.Instance;
        }

        if (arguments.At(0).IsNil())
        {
            return NilValue.Instance;
        }

        var timeZone = arguments.At(0).ToStringValue(context);

        TimeZoneInfo timeZoneInfo;

        if (String.Equals(timeZone, "local", StringComparison.OrdinalIgnoreCase))
        {
            timeZoneInfo = context.TimeZone;
        }
        else
        {
            try
            {
                timeZoneInfo = context.Options.TimeZoneResolver(timeZone);
            }
            catch (TimeZoneNotFoundException)
            {
                return DateTimeValue.Create(value);
            }
            catch (InvalidTimeZoneException)
            {
                return DateTimeValue.Create(value);
            }
        }

        var result = TimeZoneInfo.ConvertTime(value, timeZoneInfo);
        return DateTimeValue.Create(result, timeZoneInfo);
    }

    // https://docs.ruby-lang.org/en/master/strftime_formatting_rdoc.html
    public static ValueTask<FluidValue> Date(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("date", min: 0, max: 1, arguments);

        // Like Liquid, an empty or nil format returns the input unchanged.
        if (arguments.Count > 0 && string.IsNullOrEmpty(arguments.At(0).ToStringValue(context)))
        {
            return input;
        }

        if (!input.TryGetDateTimeInput(context, out var value, out var zone))
        {
            // return input unchanged if it can't be parsed as a date
            return input;
        }

        if (arguments.At(0).IsNil())
        {
            // An absent format argument returns the input parsed as date
            return DateTimeValue.Create(value);
        }

        var format = arguments.At(0).ToStringValue(context);

        var result = new ValueStringBuilder(stackalloc char[128]);

        Strftime.Format(value, zone, format, context, ref result);
        context.EnsureOutputSize(result.Length);

        return StringValue.Create(result.ToString());
    }

    public static ValueTask<FluidValue> FormatDate(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("format_date", min: 0, max: 2, arguments);

        if (!input.TryGetDateTimeInput(context, out var value))
        {
            return NilValue.Instance;
        }

        if (arguments.At(0).IsNil())
        {
            return NilValue.Instance;
        }

        var format = arguments.At(0).ToStringValue(context);

        var culture = context.CultureInfo;

        if (!arguments.At(1).IsNil())
        {
            culture = GetSpecificCulture(arguments.At(1).ToStringValue(context)) ?? context.CultureInfo;
        }

        var result = value.ToString(format, culture);
        context.EnsureOutputSize(result.Length);

        return StringValue.Create(result);
    }

    public static ValueTask<FluidValue> Json(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        // Wrap the input in a SerializableFluidValue to provide the context to the JSON converter
        var serializableValue = SerializableFluidValue.Create(input, context);

        // Cast to FluidValue to ensure the converter from the base class is used
        var json = JsonSerializer.Serialize<FluidValue>(serializableValue, context.JsonSerializerOptions);
        context.EnsureOutputSize(json.Length);
        return StringValue.Create(json);
    }

    public static ValueTask<FluidValue> FormatNumber(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        if (arguments.At(0).IsNil())
        {
            return NilValue.Instance;
        }

        var format = arguments.At(0).ToStringValue(context);

        var culture = context.CultureInfo;

        if (!arguments.At(1).IsNil())
        {
            culture = GetSpecificCulture(arguments.At(1).ToStringValue(context)) ?? context.CultureInfo;
        }

        EnsurePrecision(format, context);

        var result = input.ToNumberValue(context).ToString(format, culture);
        context.EnsureOutputSize(result.Length);

        return StringValue.Create(result);
    }

    public static ValueTask<FluidValue> FormatString(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        var format = input.ToStringValue(context);

        var culture = context.CultureInfo;

        if (arguments.HasNamed("culture"))
        {
            culture = GetSpecificCulture(arguments["culture"].ToStringValue(context)) ?? context.CultureInfo;
        }

        var parameters = arguments.ValuesToObjectArray(context);

        if (context.MaxOutputSize <= 0)
        {
            return StringValue.Create(string.Format(culture, format, parameters));
        }

        // An alignment ({0,100000}) or a repeated item can make the result much longer than the format. The builder
        // throws before it grows beyond its maximum capacity.
        var formatter = new LimitedFormatter(culture, context);
        var builder = new StringBuilder(0, context.MaxOutputSize);

        try
        {
            builder.AppendFormat(formatter, format, parameters);
        }
        catch (ArgumentOutOfRangeException) when (!formatter.IsFormatting)
        {
            ExceptionHelper.ThrowMaximumOutputSizeException(context.MaxOutputSize);
        }

        context.EnsureOutputSize(builder.Length);

        return StringValue.Create(builder.ToString());
    }

    /// <summary>
    /// Formats the arguments of a composite format with a culture, after checking the precision of their formats.
    /// </summary>
    private sealed class LimitedFormatter(CultureInfo culture, TemplateContext context) : IFormatProvider, ICustomFormatter
    {
        /// <summary>
        /// Whether an argument is being formatted, to tell its exceptions from the ones of the builder.
        /// </summary>
        public bool IsFormatting { get; private set; }

        public object GetFormat(Type formatType) => formatType == typeof(ICustomFormatter) ? this : culture.GetFormat(formatType);

        public string Format(string format, object arg, IFormatProvider formatProvider)
        {
            EnsurePrecision(format, context);

            IsFormatting = true;
            var result = arg is IFormattable formattable ? formattable.ToString(format, culture) : arg?.ToString();
            IsFormatting = false;

            return result ?? "";
        }
    }

    // A standard numeric format is a letter and a precision, which the result is as long as: F100000 is 100,000 decimal
    // places. A custom format can't make a number much longer than itself. The exact length of the result is checked too,
    // so a precision of one or two digits is ignored: G29 doesn't pad a decimal.
    private static void EnsurePrecision(string format, TemplateContext context)
    {
        if (format is null || format.Length <= 3 || format[0] is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
        {
            return;
        }

        var precision = 0L;

        // .NET ignores what follows a null character.
        for (var i = 1; i < format.Length && format[i] != '\0'; i++)
        {
            if (format[i] is < '0' or > '9')
            {
                return;
            }

            precision = Math.Min(precision * 10 + (format[i] - '0'), int.MaxValue);
        }

        context.EnsureOutputSize(precision);
    }

    // CreateSpecificCulture returns a new instance on every call, which then rebuilds its NumberFormatInfo and
    // DateTimeFormatInfo from the globalization data, at a much higher cost than the formatting itself. Names can
    // come from template data, so the cache has a fixed size: a name replaces whichever name held its slot.
    private const int CultureCacheSize = 256; // A power of two, so that a mask maps a hash to a slot.

    private static readonly CultureEntry[] _cultureCache = new CultureEntry[CultureCacheSize];

    // A class, so that a slot changes in a single write and a reader always gets a name with its own culture.
    private sealed record class CultureEntry(string Name, CultureInfo Culture);

    // Returns null if no culture has this name.
    private static CultureInfo GetSpecificCulture(string name)
    {
        var slot = StringComparer.OrdinalIgnoreCase.GetHashCode(name) & (CultureCacheSize - 1);

        if (_cultureCache[slot] is { } entry && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            return entry.Culture;
        }

        CultureInfo culture;

        try
        {
            // Read-only since the instance is shared by all renderings, and string.Format passes it to the arguments.
            culture = CultureInfo.ReadOnly(CultureInfo.CreateSpecificCulture(name));
        }
        catch (CultureNotFoundException)
        {
            // Cached as well, so that an invalid name only throws once.
            culture = null;
        }

        _cultureCache[slot] = new CultureEntry(name, culture);

        return culture;
    }

    public static ValueTask<FluidValue> MD5(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("md5", expected: 0, arguments);

        // An empty or nil input is hashed as an empty string, like Shopify does.
        var value = input.ToStringValue(context) ?? "";

#if NET6_0_OR_GREATER
        return ComputeHash(HashFunction.MD5, value);
#else

#pragma warning disable CA5351 // Do Not Use Broken Cryptographic Algorithms
        using var provider = System.Security.Cryptography.MD5.Create();
#pragma warning restore CA5351
        var builder = new ValueStringBuilder(stackalloc char[32]);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.MD5.HashData' method over 'ComputeHash'
        foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
        {
            builder.Append(b.ToString("x2"));
        }

        return StringValue.Create(builder.ToString());
#endif
    }

    public static ValueTask<FluidValue> Sha1(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("sha1", expected: 0, arguments);

        // An empty or nil input is hashed as an empty string, like Shopify does.
        var value = input.ToStringValue(context) ?? "";

#if NET6_0_OR_GREATER
        return ComputeHash(HashFunction.SHA1, value);
#else
#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms
        using var provider = System.Security.Cryptography.SHA1.Create();
#pragma warning restore CA5350
        var builder = new ValueStringBuilder(stackalloc char[40]);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.MD5.HashData' method over 'ComputeHash'
        foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
        {
            builder.Append(b.ToString("x2"));
        }

        return StringValue.Create(builder.ToString());
#endif
    }

    public static ValueTask<FluidValue> Sha256(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("sha256", expected: 0, arguments);

        // An empty or nil input is hashed as an empty string, like Shopify does.
        var value = input.ToStringValue(context) ?? "";

#if NET6_0_OR_GREATER
        return ComputeHash(HashFunction.SHA256, value);
#else
        using var provider = SHA256.Create();
        var builder = new ValueStringBuilder(stackalloc char[64]);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.SHA256.HashData' method over 'ComputeHash'
        foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
        {
            builder.Append(b.ToString("x2"));
        }

        return StringValue.Create(builder.ToString());
#endif
    }

#if NET6_0_OR_GREATER
    public static ValueTask<FluidValue> HmacSha1(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("hmac_sha1", HashFunction.HmacSHA1, input, arguments, context);

    public static ValueTask<FluidValue> HmacSha256(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("hmac_sha256", HashFunction.HmacSHA256, input, arguments, context);

    private static ValueTask<FluidValue> ComputeHmac(string filter, HashFunction function, FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        // The key is required, so that a forgotten one doesn't sign the message with an empty key.
        LiquidException.ThrowFilterArgumentsCount(filter, expected: 1, arguments);

        // An empty or nil message, or key, is hashed as an empty string, like Shopify does.
        return ComputeHash(function, input.ToStringValue(context) ?? "", arguments.At(0).ToStringValue(context) ?? "");
    }

    private enum HashFunction
    {
        MD5,
        SHA1,
        SHA256,
        HmacSHA1,
        HmacSHA256
    }

    // A UTF-16 char is encoded in three UTF-8 bytes at most, the four bytes of a surrogate pair being two chars.
    private const int MaxUtf8BytesPerChar = 3;

    // The most bytes of a value, or of a key, that are encoded on the stack.
    private const int HashStackallocBytes = 256;

    // A longer value is encoded in a rented array that fits three bytes per char without counting them, as long as
    // this array is not in the large object heap.
    private const int HashMaxUncountedBytes = 64 * 1024;

    // c.f. HashingBenchmarks: this is faster than hashing Encoding.UTF8.GetBytes(value), which allocates the bytes and
    // the hash, and than hashing a System.IO.StringStream (.NET 11), which is the slowest for short values.
    private static FluidValue ComputeHash(HashFunction function, string value, string key = null)
    {
        byte[] rented = null;

        Span<byte> buffer = value.Length <= HashStackallocBytes / MaxUtf8BytesPerChar
            ? stackalloc byte[HashStackallocBytes]
            : (rented = ArrayPool<byte>.Shared.Rent(value.Length <= HashMaxUncountedBytes / MaxUtf8BytesPerChar
                ? value.Length * MaxUtf8BytesPerChar
                : Encoding.UTF8.GetByteCount(value)));

        ReadOnlySpan<byte> bytes = buffer.Slice(0, Encoding.UTF8.GetBytes(value, buffer));

        // SHA-256 has the longest hash.
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];

#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms
#pragma warning disable CA5351 // Do Not Use Broken Cryptographic Algorithms
        var written = function switch
        {
            HashFunction.MD5 => System.Security.Cryptography.MD5.HashData(bytes, hash),
            HashFunction.SHA1 => SHA1.HashData(bytes, hash),
            HashFunction.SHA256 => SHA256.HashData(bytes, hash),
            _ => ComputeHmac(function, key, bytes, hash)
        };
#pragma warning restore CA5351
#pragma warning restore CA5350

        if (rented != null)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }

        return StringValue.Create(HexUtilities.ToHexLower(hash.Slice(0, written)));
    }

    private static int ComputeHmac(HashFunction function, string key, ReadOnlySpan<byte> bytes, Span<byte> hash)
    {
        Span<byte> buffer = key.Length <= HashStackallocBytes / MaxUtf8BytesPerChar
            ? stackalloc byte[HashStackallocBytes]
            : new byte[Encoding.UTF8.GetByteCount(key)];

        ReadOnlySpan<byte> keyBytes = buffer.Slice(0, Encoding.UTF8.GetBytes(key, buffer));

#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms
        return function switch
        {
            HashFunction.HmacSHA1 => HMACSHA1.HashData(keyBytes, bytes, hash),
            HashFunction.HmacSHA256 => HMACSHA256.HashData(keyBytes, bytes, hash),
            _ => throw new ArgumentOutOfRangeException(nameof(function))
        };
#pragma warning restore CA5350
    }
#else
    public static ValueTask<FluidValue> HmacSha1(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("hmac_sha1", "HMACSHA1", input, arguments, context);

    public static ValueTask<FluidValue> HmacSha256(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("hmac_sha256", "HMACSHA256", input, arguments, context);

    private static ValueTask<FluidValue> ComputeHmac(string filter, string algorithm, FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        // The key is required, so that a forgotten one doesn't sign the message with an empty key.
        LiquidException.ThrowFilterArgumentsCount(filter, expected: 1, arguments);

        // An empty or nil message, or key, is hashed as an empty string, like Shopify does.
        var value = input.ToStringValue(context) ?? "";
        var keyBytes = Encoding.UTF8.GetBytes(arguments.At(0).ToStringValue(context) ?? "");

        using var provider = HMAC.Create(algorithm);
        provider.Key = keyBytes;
        var builder = new ValueStringBuilder(stackalloc char[64]);
#pragma warning disable CA1850
        foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
        {
            builder.Append(b.ToString("x2"));
        }

        return StringValue.Create(builder.ToString());
    }
#endif
}
