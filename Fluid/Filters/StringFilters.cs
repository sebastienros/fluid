using Fluid.Utils;
using Fluid.Values;

namespace Fluid.Filters
{
    public static class StringFilters
    {
        private const string EllipsisString = "...";
        // The default is a constant, so it isn't encoded when the input isn't.
        private static readonly StringValue Ellipsis = new StringValue(EllipsisString, encode: false);
        private static readonly NumberValue DefaultTruncateLength = NumberValue.Create(50);

        private static StringValue CreateStringValue(string value, FluidValue input)
        {
            return input is StringValue stringValue
                ? new StringValue(value, stringValue.Encode)
                : new StringValue(value);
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
        private static StringValue CreateStringValue(string value, FluidValue input, string inputText, int index, int removedLength, FluidValue argument, string argumentText)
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
        private static StringValue CreateSubstringValue(string value, FluidValue input, int start)
        {
            if (!IsMixed(input))
            {
                return CreateStringValue(value, input);
            }

            var ranges = new RawRangesBuilder();
            ranges.Add(input, start, value.Length);
            return ranges.ToValue(value);
        }

        // Creates the result of a filter that changed the case of its input. .NET converts each character to a single one,
        // so the parts are at the same place.
        private static StringValue CreateCaseValue(string value, FluidValue input, string inputText)
        {
            return IsMixed(input) && value.Length != inputText.Length
                ? new StringValue(value)
                : CreateSubstringValue(value, input, 0);
        }

        // Creates the result of a filter that replaced every occurrence of a non-empty string, when its parts are tracked.
        private static StringValue CreateReplacedValue(string value, FluidValue input, string inputText, string oldValue, FluidValue argument, string newValue)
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
            filters.AddFilter("strip", Strip);
            filters.AddFilter("strip_newlines", StripNewLines);
            filters.AddFilter("truncate", Truncate);
            filters.AddFilter("truncatewords", TruncateWords);
            filters.AddFilter("upcase", Upcase);

            return filters;
        }

        public static ValueTask<FluidValue> Append(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var left = input.ToStringValue(context);
            var right = arguments.At(0).ToStringValue(context);
            return CreateStringValue(context.EnsureOutputSize(left + right, left), input, left, left.Length, 0, arguments.At(0), right);
        }

        public static ValueTask<FluidValue> Capitalize(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var source = value.ToCharArray();

            if (source.Length > 0 && char.IsLetter(source[0]))
            {
                source[0] = char.ToUpper(source[0], context.CultureInfo);
            }

            return CreateCaseValue(new string(source), input, value);
        }

        public static ValueTask<FluidValue> Downcase(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            return CreateCaseValue(value.ToLower(context.CultureInfo), input, value);
        }

        public static ValueTask<FluidValue> LStrip(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var trimmed = value.TrimStart();
            return CreateSubstringValue(trimmed, input, value.Length - trimmed.Length);
        }

        public static ValueTask<FluidValue> RStrip(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            return CreateSubstringValue(input.ToStringValue(context).TrimEnd(), input, 0);
        }

        public static ValueTask<FluidValue> NewLineToBr(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var result = value
                .Replace("\r\n", "<br />")
                .Replace("\n", "<br />");

            context.EnsureOutputSize(result, value);

            if (!IsMixed(input))
            {
                return CreateStringValue(result, input);
            }

            var ranges = new RawRangesBuilder();
            var last = 0;
            int index;
            while ((index = value.IndexOf('\n', last)) >= 0)
            {
                var start = index > last && value[index - 1] == '\r' ? index - 1 : index;
                ranges.Add(input, last, start - last);
                ranges.AddReplacement(input, start, index + 1 - start, "<br />".Length);
                last = index + 1;
            }

            ranges.Add(input, last, value.Length - last);
            return ranges.ToValue(result);
        }

        public static ValueTask<FluidValue> Prepend(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var left = arguments.At(0).ToStringValue(context);
            var right = input.ToStringValue(context);
            return CreateStringValue(context.EnsureOutputSize(left + right, right), input, right, 0, 0, arguments.At(0), left);
        }

        public static ValueTask<FluidValue> RemoveFirst(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var remove = arguments.At(0).ToStringValue(context);
            var value = input.ToStringValue(context);

            var index = value.IndexOf(remove);

            if (index != -1)
            {
                return CreateStringValue(value.Remove(index, remove.Length), input, value, index, remove.Length, NilValue.Instance, "");
            }

            return input;
        }

        public static ValueTask<FluidValue> Remove(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var argument = arguments.At(0).ToStringValue(context);

            if (String.IsNullOrEmpty(argument))
            {
                return CreateSubstringValue(input.ToStringValue(context), input, 0);
            }

            var value = input.ToStringValue(context);
            var result = value.Replace(argument, "");

            return IsMixed(input)
                ? CreateReplacedValue(result, input, value, argument, NilValue.Instance, "")
                : CreateStringValue(result, input);
        }

        public static ValueTask<FluidValue> RemoveLast(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var remove = arguments.At(0).ToStringValue(context);
            var value = input.ToStringValue(context);

            var index = value.LastIndexOf(remove);

            if (index != -1)
            {
                return CreateStringValue(value.Remove(index, remove.Length), input, value, index, remove.Length, NilValue.Instance, "");
            }

            return input;
        }

        public static ValueTask<FluidValue> ReplaceFirst(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var inputText = input.ToStringValue(context);
#if NET6_0_OR_GREATER
            var value = inputText.AsSpan();
            var remove = arguments.At(0).ToStringValue(context).AsSpan();
#else
            var value = inputText;
            var remove = arguments.At(0).ToStringValue(context);
#endif
            var index = value.IndexOf(remove);

            if (index == -1)
            {
                return input;
            }

            var argument = arguments.At(1);
            var insert = argument.ToStringValue(context);
#if NET6_0_OR_GREATER
            var concat = string.Concat(value.Slice(0, index), insert, value.Slice(index + remove.Length));
#else
            var concat = string.Concat(value.Substring(0, index), insert, value.Substring(index + remove.Length));
#endif
            return CreateStringValue(context.EnsureOutputSize(concat, inputText), input, inputText, index, remove.Length, argument, insert);
        }

        public static ValueTask<FluidValue> Replace(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var oldValue = arguments.At(0).ToStringValue(context);
            var argument = arguments.At(1);
            var newValue = argument.ToStringValue(context);

            EnsureReplaceSize(value, oldValue, newValue, context);

            // Throws when oldValue is empty.
            var replaced = value.Replace(oldValue, newValue);

            return HasMixedEncoding(input, argument, newValue)
                ? CreateReplacedValue(replaced, input, value, oldValue, argument, newValue)
                : CreateStringValue(replaced, input);
        }

        // Each occurrence can be replaced by a large string, so the size is checked before replacing them.
        private static void EnsureReplaceSize(string value, string oldValue, string newValue, TemplateContext context)
        {
            if (context == null || context.MaxOutputSize <= 0 || string.IsNullOrEmpty(oldValue) || newValue == null || newValue.Length <= oldValue.Length)
            {
                return;
            }

            var size = (long)value.Length;

            for (var index = 0; (index = value.IndexOf(oldValue, index, StringComparison.Ordinal)) >= 0; index += oldValue.Length)
            {
                size += newValue.Length - oldValue.Length;
                context.EnsureOutputSize(size);
            }
        }

        public static ValueTask<FluidValue> ReplaceLast(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var inputText = input.ToStringValue(context);
#if NET6_0_OR_GREATER
            var value = inputText.AsSpan();
            var remove = arguments.At(0).ToStringValue(context).AsSpan();
#else
            var value = inputText;
            var remove = arguments.At(0).ToStringValue(context);
#endif
            var index = value.LastIndexOf(remove);

            if (index == -1)
            {
                return input;
            }

            var argument = arguments.At(1);
            var insert = argument.ToStringValue(context);
#if NET6_0_OR_GREATER
            var concat = string.Concat(value.Slice(0, index), insert, value.Slice(index + remove.Length));
#else
            var concat = string.Concat(value.Substring(0, index), insert, value.Substring(index + remove.Length));
#endif
            return CreateStringValue(context.EnsureOutputSize(concat, inputText), input, inputText, index, remove.Length, argument, insert);
        }

        public static ValueTask<FluidValue> Slice(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var firstArgument = arguments.At(0);
            var secondArgument = arguments.At(1);

            if (!firstArgument.IsInteger())
            {
                throw new ArgumentException("Slice: offset argument is an invalid number");
            }

            if (arguments.Count > 1 && !secondArgument.IsInteger())
            {
                throw new ArgumentException("Slice: length argument is not a number");
            }

            var requestedStartIndex = Convert.ToInt32(firstArgument.ToNumberValue());
            var requestedLength = Convert.ToInt32(secondArgument.Or(NumberValue.Create(1)).ToNumberValue());

            if (input.Type == FluidValues.Array)
            {
                if (requestedLength <= 0)
                {
                    return ArrayValue.Empty;
                }

                var sourceArray = ((ArrayValue)input).Values;

                var sourceLength = sourceArray.Count;

                if (requestedStartIndex < -sourceLength)
                {
                    return ArrayValue.Empty;
                }

                var startIndex = requestedStartIndex < 0 ? Math.Max(sourceLength + requestedStartIndex, 0) : Math.Min(requestedStartIndex, sourceLength);
                var length = Math.Min(requestedLength, sourceLength - startIndex);

                return new ArrayValue(sourceArray.Skip(startIndex).Take(length).ToArray());
            }
            else
            {
                if (requestedLength <= 0)
                {
                    return BlankValue.Instance;
                }

                var sourceString = input.ToStringValue(context);

                var sourceStringLength = sourceString.Length;

                if (requestedStartIndex < -sourceStringLength)
                {
                    return BlankValue.Instance;
                }

                var startIndex = requestedStartIndex < 0 ? Math.Max(sourceStringLength + requestedStartIndex, 0) : Math.Min(requestedStartIndex, sourceStringLength);
                var length = requestedLength + startIndex > sourceStringLength
                    ? sourceStringLength - startIndex
                    : requestedLength;

                return CreateSubstringValue(sourceString.Substring(startIndex, length), input, startIndex);
            }
        }

        public static ValueTask<FluidValue> Split(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            string[] strings;

            var stringInput = input.ToStringValue(context);
            var separator = arguments.At(0).ToStringValue(context);

            if (separator == "")
            {
                context?.EnsureCollectionSize(stringInput.Length);

                strings = new string[stringInput.Length];

                for (var i = 0; i < stringInput.Length; i++)
                {
                    strings[i] = stringInput[i].ToString();
                }
            }
            else
            {
                strings = stringInput.Split(separator, StringSplitOptions.RemoveEmptyEntries);
                context?.EnsureCollectionSize(strings.Length);
            }

            var values = new FluidValue[strings.Length];
            for (var i = 0; i < strings.Length; i++)
            {
                values[i] = StringValue.Create(strings[i]);
            }

            return new ArrayValue(values);
        }

        public static ValueTask<FluidValue> Strip(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var trimmed = value.Trim();

            var start = 0;
            while (start < value.Length - trimmed.Length && char.IsWhiteSpace(value[start]))
            {
                start++;
            }

            return CreateSubstringValue(trimmed, input, start);
        }

        public static ValueTask<FluidValue> StripNewLines(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            var result = value;

            if (result.Contains('\r'))
            {
                result = result.Replace("\r", "");
            }
            if (result.Contains('\n'))
            {
                result = result.Replace("\n", "");
            }

            if (!IsMixed(input))
            {
                return CreateStringValue(result, input);
            }

            var ranges = new RawRangesBuilder();
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != '\r' && value[i] != '\n')
                {
                    ranges.Add(input, i, 1);
                }
            }

            return ranges.ToValue(result);
        }

        public static ValueTask<FluidValue> Truncate(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            if (input.IsNil())
            {
                return StringValue.Empty;
            }

            var inputStr = input.ToStringValue(context);

            if (inputStr == null)
            {
                return StringValue.Empty;
            }

            var length = Convert.ToInt32(arguments.At(0).Or(DefaultTruncateLength).ToNumberValue());

            if (inputStr.Length <= length)
            {
                return input;
            }

            var ellipsis = arguments.At(1).Or(Ellipsis);
            var ellipsisStr = ellipsis.ToStringValue(context);

            var l = Math.Max(0, length - ellipsisStr.Length);

#if NET6_0_OR_GREATER
            var concat = string.Concat(inputStr.AsSpan().Slice(0, l), ellipsisStr);
#else
            var concat = string.Concat(inputStr.Substring(0, l), ellipsisStr);
#endif
            return CreateStringValue(concat, input, inputStr, l, inputStr.Length - l, ellipsis, ellipsisStr);
        }

        public static ValueTask<FluidValue> TruncateWords(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var source = input.ToStringValue(context);

            // Default value is 15
            // c.f. https://github.com/Shopify/liquid/blob/81f44e36be5f2110c26b6532fd4ccd22edaf59f2/lib/liquid/standardfilters.rb#L233
            var size = Convert.ToInt32(arguments.At(0).Or(NumberValue.Create(15)).ToNumberValue());

            if (size <= 0)
            {
                size = 1;
            }

            var argument = arguments.At(1).Or(Ellipsis);
            var ellipsis = argument.ToStringValue(context);
            var mixed = HasMixedEncoding(input, argument, ellipsis);
            var ranges = new RawRangesBuilder();

            var chunks = new List<string>();

            var length = source.Length;
            for (var i = 0; i < length && chunks.Count < size;)
            {
                while (i < length && char.IsWhiteSpace(source[i++])) ;
                var start = i - 1;
                while (i < length && !char.IsWhiteSpace(source[i++])) ;
                var chunkLength = i - start - (i < length ? 1 : 0);

                if (mixed)
                {
                    // The space between two words is encoded like the white space that it replaces.
                    var separatorLength = chunks.Count > 0 ? 1 : 0;
                    ranges.Add(input, start - separatorLength, separatorLength + chunkLength);
                }

                chunks.Add(source.Substring(start, chunkLength));
            }

            if (chunks.Count >= size)
            {
                chunks[^1] += ellipsis;

                if (mixed)
                {
                    ranges.Add(argument, 0, ellipsis.Length);
                }
            }

            var truncated = context.EnsureOutputSize(string.Join(" ", chunks), source);

            return mixed ? ranges.ToValue(truncated) : CreateStringValue(truncated, input);
        }

        public static ValueTask<FluidValue> Upcase(FluidValue input, FilterArguments arguments, TemplateContext context)
        {
            var value = input.ToStringValue(context);
            return CreateCaseValue(value.ToUpper(context.CultureInfo), input, value);
        }
    }
}
