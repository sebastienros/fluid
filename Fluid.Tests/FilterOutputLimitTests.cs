using Fluid.Values;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests;

/// <summary>
/// <c>MaxOutputSize</c> also limits the strings that filters create, even when they are assigned and never written.
/// </summary>
public class FilterOutputLimitTests
{
    private const int Limit = 1024;

    private static readonly FluidParser _parser = new();

    private static readonly TemplateOptions _options = new TemplateOptionsBuilder()
        .WithMoneyFilters()
        .WithMaxOutputSize(Limit)
        .WithCultureInfo(CultureInfo.InvariantCulture)
        .WithTimeZone(TimeZoneInfo.Utc)
        .Build();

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
    // Only integers too large for a decimal are formatted as integers, and are padded by all of these
    [InlineData("{1:D100000}")]
    [InlineData("{1:G100000}")]
    [InlineData("{1:R100000}")]
    [InlineData("{1:X100000}")]
    public Task FormatStringIsLimited(string format)
    {
        return AssertLimitedAsync($"'{format}' | format_string: 1.5, 100000000000000000000000000000000");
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
    [InlineData("%1024d%1024d")]
    [InlineData("%1024L%1024L")]
    [InlineData("%1024N%1024N")]
    [InlineData("%1024a%1024a")]
    [InlineData("%1024z%1024z")]
    [InlineData("%1024c%1024c")]
    [InlineData("%1024%%1024%")]
    [InlineData("%1024da")]
    public Task DateIsLimited(string format)
    {
        return AssertLimitedAsync($"'2026-01-02' | date: '{format}'");
    }

    [Theory]
    [InlineData("url_encode", '€', 200)]
    [InlineData("escape", '"', 200)]
    [InlineData("escape_once", '"', 200)]
    [InlineData("upcase", 'ŉ', 1000)]
    [InlineData("downcase", 'İ', 1000)]
    public Task EncodingAndCasingAreLimited(string filter, char c, int count)
    {
        return AssertLimitedAsync($"text | {filter}", new { text = new string(c, count) });
    }

    [Fact]
    public async Task CapitalizeHandleizeAndMoneyAreLimited()
    {
        await AssertLimitedAsync("text | capitalize", new { text = "a" + new string('İ', 1000) });
        await AssertLimitedAsync("text | handleize", new { text = new string('æ', 1000) });
        await AssertLimitedAsync("10 | money_with_currency: currency", new { currency = new string('X', 600) });
    }

    [Fact]
    public async Task IntegersAreLimited()
    {
        var template = _parser.Parse("{% assign n = 100000000000000000000000000000 %}{% for i in (1..12) %}{% assign n = n | times: n %}{% endfor %}");

        await Assert.ThrowsAsync<InvalidOperationException>(() => template.RenderAsync(new TemplateContext(_options)).AsTask());
    }

    public static TheoryData<string> SingleCallAmplifications =>
    [
        "'{0:F20000000}' | format_string: 1",
        "1 | format_number: 'F20000000'",
        "text | replace: 'x', references",
        "text | replace_first: 'x', references",
        "matches | replace: 'x', prefixes",
        "matches | replace: 'x', literal",
        "items | json",
        "items | upcase",
        "dictionary | json",
        "dictionary | upcase",
    ];

    // Each of these would allocate about 40 MB if the size was only checked once the string is created.
    [Theory]
    [MemberData(nameof(SingleCallAmplifications))]
    public void LimitIsCheckedBeforeAllocating(string expression)
    {
        var items = ArrayValue.Create(Enumerable.Repeat(StringValue.Create(new string('a', 1000)), 20_000).ToArray());

        var context = new TemplateContext(_options);
        context.SetValue("text", "x" + new string('a', 1000));
        context.SetValue("references", Repeat(@"\'", 20_000));
        context.SetValue("matches", new string('a', 1000) + new string('x', 20_000));
        context.SetValue("prefixes", Repeat(@"\`", 20));
        context.SetValue("literal", new string('b', 1000) + @"\");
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
    [InlineData("'æ' | handleize", "ae")]
    [InlineData("'€€€€' | json", "\"€€€€\"")]
    [InlineData("'a-b' | replace: '-', '\\0\\0'", "a--b")]
    // The replacements make the string shorter
    [InlineData(@"'abcabc' | replace: 'b', '\1'", "acac")]
    [InlineData(@"'abcabc' | replace: 'bc', '\\'", @"a\a\")]
    [InlineData(@"'aaaa' | replace: 'aa', '\1b'", "bb")]
    // The other replacements
    [InlineData(@"'abcabc' | replace: 'abc', '\0'", "abcabc")]
    [InlineData(@"'ab' | replace: '', '\\'", @"\a\b\")]
    [InlineData("'ab' | replace: '', '-'", "-a-b-")]
    [InlineData("'abcabc' | replace: 'b', 'xy'", "axycaxyc")]
    [InlineData(@"'abcabc' | replace_first: 'b', '\1'", "acabc")]
    [InlineData("'abcabc' | replace_last: 'b', 'xy'", "abcaxyc")]
    [InlineData("10 | money", "$10.00")]
    [InlineData("99999999999999999999999999999 | plus: 1", "100000000000000000000000000000")]
    public async Task ResultsOfTheMaximumSizeAreAllowed(string expression, string expected)
    {
        var options = _options.ToBuilder()
            .WithMaxOutputSize(expected.Length)
            .WithJsonSerializerOptions(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Build();

        Assert.Equal(expected, await _parser.Parse("{{ " + expression + " }}").RenderAsync(new TemplateContext(options)));

        options = options.ToBuilder().WithMaxOutputSize(expected.Length - 1).Build();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _parser.Parse("{{ " + expression + " }}").RenderAsync(new TemplateContext(options)).AsTask());
    }

    [Theory]
    [InlineData("text | strip | slice: 0, 5")]
    [InlineData("text | downcase | escape | escape_once | url_encode | slice: 0, 5")]
    [InlineData(@"text | replace: 'x', '\1' | slice: 0, 5")]
    [InlineData("text | handleize | slice: 0, 5")]
    [InlineData("items | first | slice: 0, 5")]
    [InlineData("missing | default: text | slice: 0, 5")]
    [InlineData("missing | default: allow_false: true, text | slice: 0, 5")]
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
            var context = new TemplateContext(new { format }) { MaxOutputSize = limit };
            await Assert.ThrowsAsync<FormatException>(() => template.RenderAsync(context).AsTask());
        }
    }

    [Theory]
    [InlineData("'{0} {1} {2}' | format_string: 1.5, 'x', true")]
    [InlineData("'{0:N2}|{0,12:N2}|{0,-12:C}|' | format_string: 1234.5, culture: 'de-DE'")]
    [InlineData("'{0}|{0:D}|{0:yyyy MMMM}' | format_string: date, culture: 'fr-FR'")]
    [InlineData("'{0:F2}}}' | format_string: 1.5")]
    [InlineData("'[{0}|{0,3}|{1}]' | format_string: nil, items")]
    [InlineData("'{0:N0}' | format_string: 100000000000000000000000000000000")]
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
