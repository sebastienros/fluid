using Fluid.Ast;
using Fluid.Filters;
using Fluid.Parser;
using Fluid.Values;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests
{
    /// <summary>
    /// <c>MaxOutputSize</c> limits what a template renders, and the strings it creates even when they are never written.
    /// <c>MaxCollectionSize</c> limits the arrays it creates.
    /// </summary>
    public class OutputLimitTests
    {
        private const int Limit = 1024;

        private static readonly FluidParser _parser = new();

        private static readonly TemplateOptions _options = CreateOptions(Limit);

        private static TemplateOptions CreateOptions(int maxOutputSize)
        {
            var options = new TemplateOptions
            {
                MaxOutputSize = maxOutputSize,
                CultureInfo = CultureInfo.InvariantCulture,
                TimeZone = TimeZoneInfo.Utc,
                MemberAccessStrategy = new UnsafeMemberAccessStrategy(),
                JsonSerializerOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping },
            };

            options.Filters.WithMoneyFilters();

            return options;
        }

        private static Task RenderAsync(string source, object model = null, int limit = Limit)
        {
            return _parser.Parse(source).RenderAsync(new TemplateContext(model ?? new object(), CreateOptions(limit))).AsTask();
        }

        private static async Task AssertLimitedAsync(string expression, object model = null)
        {
            var context = new TemplateContext(model ?? new object(), _options);
            var template = _parser.Parse("{% assign result = " + expression + " %}");

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => template.RenderAsync(context).AsTask());

            Assert.Contains("maximum template output size", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));

        [Theory]
        // Alignment
        [InlineData("{0,100000}")]
        [InlineData("{0,-100000}")]
        [InlineData("{0 , 100000 :F2}")]
        [InlineData("{0,600}{0,600}")]
        // Precision
        [InlineData("{0:C100000}")]
        [InlineData("{0:e100000}")]
        [InlineData("{0:F100000}")]
        [InlineData("{0:N100000}")]
        [InlineData("{0:P100000}")]
        [InlineData("{0:F600}{0:F600}")]
        public Task FormatStringIsLimited(string format)
        {
            return AssertLimitedAsync($"'{format}' | format_string: 1.5");
        }

        [Fact]
        public async Task FormatStringRepetitionIsLimited()
        {
            await AssertLimitedAsync("format | format_string: text", new { format = Repeat("{0}", 20), text = new string('a', 100) });
            await AssertLimitedAsync("format | format_string: text", new { format = new string('a', Limit + 1), text = "" });
            await AssertLimitedAsync("format | format_string: text", new { format = Repeat("{{", Limit + 1), text = "" });
        }

        [Theory]
        [InlineData("C100000")]
        [InlineData("E100000")]
        [InlineData("F100000")]
        [InlineData("n100000")]
        [InlineData("P100000")]
        // .NET ignores what follows a null character
        [InlineData("F100000\0abc")]
        [InlineData("F99999999999999999999")]
        public Task FormatNumberIsLimited(string format)
        {
            return AssertLimitedAsync("1 | format_number: format", new { format });
        }

        [Fact]
        public async Task CustomFormatsAreLimited()
        {
            await AssertLimitedAsync("1 | format_number: format", new { format = new string('0', Limit + 1) });
            await AssertLimitedAsync("'2026-01-02' | format_date: format", new { format = Repeat("dddd ", 200) });
        }

        [Theory]
        [InlineData("%2000000000d")]
        [InlineData("%2000000000L")]
        [InlineData("%2000000000N")]
        [InlineData("%2000000000n")]
        [InlineData("%2000000000t")]
        [InlineData("%99999999999999999999d")]
        [InlineData("%1024d%1024d")]
        [InlineData("%1024da")]
        public Task DateIsLimited(string format)
        {
            return AssertLimitedAsync($"'2026-01-02' | date: '{format}'");
        }

        [Theory]
        [InlineData("url_encode", '€', 200)]
        [InlineData("escape", '"', 200)]
        [InlineData("escape_once", '"', 200)]
        [InlineData("base64_encode", '€', 400)]
        [InlineData("base64_url_safe_encode", '€', 400)]
        [InlineData("newline_to_br", '\n', 200)]
        public Task EncodingsAreLimited(string filter, char c, int count)
        {
            return AssertLimitedAsync($"text | {filter}", new { text = new string(c, count) });
        }

        [Fact]
        public async Task HandleizeAndMoneyAreLimited()
        {
            await AssertLimitedAsync("text | handleize", new { text = Repeat("aB", 400) });
            await AssertLimitedAsync("10 | money_with_currency: currency", new { currency = new string('X', 600) });
        }

        [Theory]
        [InlineData("text | append: text")]
        [InlineData("text | prepend: text")]
        [InlineData("text | replace: 'aa', text")]
        [InlineData("text | replace_first: 'aa', text")]
        [InlineData("text | replace_last: 'aa', text")]
        [InlineData("text | truncatewords: 1, text")]
        [InlineData("items | join: text")]
        // Only the separators have characters
        [InlineData("blanks | join: text")]
        public Task StringFiltersAreLimited(string expression)
        {
            var text = new string('a', 600);

            return AssertLimitedAsync(expression, new { text, items = new[] { "b", "c", "d" }, blanks = new[] { "", "", "" } });
        }

        [Theory]
        [InlineData("{{ text }}{{ text }}")]
        [InlineData("{% capture c %}{{ text }}{{ text }}{% endcapture %}")]
        [InlineData("{% macro m() %}{{ text }}{{ text }}{% endmacro %}{% assign r = m() %}")]
        [InlineData("{% ifchanged %}{{ text }}{{ text }}{% endifchanged %}")]
        [InlineData("{% include 'partial' %}{% include 'partial' %}")]
        [InlineData("{% render 'partial', text: text %}{% render 'partial', text: text %}")]
        [InlineData("{% for i in (1..2000) %}a{% endfor %}")]
        [InlineData("{{ items }}")]
        public async Task OutputIsLimited(string source)
        {
            var options = CreateOptions(Limit);
            options.FileProvider = new Fluid.Tests.Mocks.MockFileProvider().Add("partial.liquid", "{{ text }}");

            var text = new string('a', 600);
            var context = new TemplateContext(new { text, items = new[] { text, text } }, options);
            var parser = new FluidParser(new FluidParserOptions { AllowFunctions = true });

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => parser.Parse(source).RenderAsync(context).AsTask());

            Assert.Contains("maximum template output size", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("contains")]
        [InlineData("startswith")]
        [InlineData("endswith")]
        [InlineData(">")]
        [InlineData("<=")]
        public Task ArraysConvertedByOperatorsAreLimited(string op)
        {
            var text = new string('a', 600);

            return Assert.ThrowsAsync<InvalidOperationException>(
                () => RenderAsync($"{{% if 'a' {op} items %}}{{% endif %}}", new { items = new[] { text, text } }));
        }

        [Fact]
        public async Task OutputOfTheMaximumSizeIsAllowed()
        {
            var context = new TemplateContext(CreateOptions(5));

            Assert.Equal("aabbb", await _parser.Parse("aa{{ 'bbb' }}").RenderAsync(context));
            Assert.Equal("aabbb", await _parser.Parse("aa{{ 'bbb' }}").RenderAsync(context));

            await Assert.ThrowsAsync<InvalidOperationException>(() => _parser.Parse("aa{{ 'bbbb' }}").RenderAsync(context).AsTask());
        }

        // What a custom tag can call
        public static TheoryData<string, Action<TextWriter>> WriterOverloads => new()
        {
            { "Write(string)", w => w.Write("abc") },
            { "Write(char[])", w => w.Write("abc".ToCharArray()) },
            { "Write(span)", w => w.Write("abc".AsSpan()) },
            { "WriteLine(string)", w => w.WriteLine("ab") },
            { "WriteAsync(string)", w => w.WriteAsync("abc").GetAwaiter().GetResult() },
            { "WriteAsync(char[])", w => w.WriteAsync("abc".ToCharArray(), 0, 3).GetAwaiter().GetResult() },
            { "WriteAsync(memory)", w => w.WriteAsync("abc".AsMemory()).GetAwaiter().GetResult() },
            { "WriteLineAsync(string)", w => w.WriteLineAsync("ab").GetAwaiter().GetResult() },
        };

        [Theory]
        [MemberData(nameof(WriterOverloads))]
        public async Task EveryWriterOverloadIsLimited(string name, Action<TextWriter> write)
        {
            Assert.NotNull(name);

            var output = new StringWriter { NewLine = "\n" };
            var template = new FluidTemplate(new CallbackStatement((w, encoder, context) =>
            {
                write(w);
                return new ValueTask<Completion>(Completion.Normal);
            }));

            var twice = new CompositeFluidTemplate(template, template);
            await ((IFluidTemplate)twice).RenderAsync(output, NullEncoder.Default, new TemplateContext(CreateOptions(6)));
            Assert.Equal(6, output.ToString().Length);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => ((IFluidTemplate)twice).RenderAsync(TextWriter.Null, NullEncoder.Default, new TemplateContext(CreateOptions(5))).AsTask());
        }

        [Fact]
        public async Task TheNewLineOfTheWriterIsKeptWithALimit()
        {
            // Not the one of any platform
            var output = new StringWriter { NewLine = "|" };
            IFluidTemplate template = new FluidTemplate(new CallbackStatement(async (w, encoder, context) =>
            {
                w.WriteLine();
                w.WriteLine("a");
                await w.WriteLineAsync("b");
                return Completion.Normal;
            }));

            await template.RenderAsync(output, NullEncoder.Default, new TemplateContext(CreateOptions(5)));

            Assert.Equal("|a|b|", output.ToString());
        }

        [Fact]
        public async Task TheWriterIsNotWrappedWithoutALimit()
        {
            TextWriter actual = null;
            var writer = new StringWriter();
            IFluidTemplate template = new FluidTemplate(new CallbackStatement((w, encoder, context) =>
            {
                actual = w;
                return new ValueTask<Completion>(Completion.Normal);
            }));

            await template.RenderAsync(writer, NullEncoder.Default, new TemplateContext());

            Assert.Same(writer, actual);
        }

        private static TemplateContext CreateCollectionContext(int maxCollectionSize)
        {
            var items = Enumerable.Range(0, 20).ToArray();
            return new TemplateContext(
                new { items, none = Array.Empty<int>(), text = string.Join(",", items) },
                new TemplateOptions { MaxCollectionSize = maxCollectionSize, MemberAccessStrategy = new UnsafeMemberAccessStrategy() });
        }

        [Theory]
        [InlineData("(1..10)", 10)]
        [InlineData("(-4..5)", 10)]
        [InlineData("'1,2,3' | split: ','", 3)]
        [InlineData("'1234' | split: ''", 4)]
        [InlineData("'1234' | reverse", 4)]
        [InlineData("items | concat: items", 40)]
        [InlineData("items | concat: 'a'", 21)]
        [InlineData("'a' | concat: items", 21)]
        public async Task CollectionsAreLimited(string expression, int size)
        {
            var template = _parser.Parse("{% assign result = " + expression + " %}{{ result.size }}");

            Assert.Equal(size.ToString(), await template.RenderAsync(CreateCollectionContext(0)));
            Assert.Equal(size.ToString(), await template.RenderAsync(CreateCollectionContext(size)));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => template.RenderAsync(CreateCollectionContext(size - 1)).AsTask());

            Assert.Contains("maximum materialized collection size", exception.Message);
        }

        [Theory]
        [InlineData("{% for i in (1..2000000000) %}{% break %}{% endfor %}")]
        // The number of items is larger than an integer
        [InlineData("{% for i in (-2000000000..2000000000) %}{% break %}{% endfor %}")]
        [InlineData("{% tablerow i in (1..2000000000) %}{% break %}{% endtablerow %}")]
        [InlineData("{% assign l = 'a,b' | split: ',' %}{% for i in (1..40) %}{% assign l = l | concat: l %}{% endfor %}")]
        public Task CollectionsAreLimitedBeforeExhaustingTheMemory(string source)
        {
            return Assert.ThrowsAsync<InvalidOperationException>(
                () => _parser.Parse(source).RenderAsync(CreateCollectionContext(100)).AsTask());
        }

        [Theory]
        [InlineData("items")]
        [InlineData("items | sort")]
        [InlineData("items | reverse")]
        [InlineData("items | uniq")]
        [InlineData("items | concat: none")]
        public async Task LargeCollectionsOfTheModelAreAllowedWhenTheyDoNotGrow(string expression)
        {
            var template = _parser.Parse("{% assign l = " + expression + " %}{% for i in l %}x{% endfor %}");

            Assert.Equal(new string('x', 20), await template.RenderAsync(CreateCollectionContext(10)));
        }

        public static TheoryData<string> SingleCallAmplifications =>
        [
            "'{0:F20000000}' | format_string: 1",
            "1 | format_number: 'F20000000'",
            "'2026-01-02' | date: '%20000000d'",
            "ones | replace: 'a', ones",
            "items | join",
            "items | json",
            "items | upcase",
            "dictionary | json",
        ];

        // Each of these would allocate about 40 MB if the size was only checked once the string is created.
        [Theory]
        [MemberData(nameof(SingleCallAmplifications))]
        public void LimitIsCheckedBeforeAllocating(string expression)
        {
            var items = new ArrayValue(Enumerable.Repeat((FluidValue)StringValue.Create(new string('a', 1000)), 20_000).ToArray());

            var context = new TemplateContext(_options);
            context.SetValue("ones", new string('a', 4_500));
            context.SetValue("items", items);
            context.SetValue("dictionary", FluidValue.Create(new Dictionary<string, object> { ["items"] = items }, _options));

            var template = _parser.Parse("{% assign result = " + expression + " %}");

            var before = GC.GetAllocatedBytesForCurrentThread();
            var task = template.RenderAsync(context);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(task.IsFaulted);
            Assert.IsType<InvalidOperationException>(task.AsTask().Exception.InnerException);
            Assert.InRange(allocated, 0, 4_000_000);
        }

        [Theory]
        [InlineData("'Hello {0}!' | format_string: 'world'", "Hello world!")]
        [InlineData("'{{{0}}}' | format_string: 'x'", "{x}")]
        [InlineData("'{0,5}|{0,-5}|' | format_string: 'x'", "    x|x    |")]
        [InlineData("'{0,6:F2}' | format_string: 3.5", "  3.50")]
        [InlineData("'{0,4}' | format_string: nil", "    ")]
        [InlineData("1.5 | format_number: 'G29'", "1.5")]
        [InlineData("1.5 | format_number: 'F3'", "1.500")]
        [InlineData("'2026-01-02T03:04:05+00:00' | date: '%Y-%m-%d %z'", "2026-01-02 +0000")]
        [InlineData("'2026-01-02' | date: '%5d'", "00002")]
        [InlineData("'2026-01-02' | format_date: 'yyyy'", "2026")]
        [InlineData("'<' | escape", "&lt;")]
        [InlineData("'€' | url_encode", "%E2%82%AC")]
        [InlineData("'€€€€' | json", "\"€€€€\"")]
        [InlineData("'a-b' | replace: '-', '--'", "a--b")]
        [InlineData("'a-b' | append: 'c'", "a-bc")]
        [InlineData("'a b' | split: ' ' | join: '--'", "a--b")]
        [InlineData("10 | money", "$10.00")]
        public async Task ResultsOfTheMaximumSizeAreAllowed(string expression, string expected)
        {
            var source = "{{ " + expression + " }}";

            Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext(CreateOptions(expected.Length))));

            await Assert.ThrowsAsync<InvalidOperationException>(() => RenderAsync(source, limit: expected.Length - 1));
        }

        [Theory]
        [InlineData("text | strip | slice: 0, 5")]
        [InlineData("text | downcase | escape | escape_once | url_encode | slice: 0, 5")]
        [InlineData("items | first | slice: 0, 5")]
        [InlineData("missing | default: text | slice: 0, 5")]
        [InlineData("text | replace: 'aa', 'a' | slice: 0, 5")]
        [InlineData("text | replace_first: 'aa', 'a' | slice: 0, 5")]
        [InlineData("text | append: '' | slice: 0, 5")]
        public async Task LargeStringsOfTheModelAreAllowedWhenTheyDoNotGrow(string expression)
        {
            var text = new string('a', Limit * 2);
            var context = new TemplateContext(new { text, items = new[] { text } }, _options);

            Assert.Equal("aaaaa", await _parser.Parse("{{ " + expression + " }}").RenderAsync(context));
        }

        [Theory]
        [InlineData("{0")]
        [InlineData("0}")]
        [InlineData("{1}")]
        [InlineData("{0,abc}")]
        [InlineData("{0:{}")]
        public async Task InvalidFormatsThrowTheSameExceptionWithALimit(string format)
        {
            var template = _parser.Parse("{{ format | format_string: 'x' }}");

            foreach (var limit in new[] { 0, Limit })
            {
                var context = new TemplateContext(new { format }, CreateOptions(limit));
                await Assert.ThrowsAsync<FormatException>(() => template.RenderAsync(context).AsTask());
            }
        }

        [Theory]
        [InlineData("'{0} {1} {2}' | format_string: 1.5, 'x', true")]
        [InlineData("'{0:N2}|{0,12:N2}|{0,-12:C}|' | format_string: 1234.5, culture: 'de-DE'")]
        [InlineData("'{0}|{0:D}|{0:yyyy MMMM}' | format_string: date, culture: 'fr-FR'")]
        [InlineData("'{0:F2}}}' | format_string: 1.5")]
        [InlineData("'[{0}|{0,3}|{1}]' | format_string: nil, items")]
        public async Task FormatStringIsTheSameWithAndWithoutALimit(string expression)
        {
            var template = _parser.Parse("{{ " + expression + " }}");
            var model = new { date = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), items = new[] { 1, 2 } };

            var limited = await template.RenderAsync(new TemplateContext(model, _options));
            var unlimited = await template.RenderAsync(new TemplateContext(model, _options) { MaxOutputSize = 0 });

            Assert.Equal(unlimited, limited);
        }

        [Fact]
        public async Task FormatStringKeepsTheExceptionsOfItsArguments()
        {
            var context = new TemplateContext(new { value = new Throwing() }, _options);

            var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => _parser.Parse("{{ '{0}' | format_string: value }}").RenderAsync(context).AsTask());

            Assert.Equal("argument", exception.ParamName);
        }

        private sealed class Throwing
        {
            public override string ToString() => throw new ArgumentOutOfRangeException("argument");
        }

        [Fact]
        public async Task FiltersAreUnlimitedByDefault()
        {
            var template = _parser.Parse("{% assign s = '{0,2000}{0:F2000}' | format_string: 1 %}{{ s.size }}");

            Assert.Equal("4002", await template.RenderAsync(new TemplateContext()));
        }
    }
}
