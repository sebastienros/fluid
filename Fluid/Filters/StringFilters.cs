using Fluid.Parser;
using Fluid.Utils;
using System.Globalization;
using System.Text;
using Fluid.Values;

namespace Fluid.Filters;

public static class StringFilters
{
    private const string EllipsisString = "...";
    private static readonly FluidValue Ellipsis = StringValue.Create(EllipsisString);
    private static readonly FluidValue RawEllipsis = StringValue.Create(EllipsisString, encode: false);
    private static readonly NumberValue DefaultTruncateLength = NumberValue.Create(50);

    // Like Liquid, a string filter returns a string even when it doesn't change its input: a number
    // becomes its text and nil an empty string.
    private static FluidValue UnchangedString(FluidValue input, TemplateContext context)
    {
        return input is StringValue ? input : StringValue.Create(input.ToStringValue(context));
    }

    private static FluidValue CreateStringValue(string value, FluidValue input)
    {
        return input is StringValue stringValue
            ? StringValue.Create(value, stringValue.Encode)
            : StringValue.Create(value);
    }

    // Whether the text of the argument can't take the flag of the input, so the parts of the result have to be tracked.
    // An input that is encoded makes the whole result encoded, whatever the argument is.
    private static bool HasMixedEncoding(FluidValue input, FluidValue argument, string argumentText)
    {
        return input is StringValue { RawRanges: { } inputRanges }
            && (inputRanges.Length != 0 || (argumentText.Length != 0 && argument is not StringValue { Encode: false }));
    }

    // Creates the result of a filter that replaced a part of its input by an argument, or inserted it. The argument
    // comes from another source than the input: it's encoded unless it's marked as raw too.
    private static FluidValue CreateStringValue(string value, FluidValue input, string inputText, int index, int removedLength, FluidValue argument, string argumentText)
    {
        if (!HasMixedEncoding(input, argument, argumentText))
        {
            return CreateStringValue(value, input);
        }

        var ranges = new RawRangesBuilder();
        ranges.Add(input, 0, index);
        ranges.Add(argument, 0, argumentText.Length);
        ranges.Add(input, index + removedLength, inputText.Length - index - removedLength);
        return ranges.ToValue(value);
    }

    // Whether the input has both encoded and raw text, so a filter that changes it has to track its parts.
    private static bool IsMixed(FluidValue input)
    {
        return input is StringValue { RawRanges: { Length: > 0 } };
    }

    // Creates the result of a filter that returned a part of its input.
    private static FluidValue CreateSubstringValue(string value, FluidValue input, int start)
    {
        if (!IsMixed(input))
        {
            return CreateStringValue(value, input);
        }

        var ranges = new RawRangesBuilder();
        ranges.Add(input, start, value.Length);
        return ranges.ToValue(value);
    }

    // Creates the result of a filter that replaced the new lines of its input, \r\n or \n.
    private static FluidValue CreateNewLinesValue(string value, FluidValue input, string inputText, int newLineLength)
    {
        if (!IsMixed(input))
        {
            return CreateStringValue(value, input);
        }

        var ranges = new RawRangesBuilder();
        var last = 0;
        int index;
        while ((index = inputText.IndexOf('\n', last)) >= 0)
        {
            var start = index > last && inputText[index - 1] == '\r' ? index - 1 : index;
            ranges.Add(input, last, start - last);
            ranges.AddReplacement(input, start, index + 1 - start, newLineLength);
            last = index + 1;
        }

        ranges.Add(input, last, inputText.Length - last);
        return ranges.ToValue(value);
    }

    // Creates the result of a filter that changed the case of its input. The first character is converted on its own by
    // capitalize. A character can be converted to several ones, but its conversion doesn't depend on the others.
    private static FluidValue CreateCaseValue(string value, FluidValue input, string inputText, int firstLength, Func<string, CultureInfo, string> convert, CultureInfo culture)
    {
        if (input is not StringValue { RawRanges: { Length: > 0 } inputRanges })
        {
            return CreateStringValue(value, input);
        }

        var ranges = new RawRangesBuilder();
        var position = firstLength;

        if (firstLength > 0)
        {
            ranges.AddReplacement(input, 0, firstLength, value.Length - convert(inputText.Substring(firstLength), culture).Length);
        }

        // Each boundary starts a part that is not encoded, or ends it.
        for (var i = 0; i <= inputRanges.Length; i++)
        {
            var end = i < inputRanges.Length ? inputRanges[i] : inputText.Length;
            if (end > position)
            {
                ranges.AddReplacement(input, position, end - position, convert(inputText.Substring(position, end - position), culture).Length);
                position = end;
            }
        }

        return ranges.ToValue(value);
    }

    public static FilterCollection WithStringFilters(this FilterCollection filters)
    {
        filters.AddFilter("append", Append);
        filters.AddFilter("capitalize", Capitalize);
        filters.AddFilter("downcase", Downcase);
        filters.AddFilter("lstrip", LStrip);
        filters.AddFilter("rstrip", RStrip);
        filters.AddFilter("newline_to_br", NewLineToBr);
        filters.AddFilter("prepend", Prepend);
        filters.AddFilter("remove_first", RemoveFirst);
        filters.AddFilter("remove", Remove);
        filters.AddFilter("remove_last", RemoveLast);
        filters.AddFilter("replace_first", ReplaceFirst);
        filters.AddFilter("replace", Replace);
        filters.AddFilter("replace_last", ReplaceLast);
        filters.AddFilter("slice", Slice);
        filters.AddFilter("split", Split);
        filters.AddFilter("squish", Squish);
        filters.AddFilter("strip", Strip);
        filters.AddFilter("strip_newlines", StripNewLines);
        filters.AddFilter("truncate", Truncate);
        filters.AddFilter("truncatewords", TruncateWords);
        filters.AddFilter("upcase", Upcase);

        return filters;
    }

    public static ValueTask<FluidValue> Append(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("append", expected: 1, arguments);

        var left = input.ToStringValue(context);
        var right = arguments.At(0).ToStringValue(context);
        context.EnsureOutputSize((long)left.Length + right.Length);
        return CreateStringValue(left + right, input, left, left.Length, 0, arguments.At(0), right);
    }

    public static ValueTask<FluidValue> Capitalize(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("capitalize", expected: 0, arguments);

        var source = input.ToStringValue(context);

        if (source.Length == 0)
        {
            return CreateStringValue(source, input);
        }

        // Like Ruby's String#capitalize: the first character in title case, the rest in lower case.
        return CreateCaseValue(context.EnsureOutputSize(LiquidCase.Capitalize(source, context.CultureInfo), source), input, source, CodePoints.Width(source, 0), LiquidCase.ToLower, context.CultureInfo);
    }

    public static ValueTask<FluidValue> Downcase(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("downcase", expected: 0, arguments);

        var source = input.ToStringValue(context);

        return CreateCaseValue(context.EnsureOutputSize(LiquidCase.ToLower(source, context.CultureInfo), source), input, source, 0, LiquidCase.ToLower, context.CultureInfo);
    }

    public static ValueTask<FluidValue> LStrip(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("lstrip", expected: 0, arguments);

        return TrimLiquidWhiteSpace(input, context, start: true, end: false);
    }

    public static ValueTask<FluidValue> RStrip(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("rstrip", expected: 0, arguments);

        return TrimLiquidWhiteSpace(input, context, start: false, end: true);
    }

    public static ValueTask<FluidValue> NewLineToBr(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("newline_to_br", expected: 0, arguments);

        var value = input.ToStringValue(context);
        long resultLength = value.Length;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\n')
            {
                resultLength += 6;
            }
            else if (value[i] == '\r' && i + 1 < value.Length && value[i + 1] == '\n')
            {
                resultLength--;
            }
        }
        context.EnsureOutputSize(resultLength);

        // Like Liquid, \r\n and \n are new lines, a lone \r isn't.
        return CreateNewLinesValue(value
            .Replace("\r\n", "\n")
            .Replace("\n", "<br />\n"), input, value, "<br />\n".Length);
    }

    public static ValueTask<FluidValue> Prepend(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("prepend", expected: 1, arguments);

        var left = arguments.At(0).ToStringValue(context);
        var right = input.ToStringValue(context);
        context.EnsureOutputSize((long)left.Length + right.Length);
        return CreateStringValue(left + right, input, right, 0, 0, arguments.At(0), left);
    }

    public static ValueTask<FluidValue> RemoveFirst(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("remove_first", expected: 1, arguments);

        var remove = arguments.At(0).ToStringValue(context);
        var value = input.ToStringValue(context);

        var index = value.IndexOf(remove, StringComparison.Ordinal);

        if (index != -1)
        {
            return CreateStringValue(value.Remove(index, remove.Length), input, value, index, remove.Length, NilValue.Instance, "");
        }

        return UnchangedString(input, context);
    }

    public static ValueTask<FluidValue> Remove(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("remove", expected: 1, arguments);

        var argument = arguments.At(0).ToStringValue(context);

        if (String.IsNullOrEmpty(argument))
        {
            return UnchangedString(input, context);
        }

        var value = input.ToStringValue(context);
        var result = value.Replace(argument, "");

        return IsMixed(input)
            ? CreateReplacedValue(result, input, value, argument, NilValue.Instance, "")
            : CreateStringValue(result, input);
    }

    public static ValueTask<FluidValue> RemoveLast(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("remove_last", expected: 1, arguments);

        var remove = arguments.At(0).ToStringValue(context);
        var value = input.ToStringValue(context);

        var index = value.LastIndexOf(remove, StringComparison.Ordinal);

        if (index != -1)
        {
            return CreateStringValue(value.Remove(index, remove.Length), input, value, index, remove.Length, NilValue.Instance, "");
        }

        return UnchangedString(input, context);
    }

    public static ValueTask<FluidValue> ReplaceFirst(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("replace_first", min: 1, max: 2, arguments);

        var value = input.ToStringValue(context);
        var remove = arguments.At(0).ToStringValue(context);
        var argument = arguments.At(1);
        var insert = arguments.Count > 1 ? argument.ToStringValue(context) : "";

        var index = value.IndexOf(remove, StringComparison.Ordinal);

        if (index == -1)
        {
            return UnchangedString(input, context);
        }

        if (insert.Contains('\\'))
        {
            var builder = new StringBuilder(value.Length + insert.Length);
            builder.Append(value, 0, index);
            AppendReplacement(builder, insert, value, index, remove.Length, context);
            var insertedLength = builder.Length - index;
            builder.Append(value, index + remove.Length, value.Length - index - remove.Length);
            context.EnsureOutputSize(builder.Length);

            if (HasMixedEncoding(input, argument, insert))
            {
                var ranges = new RawRangesBuilder();
                ranges.Add(input, 0, index);
                // The text that the argument copies from the input is encoded too: it can end up in another context,
                // like a quote in the middle of an attribute.
                ranges.AddEncoded(insertedLength);
                ranges.Add(input, index + remove.Length, value.Length - index - remove.Length);
                return ranges.ToValue(builder.ToString());
            }

            return CreateStringValue(builder.ToString(), input);
        }

        context.EnsureOutputSize((long)value.Length - remove.Length + insert.Length);
        var concat = string.Concat(value.Substring(0, index), insert, value.Substring(index + remove.Length));
        return CreateStringValue(concat, input, value, index, remove.Length, argument, insert);
    }

    public static ValueTask<FluidValue> Replace(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("replace", min: 1, max: 2, arguments);

        var value = input.ToStringValue(context);
        var oldValue = arguments.At(0).ToStringValue(context);
        var argument = arguments.At(1);
        var newValue = argument.ToStringValue(context);
        var mixed = HasMixedEncoding(input, argument, newValue);
        var ranges = new RawRangesBuilder();

        if (newValue.Contains('\\'))
        {
            var replaced = ReplaceWithBackslashes(value, oldValue, newValue, input, mixed, ref ranges, context);
            return mixed ? ranges.ToValue(replaced) : CreateStringValue(replaced, input);
        }

        // .NET throws when oldValue is empty, but Liquid treats this as an insertion between every character.
        if (oldValue.Length == 0)
        {
            // Like Ruby's gsub, an empty input has a single insertion point.
            if (value.Length == 0)
            {
                context.EnsureOutputSize(newValue.Length);
                return CreateStringValue(newValue, input, value, 0, 0, argument, newValue);
            }

            // Between characters (code points), so that surrogate pairs aren't split.
            var characters = CodePoints.HasSurrogates(value.AsSpan()) ? CodePoints.Count(value) : value.Length;
            context.EnsureOutputSize((long)value.Length + ((long)newValue.Length * (characters + 1)));
            var sb = new StringBuilder(checked(value.Length + (newValue.Length * (characters + 1))));
            sb.Append(newValue);
            for (var i = 0; i < value.Length;)
            {
                var width = characters == value.Length ? 1 : CodePoints.Width(value, i);
                sb.Append(value, i, width);
                sb.Append(newValue);

                if (mixed)
                {
                    ranges.Add(argument, 0, newValue.Length);
                    ranges.Add(input, i, width);
                }

                i += width;
            }

            if (mixed)
            {
                ranges.Add(argument, 0, newValue.Length);
                return ranges.ToValue(sb.ToString());
            }

            return CreateStringValue(sb.ToString(), input);
        }

        if (newValue.Length > oldValue.Length)
        {
            var occurrences = 0;
            var index = 0;
            while ((index = value.IndexOf(oldValue, index, StringComparison.Ordinal)) >= 0)
            {
                occurrences++;
                index += oldValue.Length;
            }

            context.EnsureOutputSize((long)value.Length + ((long)(newValue.Length - oldValue.Length) * occurrences));
        }

        var result = value.Replace(oldValue, newValue);

        return mixed
            ? CreateReplacedValue(result, input, value, oldValue, argument, newValue)
            : CreateStringValue(result, input);
    }

    // Creates the result of a filter that replaced every occurrence of a non-empty string, when its parts are tracked.
    private static FluidValue CreateReplacedValue(string value, FluidValue input, string inputText, string oldValue, FluidValue argument, string newValue)
    {
        var ranges = new RawRangesBuilder();
        var last = 0;
        int index;
        while ((index = inputText.IndexOf(oldValue, last, StringComparison.Ordinal)) >= 0)
        {
            ranges.Add(input, last, index - last);
            ranges.Add(argument, 0, newValue.Length);
            last = index + oldValue.Length;
        }

        ranges.Add(input, last, inputText.Length - last);
        return ranges.ToValue(value);
    }

    // Like Ruby's gsub, which Liquid uses, an empty pattern matches before each character and at the end.
    // The replacements are encoded in the ranges, even the text that they copy from the input: it can end up in another
    // context, like a quote in the middle of an attribute.
    private static string ReplaceWithBackslashes(string value, string oldValue, string newValue, FluidValue input, bool mixed, ref RawRangesBuilder ranges, TemplateContext context)
    {
        var builder = new StringBuilder(value.Length + newValue.Length);

        if (oldValue.Length == 0)
        {
            for (var position = 0; ; )
            {
                var start = builder.Length;
                AppendReplacement(builder, newValue, value, position, 0, context);
                if (mixed)
                {
                    ranges.AddEncoded(builder.Length - start);
                }

                context.EnsureOutputSize((long)builder.Length + value.Length - position);

                if (position == value.Length)
                {
                    break;
                }

                // Between characters (code points), so that surrogate pairs aren't split.
                var width = CodePoints.Width(value, position);
                builder.Append(value, position, width);
                if (mixed)
                {
                    ranges.Add(input, position, width);
                }

                position += width;
            }

            return builder.ToString();
        }

        var last = 0;
        int index;
        while ((index = value.IndexOf(oldValue, last, StringComparison.Ordinal)) >= 0)
        {
            builder.Append(value, last, index - last);
            var start = builder.Length;
            AppendReplacement(builder, newValue, value, index, oldValue.Length, context);
            if (mixed)
            {
                ranges.Add(input, last, index - last);
                ranges.AddEncoded(builder.Length - start);
            }

            // The rest of the source isn't counted, since the next replacements can make it shorter.
            context.EnsureOutputSize(builder.Length);
            last = index + oldValue.Length;
        }

        if (last == 0)
        {
            // Nothing was replaced: the text is encoded like the input is.
            if (mixed)
            {
                ranges.Add(input, 0, value.Length);
            }

            return value;
        }

        context.EnsureOutputSize((long)builder.Length + value.Length - last);
        builder.Append(value, last, value.Length - last);
        if (mixed)
        {
            ranges.Add(input, last, value.Length - last);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Appends a replacement like Ruby's <c>sub</c> and <c>gsub</c> with a string replacement, which Liquid's
    /// <c>replace</c> and <c>replace_first</c> use: <c>\\</c> is a backslash, <c>\0</c> and <c>\&amp;</c> the match,
    /// <c>\`</c> and <c>\'</c> the text before and after it, and <c>\1</c> to <c>\9</c> groups, which a plain
    /// string pattern doesn't have.
    /// </summary>
    private static void AppendReplacement(StringBuilder builder, string replacement, string source, int index, int length, TemplateContext context)
    {
        for (var i = 0; i < replacement.Length; i++)
        {
            var c = replacement[i];

            if (c != '\\' || i == replacement.Length - 1)
            {
                builder.Append(c);
                continue;
            }

            // Each reference can copy the whole source, so the size is checked before the next one.
            context.EnsureOutputSize(builder.Length);

            var next = replacement[++i];
            switch (next)
            {
                case '\\':
                    builder.Append('\\');
                    break;
                case '0':
                case '&':
                    builder.Append(source, index, length);
                    break;
                case '`':
                    builder.Append(source, 0, index);
                    break;
                case '\'':
                    builder.Append(source, index + length, source.Length - index - length);
                    break;
                case >= '1' and <= '9':
                    break;
                default:
                    builder.Append('\\').Append(next);
                    break;
            }
        }
    }

    public static ValueTask<FluidValue> ReplaceLast(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("replace_last", expected: 2, arguments);

#if NET6_0_OR_GREATER
        var valueString = input.ToStringValue(context);
        var removeString = arguments.At(0).ToStringValue(context);
        var value = valueString.AsSpan();
        var remove = removeString.AsSpan();
#else
        var valueString = input.ToStringValue(context);
        var value = valueString;
        var remove = arguments.At(0).ToStringValue(context);
#endif
        var index = value.LastIndexOf(remove, StringComparison.Ordinal);

        if (index == -1)
        {
            return UnchangedString(input, context);
        }

        var argument = arguments.At(1);
#if NET6_0_OR_GREATER
        var insert = argument.ToStringValue(context);
        context.EnsureOutputSize((long)value.Length - remove.Length + insert.Length);
        var concat = string.Concat(value.Slice(0, index), insert, value.Slice(index + remove.Length));
#else
        var insert = argument.ToStringValue(context);
        context.EnsureOutputSize((long)value.Length - remove.Length + insert.Length);
        var concat = string.Concat(value.Substring(0, index), insert, value.Substring(index + remove.Length));
#endif
        return CreateStringValue(concat, input, valueString, index, remove.Length, argument, insert);
    }

    public static ValueTask<FluidValue> Slice(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("slice", min: 1, max: 2, arguments);

        var firstArgument = arguments.At(0);

        // Like Liquid, strings are read like Ruby's Integer(): "0x2" is 2, and "2147483648" is as large as an int gets.
        if (!NumberConversions.TryToInt32Saturated(firstArgument, context, out var requestedStartIndex))
        {
            throw new LiquidException("Slice: offset argument is an invalid number");
        }

        var requestedLength = 1;

        if (arguments.Count > 1)
        {
            var secondArgument = arguments.At(1);
            if (!secondArgument.IsNil() && !NumberConversions.TryToInt32Saturated(secondArgument, context, out requestedLength))
            {
                throw new LiquidException("Slice: length argument is not a number");
            }
        }

        // Like Liquid, a range is sliced as its string representation, e.g. "1..5".
        if (input.Type == FluidValues.Array && input is not RangeValue)
        {
            if (requestedLength <= 0)
            {
                return ArrayValue.Empty;
            }

            // Indexed arrays only read the items in the slice.
            if (input is IFluidArray sourceArray)
            {
                return SliceArray(sourceArray, requestedStartIndex, requestedLength, context);
            }

            return SliceArrayAsync(input, requestedStartIndex, requestedLength, context);
        }
        else
        {
            if (requestedLength <= 0)
            {
                return BlankValue.Instance;
            }

            var sourceString = input.ToStringValue(context);

            // Like Liquid, indices and lengths are in code points. They only differ from chars when there
            // are surrogates before the end of the slice, or anywhere for an index from the end.
            var hasSurrogates = requestedStartIndex < 0
                ? CodePoints.HasSurrogates(sourceString.AsSpan())
                : CodePoints.HasSurrogates(sourceString.AsSpan(0, (int)Math.Min(sourceString.Length, (long)requestedStartIndex + requestedLength)));
            var sourceStringLength = hasSurrogates ? CodePoints.Count(sourceString) : sourceString.Length;

            if (requestedStartIndex < -sourceStringLength)
            {
                return BlankValue.Instance;
            }

            var startIndex = requestedStartIndex < 0 ? Math.Max(sourceStringLength + requestedStartIndex, 0) : Math.Min(requestedStartIndex, sourceStringLength);
            var length = requestedLength > sourceStringLength - startIndex
                ? sourceStringLength - startIndex
                : requestedLength;

            if (hasSurrogates)
            {
                var charStart = CodePoints.ToCharIndex(sourceString, startIndex);
                var charEnd = CodePoints.ToCharIndex(sourceString, startIndex + length);
                return CreateSubstringValue(sourceString.Substring(charStart, charEnd - charStart), input, charStart);
            }

            return CreateSubstringValue(sourceString.Substring(startIndex, length), input, startIndex);
        }
    }

    private static async ValueTask<FluidValue> SliceArrayAsync(FluidValue input, int requestedStartIndex, int requestedLength, TemplateContext context)
    {
        return SliceArray(await ArrayValue.ToFluidArrayAsync(input, context), requestedStartIndex, requestedLength, context);
    }

    private static ArrayValue SliceArray(IFluidArray sourceArray, int requestedStartIndex, int requestedLength, TemplateContext context)
    {
        var sourceLength = sourceArray.Count;

        if (requestedStartIndex < -sourceLength)
        {
            return ArrayValue.Empty;
        }

        var startIndex = requestedStartIndex < 0 ? Math.Max(sourceLength + requestedStartIndex, 0) : Math.Min(requestedStartIndex, sourceLength);
        var length = Math.Min(requestedLength, sourceLength - startIndex);

        if (length <= 0)
        {
            return ArrayValue.Empty;
        }

        context.EnsureCollectionSize(length);

        var items = new FluidValue[length];
        for (var i = 0; i < length; i++)
        {
            items[i] = sourceArray[startIndex + i] ?? NilValue.Instance;
        }

        return ArrayValue.Create(items);
    }

    public static ValueTask<FluidValue> Split(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("split", expected: 1, arguments);

        string[] strings;

        var stringInput = input.ToStringValue(context);
        var separator = arguments.At(0).ToStringValue(context);

        // Golden Liquid: splitting an empty string yields an empty array
        if (stringInput.Length == 0)
        {
            return ArrayValue.Empty;
        }

        if (separator == "")
        {
            // Like Liquid, a string is split in code points: a surrogate pair stays together.
            var hasSurrogates = CodePoints.HasSurrogates(stringInput.AsSpan());
            var count = hasSurrogates ? CodePoints.Count(stringInput) : stringInput.Length;
            context.EnsureCollectionSize(count);
            strings = new string[count];

            for (int i = 0, j = 0; i < stringInput.Length; j++)
            {
                var width = hasSurrogates ? CodePoints.Width(stringInput, i) : 1;
                strings[j] = width == 1 ? stringInput[i].ToString() : stringInput.Substring(i, width);
                i += width;
            }
        }
        else if (separator == " ")
        {
            // Like Liquid (Ruby's awk-style split), a single-space separator splits on Liquid's whitespace
            var parts = new List<string>();
            var start = -1;

            for (var i = 0; i < stringInput.Length; i++)
            {
                if (LiquidWhiteSpace.IsWhiteSpace(stringInput[i]))
                {
                    if (start != -1)
                    {
                        context.EnsureCollectionSize((long)parts.Count + 1);
                        parts.Add(stringInput.Substring(start, i - start));
                        start = -1;
                    }
                }
                else if (start == -1)
                {
                    start = i;
                }
            }

            if (start != -1)
            {
                context.EnsureCollectionSize((long)parts.Count + 1);
                parts.Add(stringInput.Substring(start));
            }

            strings = parts.ToArray();
        }
        else
        {
            var parts = 1;
            var index = 0;
            while ((index = stringInput.IndexOf(separator, index, StringComparison.Ordinal)) >= 0)
            {
                parts++;
                context.EnsureCollectionSize(parts);
                index += separator.Length;
            }

            strings = stringInput.Split(separator, StringSplitOptions.None);

            // Like Ruby's String#split, drop trailing empty strings: "a,b," gives ["a", "b"].
            var length = strings.Length;
            while (length > 0 && strings[length - 1].Length == 0)
            {
                length--;
            }

            if (length < strings.Length)
            {
                Array.Resize(ref strings, length);
            }
        }

        context.EnsureCollectionSize(strings.Length);
        var values = new FluidValue[strings.Length];
        for (var i = 0; i < strings.Length; i++)
        {
            values[i] = StringValue.Create(strings[i]);
        }

        return ArrayValue.Create(values);
    }

    public static ValueTask<FluidValue> Squish(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("squish", expected: 0, arguments);

        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        // Like Ruby's strip.gsub(/\s+/, ' '): trim (whitespace and NUL), then collapse each whitespace run
        // into a single space.
        var source = input.ToStringValue(context);
        var first = 0;
        var last = source.Length - 1;

        while (first <= last && LiquidWhiteSpace.IsTrimmed(source[first]))
        {
            first++;
        }

        while (last >= first && LiquidWhiteSpace.IsTrimmed(source[last]))
        {
            last--;
        }

        var builder = new ValueStringBuilder(stackalloc char[256]);
        var pendingSpace = false;
        var mixed = IsMixed(input);
        var ranges = new RawRangesBuilder();

        for (var i = first; i <= last; i++)
        {
            var c = source[i];

            if (IsAsciiWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }

            if (mixed)
            {
                // A space is encoded like the white space that it replaces.
                ranges.Add(input, pendingSpace ? i - 1 : i, pendingSpace ? 2 : 1);
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        if (builder.AsSpan().SequenceEqual(source.AsSpan()))
        {
            // Nothing was changed.
            builder.Dispose();
            return UnchangedString(input, context);
        }

        var result = builder.ToString();
        return mixed ? ranges.ToValue(result) : CreateStringValue(result, input);

        static bool IsAsciiWhiteSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';
    }

    /// <summary>
    /// Removes Liquid's whitespace and NUL, like Ruby's strip, lstrip and rstrip: other Unicode spaces are kept.
    /// </summary>
    private static FluidValue TrimLiquidWhiteSpace(FluidValue input, TemplateContext context, bool start, bool end)
    {
        var value = input.ToStringValue(context);
        var first = 0;
        var last = value.Length - 1;

        while (start && first <= last && LiquidWhiteSpace.IsTrimmed(value[first]))
        {
            first++;
        }

        while (end && last >= first && LiquidWhiteSpace.IsTrimmed(value[last]))
        {
            last--;
        }

        var trimmed = first == 0 && last == value.Length - 1 ? value : value.Substring(first, last - first + 1);
        return CreateSubstringValue(trimmed, input, first);
    }

    public static ValueTask<FluidValue> Strip(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("strip", expected: 0, arguments);

        return TrimLiquidWhiteSpace(input, context, start: true, end: true);
    }

    public static ValueTask<FluidValue> StripNewLines(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("strip_newlines", expected: 0, arguments);

        var value = input.ToStringValue(context);
        var result = value;

        // Like Liquid, \r\n and \n are new lines, a lone \r isn't.
        if (result.Contains('\n'))
        {
            result = result.Replace("\r\n", "").Replace("\n", "");
        }

        return CreateNewLinesValue(result, input, value, 0);
    }

    public static ValueTask<FluidValue> Truncate(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        // Often called for every item of a loop, so the arguments are only read once.
        var count = arguments.Count;

        if (count > 2)
        {
            LiquidException.ThrowFilterArgumentsCount("truncate", min: 0, max: 2, arguments);
        }

        // Like Liquid, nil is returned before the arguments are checked.
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        var inputStr = input.ToStringValue(context);

        if (inputStr == null)
        {
            return StringValue.Empty;
        }

        // If first argument is not provided, use default of 50
        // If first argument is nil (undefined variable), throw error per Golden Liquid spec
        int length;
        if (count == 0)
        {
            length = 50; // Default length
        }
        else
        {
            var firstArg = arguments.At(0);

            if (firstArg.IsNil())
            {
                throw new LiquidException("truncate: cannot convert nil to number");
            }

            length = ToLengthArgument("truncate", firstArg, context);
        }

        if (inputStr.Length <= length)
        {
            return UnchangedString(input, context);
        }

        // Like Liquid, lengths are in code points. They only differ from chars when there are surrogates
        // before the cut, so only the start of the string is read.
        var hasSurrogates = length >= 0 && CodePoints.HasSurrogates(inputStr.AsSpan(0, (int)Math.Min(inputStr.Length, (long)length + 1)));

        if (hasSurrogates && CodePoints.ToCharIndex(inputStr, length) >= inputStr.Length)
        {
            return UnchangedString(input, context);
        }

        // If second argument is not provided, use default "..."
        // If second argument is nil (undefined variable), use empty string per Golden Liquid spec
        // The default is a constant, so it isn't encoded when the input isn't.
        var ellipsis = RawEllipsis;
        string ellipsisStr;
        int ellipsisLength;
        if (count < 2)
        {
            ellipsisStr = EllipsisString; // Default ellipsis when not provided
            ellipsisLength = EllipsisString.Length;
        }
        else
        {
            ellipsis = arguments.At(1);
            ellipsisStr = ellipsis.IsNil()
                ? "" // Undefined variable means no ellipsis
                : ellipsis.ToStringValue(context);
            ellipsisLength = CodePoints.HasSurrogates(ellipsisStr.AsSpan()) ? CodePoints.Count(ellipsisStr) : ellipsisStr.Length;
        }

        // A length near int.MinValue would wrap around when the ellipsis is subtracted.
        var l = length > ellipsisLength ? length - ellipsisLength : 0;

        if (hasSurrogates)
        {
            l = CodePoints.ToCharIndex(inputStr, l);
        }

        context.EnsureOutputSize((long)l + ellipsisStr.Length);

#if NET6_0_OR_GREATER
        var concat = string.Concat(inputStr.AsSpan().Slice(0, l), ellipsisStr);
#else
        var concat = string.Concat(inputStr.Substring(0, l), ellipsisStr);
#endif
        return CreateStringValue(concat, input, inputStr, l, inputStr.Length - l, ellipsis, ellipsisStr);
    }

    // A length argument of truncate or truncatewords. Like Liquid, a string is read like Ruby's Integer(): "0x5" is 5,
    // and "5.5" or "abc" is invalid.
    private static int ToLengthArgument(string filter, FluidValue argument, TemplateContext context)
    {
        if (argument.Type == FluidValues.String)
        {
            if (!NumberConversions.TryParseInt32Saturated(argument.ToStringValue(context), out var parsed))
            {
                throw new LiquidException($"{filter}: invalid integer");
            }

            return parsed;
        }

        return NumberConversions.ToInt32Saturated(argument.ToNumberValue(context));
    }

    public static ValueTask<FluidValue> TruncateWords(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("truncate_words", min: 0, max: 2, arguments);

        // Like Liquid, nil is returned before the arguments are checked.
        if (input.IsNil())
        {
            return NilValue.Instance;
        }

        var source = input.ToStringValue(context);

        // If first argument is not provided, use default of 15
        // If first argument is nil (undefined variable), throw error per Golden Liquid spec
        var firstArg = arguments.At(0);
        int size;
        if (arguments.Count == 0)
        {
            size = 15; // Default word count
        }
        else if (firstArg.IsNil())
        {
            throw new LiquidException("truncatewords: cannot convert nil to number");
        }
        else
        {
            size = ToLengthArgument("truncatewords", firstArg, context);
        }

        if (size <= 0)
        {
            size = 1;
        }

        // If second argument is not provided, use default "..."
        // If second argument is nil (undefined variable), use empty string per Golden Liquid spec
        var secondArg = arguments.At(1);
        string ellipsis;
        if (arguments.Count < 2)
        {
            ellipsis = EllipsisString; // Default ellipsis when not provided
            secondArg = RawEllipsis;
        }
        else if (secondArg.IsNil())
        {
            ellipsis = ""; // Undefined variable means no ellipsis
        }
        else
        {
            ellipsis = secondArg.ToStringValue(context);
        }

        var mixed = HasMixedEncoding(input, secondArg, ellipsis);
        var ranges = new RawRangesBuilder();
        var chunks = new List<string>();
        long resultLength = 0;

        var length = source.Length;
        var i = 0;
        while (i < length && chunks.Count < size)
        {
            while (i < length && LiquidWhiteSpace.IsWhiteSpace(source[i]))
            {
                i++;
            }

            if (i == length)
            {
                break;
            }

            var start = i;
            while (i < length && !LiquidWhiteSpace.IsWhiteSpace(source[i]))
            {
                i++;
            }

            var chunkLength = i - start;
            context.EnsureCollectionSize((long)chunks.Count + 1);
            resultLength += chunkLength + (chunks.Count > 0 ? 1 : 0);
            context.EnsureOutputSize(resultLength);

            if (mixed)
            {
                // The space between two words is encoded like the white space that it replaces.
                var separatorLength = chunks.Count > 0 ? 1 : 0;
                ranges.Add(input, start - separatorLength, separatorLength + chunkLength);
            }

            chunks.Add(source.Substring(start, chunkLength));
        }

        // Like Liquid's input.split(" ", words + 1), anything after the last kept word, even whitespace,
        // is one more item: the input is truncated. Otherwise it is returned as it is.
        if (chunks.Count < size || i == length)
        {
            return UnchangedString(input, context);
        }

        context.EnsureOutputSize(resultLength + ellipsis.Length);
        chunks[^1] += ellipsis;
        var truncated = string.Join(" ", chunks);

        if (mixed)
        {
            ranges.Add(secondArg, 0, ellipsis.Length);
            return ranges.ToValue(truncated);
        }

        return CreateStringValue(truncated, input);
    }

    public static ValueTask<FluidValue> Upcase(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        LiquidException.ThrowFilterArgumentsCount("upcase", expected: 0, arguments);

        var source = input.ToStringValue(context);

        return CreateCaseValue(context.EnsureOutputSize(LiquidCase.ToUpper(source, context.CultureInfo), source), input, source, 0, LiquidCase.ToUpper, context.CultureInfo);
    }
}
