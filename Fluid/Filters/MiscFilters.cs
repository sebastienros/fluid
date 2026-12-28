using Fluid.Utils;
using Fluid.Values;
using System.Buffers;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Fluid.Filters
{
    public static class MiscFilters
    {
        private const char KebabCaseSeparator = '-';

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
        /// Converts from pascal/camel case to lower kebab-case.
        /// </summary>
        public static ValueTask<FluidValue> Handleize(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var result = new StringBuilder();
            var lastIndex = value.Length - 1;

            for (var i = 0; i < value.Length; i++)
            {
                var currentChar = value[i];
                var lookAheadChar = i == lastIndex
                    ? '\0'
                    : value[i + 1];

                if (!char.IsLetterOrDigit(currentChar))
                {
                    continue;
                }

                if (i == 0 || i == lastIndex)
                {
                    result.Append(currentChar);

                    continue;
                }

                if (IsCapitalLetter(lookAheadChar))
                {
                    if (IsCapitalLetter(currentChar))
                    {
                        result.Append(currentChar);
                    }
                    else
                    {
                        if (IsCapitalLetter(lookAheadChar) && char.IsDigit(currentChar))
                        {
                            result.Append(currentChar);
                        }
                        else
                        {
                            result
                                .Append(currentChar)
                                .Append(KebabCaseSeparator);
                        }
                    }
                }
                else
                {
                    if (IsCapitalLetter(currentChar))
                    {
                        if (result.Length != 0 && result[^1] != KebabCaseSeparator && !char.IsDigit(lookAheadChar))
                        {
                            result.Append(KebabCaseSeparator);
                        }
                    }

                    result.Append(currentChar);
                }
            }

            static bool IsCapitalLetter(char c)
            {
                return (uint)(c - 'A') <= (uint)('Z' - 'A');
            }

            return new StringValue(context.EnsureOutputSize(result.ToString().ToLowerInvariant(), value));
        }

        public static ValueTask<FluidValue> Default(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var falseCheck = arguments.HasNamed("allow_false") && arguments["allow_false"] == BooleanValue.True;

            if (falseCheck)
            {
                if (input.IsNil() || EmptyValue.Instance.Equals(input))
                {
                    return arguments.At(0);
                }
            }
            else
            {
                if (input.IsNil() || input == BooleanValue.False || EmptyValue.Instance.Equals(input))
                {
                    return arguments.At(0);
                }
            }

            return input;
        }

        public static ValueTask<FluidValue> Raw(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var stringValue = new StringValue(input.ToStringValue(context), false);

            return stringValue;
        }

        public static ValueTask<FluidValue> Compact(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var compacted = new List<FluidValue>();
            foreach (var value in input.Enumerate(context))
            {
                if (!value.IsNil())
                {
                    compacted.Add(value);
                }
            }

            return new ArrayValue(compacted);
        }

        public static ValueTask<FluidValue> UrlEncode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);

            return new StringValue(context.EnsureOutputSize(WebUtility.UrlEncode(value), value));
        }

        public static ValueTask<FluidValue> UrlDecode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            return new StringValue(WebUtility.UrlDecode(input.ToStringValue(context)));
        }

        public static ValueTask<FluidValue> Base64Encode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);

            return String.IsNullOrEmpty(value)
                ? StringValue.Empty
                : new StringValue(context.EnsureOutputSize(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)), value));
        }

        public static ValueTask<FluidValue> Base64Decode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);

            return String.IsNullOrEmpty(value)
                ? StringValue.Empty
                : new StringValue(Encoding.UTF8.GetString(Convert.FromBase64String(value)));
        }

        public static ValueTask<FluidValue> Base64UrlSafeEncode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            if (String.IsNullOrEmpty(value))
            {
                return StringValue.Empty;
            }
            else
            {
                var encodedBase64StringBuilder = new StringBuilder(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));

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

                return new StringValue(context.EnsureOutputSize(encodedBase64StringBuilder.ToString(), value));
            }
        }

        public static ValueTask<FluidValue> Base64UrlSafeDecode(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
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
                    var decodedBase64 = Encoding.UTF8.GetString(Convert.FromBase64String(encodedBase64StringBuilder.ToString()));
                    return new StringValue(decodedBase64);
                }
                catch
                {
                    return StringValue.Empty;
                }
            }
        }

        public static ValueTask<FluidValue> StripHtml(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var html = input.ToStringValue(context);
            if (String.IsNullOrEmpty(html))
            {
                return StringValue.Empty;
            }

            var result = ArrayPool<char>.Shared.Rent(html.Length);

            try
            {
                var cursor = 0;
                var inside = false;
                for (var i = 0; i < html.Length; i++)
                {
                    var current = html[i];

                    switch (current)
                    {
                        case '<':
                            inside = true;
                            continue;
                        case '>':
                            inside = false;
                            continue;
                    }

                    if (!inside)
                    {
                        result[cursor++] = current;
                    }
                }

                return new StringValue(new string(result, 0, cursor));
            }
            catch
            {
                return new StringValue(String.Empty);
            }
            finally
            {
                ArrayPool<char>.Shared.Return(result);
            }
        }

        public static ValueTask<FluidValue> Escape(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);

            return new StringValue(context.EnsureOutputSize(WebUtility.HtmlEncode(value), value), encode: false);
        }

        public static ValueTask<FluidValue> EscapeOnce(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);

            return new StringValue(context.EnsureOutputSize(WebUtility.HtmlEncode(WebUtility.HtmlDecode(value)), value), encode: false);
        }

        public static ValueTask<FluidValue> ChangeTimeZone(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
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
                    return new DateTimeValue(value);
                }
                catch (InvalidTimeZoneException)
                {
                    return new DateTimeValue(value);
                }
            }

            var result = TimeZoneInfo.ConvertTime(value, timeZoneInfo);
            return new DateTimeValue(result);
        }

        // https://docs.ruby-lang.org/en/master/strftime_formatting_rdoc.html
        public static ValueTask<FluidValue> Date(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            if (!input.TryGetDateTimeInput(context, out var value))
            {
                return NilValue.Instance;
            }

            if (arguments.At(0).IsNil())
            {
                return new DateTimeValue(value);
            }

            var format = arguments.At(0).ToStringValue(context);

            var result = new StringBuilder(64);

            ForStrf(value, format, result);

            context.EnsureOutputSize(result.Length);

            return new StringValue(result.ToString());

            void ForStrf(DateTimeOffset value, string format, StringBuilder result)
            {
                var percent = false;

                var removeLeadingZerosFlag = false;
                var useSpaceForPaddingFlag = false;
                var upperCaseFlag = false;
                var useColonsForZeeDirectiveFlag = false;
                int? width = null;

                for (var i = 0; i < format.Length; i++)
                {
                    var c = format[i];
                    if (!percent)
                    {
                        if (c == '%')
                        {
                            percent = true;
                        }
                        else
                        {
                            result.Append(c);
                        }
                    }
                    else
                    {
                        // Zero or more flags (each is a character).
                        switch (c)
                        {
                            case '^': upperCaseFlag = true; continue;
                            case '-': removeLeadingZerosFlag = true; continue;
                            case '_': useSpaceForPaddingFlag = true; continue;
                            case ':': useColonsForZeeDirectiveFlag = true; continue;
                            default: break;
                        }

                        // An optional width specifier (an integer).

                        if (char.IsDigit(c))
                        {
                            width ??= 0;
                            width = width * 10 + (c - '0');

                            // The result is padded to the width.
                            context.EnsureOutputSize(width.Value);
                            continue;
                        }

                        switch (c)
                        {
                            case 'a':
                                string AbbreviatedDayName()
                                {
                                    return context.CultureInfo.DateTimeFormat.GetAbbreviatedDayName(value.DayOfWeek);
                                }

                                var abbreviatedDayName = AbbreviatedDayName();
                                result.Append(upperCaseFlag ? abbreviatedDayName.ToUpper(context.CultureInfo) : abbreviatedDayName);
                                break;
                            case 'A':
                                {
                                    var dayName = context.CultureInfo.DateTimeFormat.GetDayName(value.DayOfWeek);
                                    result.Append(upperCaseFlag ? dayName.ToUpper(context.CultureInfo) : dayName);
                                    break;
                                }
                            case 'b':
                                var abbreviatedMonthName = context.CultureInfo.DateTimeFormat.GetAbbreviatedMonthName(value.Month);
                                result.Append(upperCaseFlag ? abbreviatedMonthName.ToUpper(context.CultureInfo) : abbreviatedMonthName);
                                break;
                            case 'B':
                                {
                                    var monthName = context.CultureInfo.DateTimeFormat.GetMonthName(value.Month);
                                    result.Append(upperCaseFlag ? monthName.ToUpper(context.CultureInfo) : monthName);
                                    break;
                                }
                            case 'c':
                                {
                                    // c is defined as "%a %b %e %T %Y" but it's also supposed to be locale aware, so we are using the 
                                    // C# standard format instead
                                    result.Append(upperCaseFlag ? value.ToString("F", context.CultureInfo).ToUpper(context.CultureInfo) : value.ToString("F", context.CultureInfo));
                                    break;
                                }
                            case 'C': result.Append(Format(value.Year / 100, 2)); break;
                            case 'd': result.Append(Format(value.Day, 2)); break;
                            case 'D':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%m/%d/%y", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 'e':
                                useSpaceForPaddingFlag = true; result.Append(Format(value.Day, 2));
                                break;
                            case 'F':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%Y-%m-%d", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 'g':
                                {
                                    var week = context.CultureInfo.Calendar.GetWeekOfYear(value.DateTime, CalendarWeekRule.FirstFullWeek, DayOfWeek.Monday);
                                    var year = week >= 52 && value.DateTime.Month == 1 ? value.Year - 1 : value.Year;
                                    result.Append(Format(year % 100));
                                    break;
                                }
                            case 'G':
                                {
                                    var week = context.CultureInfo.Calendar.GetWeekOfYear(value.DateTime, CalendarWeekRule.FirstFullWeek, DayOfWeek.Monday);
                                    var year = week >= 52 && value.DateTime.Month == 1 ? value.Year - 1 : value.Year;
                                    result.Append(Format(year));
                                    break;
                                }
                            case 'h':
                                ForStrf(value, "%b", result);
                                break;
                            case 'H':
                                result.Append(value.ToString("HH"));
                                break;
                            case 'I':
                                {
                                    var hour = value.Hour switch
                                    {
                                        0 => 12,
                                        <= 12 => value.Hour,
                                        _ => value.Hour - 12
                                    };

                                    result.Append(Format(hour, 2));
                                    break;
                                }
                            case 'j': result.Append(Format(value.DayOfYear, 3)); break;
                            case 'k': result.Append(value.Hour); break;
                            case 'l':
                                {
                                    useSpaceForPaddingFlag = true;
                                    var hour = value.Hour switch
                                    {
                                        0 => 12,
                                        <= 12 => value.Hour,
                                        _ => value.Hour - 12
                                    };

                                    result.Append(Format(hour, 2));
                                    break;
                                }
                            case 'L': result.Append(Format(value.Millisecond, 3)); break;
                            case 'm': result.Append(Format(value.Month, 2)); break;
                            case 'M':
                                result.Append(Format(value.Minute, 2));
                                break;
                            case 'n': result.Append('\n', width ?? 1); break;
                            case 'N':
                                width ??= 9;
                                var v = (value.Ticks % 10000000).ToString(context.CultureInfo);
                                result.Append(v.Length >= width ? v.Substring(0, width.Value) : v.PadRight(width.Value, '0'));
                                break;
                            case 'p': result.Append(value.ToString("tt", context.CultureInfo).ToUpper(context.CultureInfo)); break;
                            case 'P': result.Append(value.ToString("tt", context.CultureInfo).ToLower(context.CultureInfo)); break;
                            case 'r':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%I:%M:%S %p", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 'R':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%H:%M", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 's': result.Append(Format(value.ToUnixTimeSeconds())); break;
                            case 'S':
                                result.Append(Format(value.Second, 2));
                                break;
                            case 't': result.Append('\t', width ?? 1); break;
                            case 'T':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%H:%M:%S", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 'u': result.Append(value.DayOfWeek switch { DayOfWeek.Sunday => 7, _ => (int)value.DayOfWeek }); break;
                            case 'U':
                                {
                                    var week = context.CultureInfo.Calendar.GetWeekOfYear(value.DateTime, CalendarWeekRule.FirstFullWeek, DayOfWeek.Sunday);
                                    if (week >= 52 && value.DateTime.Month == 1)
                                    {
                                        week = 0;
                                    }
                                    result.Append(Format(week, 2));
                                    break;
                                }
                            case 'v':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%e-%b-%Y", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            case 'V': result.Append(Format(value.DayOfYear / 7 + 1, 2)); break;
                            case 'w': result.Append(((int)value.DayOfWeek).ToString(context.CultureInfo)); break;
                            case 'W':
                                {
                                    var week = context.CultureInfo.Calendar.GetWeekOfYear(value.DateTime, CalendarWeekRule.FirstFullWeek, DayOfWeek.Monday);
                                    if (week >= 52 && value.DateTime.Month == 1)
                                    {
                                        week = 0;
                                    }
                                    result.Append(Format(week, 2));
                                    break;
                                }
                            case 'x':
                                {
                                    // x is defined as "%m/%d/%y" but it's also supposed to be locale aware, so we are using the 
                                    // C# short date pattern standard format instead

                                    result.Append(upperCaseFlag ? value.ToString("d", context.CultureInfo).ToUpper(context.CultureInfo) : value.ToString("d", context.CultureInfo));
                                    break;
                                }
                            case 'X':
                                {
                                    // X is defined as "%T" but it's also supposed to be locale aware, so we are using the 
                                    // C# short time pattern standard format instead

                                    result.Append(upperCaseFlag ? value.ToString("t", context.CultureInfo).ToUpper(context.CultureInfo) : value.ToString("t", context.CultureInfo));
                                    break;
                                }
                            case 'y':
                                result.Append(Format(value.Year % 100, 2));
                                break;
                            case 'Y':
                                result.Append(Format(value.Year, 4));
                                break;
                            case 'z':
                                {
                                    var zzz = value.ToString("zzz", context.CultureInfo);
                                    result.Append(useColonsForZeeDirectiveFlag ? zzz : zzz.Replace(":", ""));
                                    break;
                                }
                            case 'Z':
                                result.Append(value.ToString("zzz", context.CultureInfo));
                                break;
                            case '%': result.Append('%'); break;
                            case '+':
                                {
                                    var sb = new StringBuilder();
                                    ForStrf(value, "%a %b %e %H:%M:%S %Z %Y", sb);
                                    result.Append(upperCaseFlag ? sb.ToString().ToUpper(context.CultureInfo) : sb.ToString());
                                    break;
                                }
                            default: result.Append('%').Append(c); break;
                        }

                        // Each directive is only a few characters and can add up to its width.
                        context.EnsureOutputSize(result.Length);

                        percent = false;
                        removeLeadingZerosFlag = false;
                        useSpaceForPaddingFlag = false;
                        upperCaseFlag = false;
                        useColonsForZeeDirectiveFlag = false;
                        width = null;

                        string Format(long value, int defaultWidth = 0)
                        {
                            var stringValue = value.ToString(context.CultureInfo);

                            if (removeLeadingZerosFlag)
                            {
                                return stringValue.TrimStart('0');
                            }

                            return stringValue.PadLeft(width == null ? defaultWidth : width.Value, useSpaceForPaddingFlag ? ' ' : '0');
                        }
                    }
                }
            }
        }

        public static ValueTask<FluidValue> FormatDate(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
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
                culture = CultureInfo.CreateSpecificCulture(arguments.At(1).ToStringValue(context)) ?? context.CultureInfo;
            }

            return new StringValue(context.EnsureOutputSize(value.ToString(format, culture), format));
        }

        public static ValueTask<FluidValue> Json(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            // Wrap the input in a SerializableFluidValue to provide the context to the JSON converter
            var serializableValue = new SerializableFluidValue(input, context);
            
            // Cast to FluidValue to ensure the converter from the base class is used
            var json = JsonSerializer.Serialize<FluidValue>(serializableValue, context.JsonSerializerOptions);
            return new StringValue(context.EnsureOutputSize(json, null));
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
                culture = CultureInfo.CreateSpecificCulture(arguments.At(1).ToStringValue(context)) ?? context.CultureInfo;
            }

            EnsurePrecision(format, context);

            return new StringValue(context.EnsureOutputSize(input.ToNumberValue().ToString(format, culture), null));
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
                culture = CultureInfo.CreateSpecificCulture(arguments["culture"].ToStringValue(context)) ?? context.CultureInfo;
            }

            var parameters = arguments.ValuesToObjectArray();

            if (context.MaxOutputSize <= 0)
            {
                return new StringValue(string.Format(culture, format, parameters));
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

            return new StringValue(builder.ToString());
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

        public static ValueTask<FluidValue> MD5(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            if (string.IsNullOrEmpty(value))
            {
                return StringValue.Empty;
            }

            // c.f. HashingBenchmarks

#if NET6_0_OR_GREATER
#pragma warning disable CA5351 // Do Not Use Broken Cryptographic Algorithms
            var hash = System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(value));
            return new StringValue(Fluid.Utils.HexUtilities.ToHexLower(hash));
#pragma warning restore CA5351
#else

#pragma warning disable CA5351 // Do Not Use Broken Cryptographic Algorithms
            using var provider = System.Security.Cryptography.MD5.Create();
#pragma warning restore CA5351
            var builder = new StringBuilder(32);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.MD5.HashData' method over 'ComputeHash'
            foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
            {
                builder.Append(b.ToString("x2"));
            }

            return new StringValue(builder.ToString());
#endif
        }

        public static ValueTask<FluidValue> Sha1(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            if (string.IsNullOrEmpty(value))
            {
                return StringValue.Empty;
            }

            // c.f. HashingBenchmarks

#if NET6_0_OR_GREATER
#pragma warning disable CA5350 // Do Not Use Broken Cryptographic Algorithms
            var hash = System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(value));
#pragma warning restore CA5350
            return new StringValue(Fluid.Utils.HexUtilities.ToHexLower(hash));
#else
#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms
            using var provider = System.Security.Cryptography.SHA1.Create();
#pragma warning restore CA5350
            var builder = new StringBuilder(40);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.MD5.HashData' method over 'ComputeHash'
            foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
            {
                builder.Append(b.ToString("x2"));
            }

            return new StringValue(builder.ToString());
#endif
        }

        public static ValueTask<FluidValue> Sha256(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            if (string.IsNullOrEmpty(value))
            {
                return StringValue.Empty;
            }

            // c.f. HashingBenchmarks

#if NET6_0_OR_GREATER
            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value));
            return new StringValue(Fluid.Utils.HexUtilities.ToHexLower(hash));
#else
            using var provider = System.Security.Cryptography.SHA256.Create();
            var builder = new StringBuilder(64);
#pragma warning disable CA1850 // Prefer static 'System.Security.Cryptography.SHA256.HashData' method over 'ComputeHash'
            foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
            {
                builder.Append(b.ToString("x2"));
            }

            return new StringValue(builder.ToString());
#endif
        }

        public static ValueTask<FluidValue> HmacSha1(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("HMACSHA1", input, arguments, context);

        public static ValueTask<FluidValue> HmacSha256(FluidValue input, FilterArguments arguments, TemplateContext context) => ComputeHmac("HMACSHA256", input, arguments, context);

        private static ValueTask<FluidValue> ComputeHmac(string algorithm, FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var key = arguments.At(0);
            if (key.IsNil() || input.IsNil())
            {
                return StringValue.Empty;
            }

            var value = input.ToStringValue(context);
            var keyBytes = Encoding.UTF8.GetBytes(key.ToStringValue(context));

#if NET6_0_OR_GREATER
#pragma warning disable CA5350
            var hash = algorithm switch
            {
                "HMACSHA1" => HMACSHA1.HashData(keyBytes, Encoding.UTF8.GetBytes(value)),
                "HMACSHA256" => HMACSHA256.HashData(keyBytes, Encoding.UTF8.GetBytes(value)),
                _ => throw new ArgumentException("Unsupported HMAC algorithm", nameof(algorithm))
            };
#pragma warning restore CA5350

            return new StringValue(HexUtilities.ToHexLower(hash));
#else
            using var provider = HMAC.Create(algorithm); 
            provider.Key = keyBytes;
            var builder = new StringBuilder(64);
#pragma warning disable CA1850
            foreach (var b in provider.ComputeHash(Encoding.UTF8.GetBytes(value)))
#pragma warning restore CA1850
            {
                builder.Append(b.ToString("x2"));
            }

            return new StringValue(builder.ToString());
#endif
        }
    }
}
