using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Fluid.Filters;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

/// <summary>
/// A filter that combines its input with an argument encodes the text of each one like it's marked, instead of
/// using the flag of the input for all of it.
/// </summary>
public class StringFilterEncodingTests
{
    private const string Payload = "<b>\"x\"</b>";
    private const string EncodedPayload = "&lt;b&gt;&quot;x&quot;&lt;/b&gt;";
    private const string Raw = "A &lt;i&gt; Z";

    private static readonly FluidParser _parser = new FluidParser(new FluidParserOptions { AllowFunctions = true });

    // Each one sets v to the same text, which isn't encoded when it's written.
    private static readonly string[] RawInputs =
    [
        "{% assign v = name | escape %}",
        "{% assign v = name | escape_once %}",
        "{% capture v %}A {{ i }} Z{% endcapture %}",
        "{% macro m(p) %}A {{ p }} Z{% endmacro %}{% assign v = m(i) %}",
        "{% assign v = 'A &lt;i&gt; Z' | raw %}",
        "{% assign v = model %}",
    ];

    private static readonly (string Filter, string Expected)[] Filters =
    [
        ("append: x", Raw + EncodedPayload),
        ("prepend: x", EncodedPayload + Raw),
        ("replace: 'Z', x", "A &lt;i&gt; " + EncodedPayload),
        ("replace: ' ', x", "A" + EncodedPayload + "&lt;i&gt;" + EncodedPayload + "Z"),
        ("replace_first: ' ', x", "A" + EncodedPayload + "&lt;i&gt; Z"),
        ("replace_last: ' ', x", "A &lt;i&gt;" + EncodedPayload + "Z"),
        ("truncate: 12, x", "A " + EncodedPayload),
        ("truncate: 5, x", EncodedPayload),
        ("truncatewords: 2, x", "A &lt;i&gt;" + EncodedPayload),
    ];

    public static IEnumerable<object[]> CombinedCases =>
        from input in RawInputs
        from filter in Filters
        select new object[] { input + "{{ v | " + filter.Filter + " }}", filter.Expected };

    private static TemplateContext CreateContext()
    {
        return new TemplateContext()
            .SetValue("name", "A <i> Z")
            .SetValue("i", "<i>")
            .SetValue("model", new StringValue(Raw, encode: false))
            .SetValue("x", Payload)
            .SetValue("html", new StringValue("<p>{a}{b}</p>", encode: false))
            .SetValue("rawHtml", new StringValue("<hr>", encode: false));
    }

    private static ValueTask<string> RenderAsync(string source, TextEncoder encoder = null)
    {
        return _parser.Parse(source).RenderAsync(CreateContext(), encoder ?? HtmlEncoder.Default);
    }

    [Theory]
    [MemberData(nameof(CombinedCases))]
    public async Task ArgumentIsEncodedWhenInputIsRaw(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Theory]
    [InlineData("{{ name | escape | append: ': ' | append: x }}", Raw + ": " + EncodedPayload)]
    [InlineData("{{ model | prepend: x | append: x | prepend: rawHtml }}", "<hr>" + EncodedPayload + Raw + EncodedPayload)]
    [InlineData("{{ html | replace: '{a}', x | replace: '{b}', x }}", "<p>" + EncodedPayload + EncodedPayload + "</p>")]
    [InlineData("{{ html | replace: '{a}', x | replace: '{b}', rawHtml }}", "<p>" + EncodedPayload + "<hr></p>")]
    [InlineData("{{ html | replace: '{a}', x | replace_first: '<p>', '' | replace_last: '</p>', '' }}", EncodedPayload + "{b}")]
    [InlineData("{{ html | append: x | truncate: 15 }}", "<p>{a}{b}</p...")]
    [InlineData("{{ html | append: x | truncate: 19 }}", "<p>{a}{b}</p>&lt;b&gt;...")]
    [InlineData("{{ html | append: ' <a> <b>' | truncatewords: 2 }}", "<p>{a}{b}</p> &lt;a&gt;...")]
    // The replaced text is across the raw and the encoded part.
    [InlineData("{{ html | append: x | replace: '></p><b', '-' }}", "<p>{a}{b}</p>" + EncodedPayload)]
    [InlineData("{{ html | append: x | replace: '</p><b>', '-' }}", "<p>{a}{b}-&quot;x&quot;&lt;/b&gt;")]
    public async Task PartsAreKeptByTheNextFilter(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Theory]
    // A value that combines both kinds is an argument of another one.
    [InlineData("{% assign y = html | append: x %}{{ model | append: y }}", Raw + "<p>{a}{b}</p>" + EncodedPayload)]
    [InlineData("{% assign y = html | append: x %}{{ 'Z' | raw | replace: 'Z', y }}", "<p>{a}{b}</p>" + EncodedPayload)]
    // It keeps its parts when it's stored or captured.
    [InlineData("{% assign y = rawHtml | append: x %}{{ y }}{% capture c %}{{ y }}{% endcapture %}{{ c }}", "<hr>" + EncodedPayload + "<hr>" + EncodedPayload)]
    [InlineData("{% assign y = rawHtml | append: x %}{{ y | default: 'z' }}", "<hr>" + EncodedPayload)]
    // A filter that doesn't change it returns it as it is.
    [InlineData("{{ rawHtml | append: x | truncate: 100 }}{{ rawHtml | append: x | replace_first: '?', x }}", "<hr>" + EncodedPayload + "<hr>" + EncodedPayload)]
    public async Task CombinedValueCanBeReused(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Theory]
    [InlineData("strip", "<hr> a\n&lt;b&gt;\r\n&lt;I&gt;")]
    [InlineData("lstrip", "<hr> a\n&lt;b&gt;\r\n&lt;I&gt; ")]
    [InlineData("rstrip", " <hr> a\n&lt;b&gt;\r\n&lt;I&gt;")]
    [InlineData("strip_newlines", " <hr> a&lt;b&gt;&lt;I&gt; ")]
    // The tag is encoded like the new line that it replaces.
    [InlineData("newline_to_br", " <hr> a<br />&lt;b&gt;&lt;br /&gt;&lt;I&gt; ")]
    [InlineData("upcase", " <HR> A\n&lt;B&gt;\r\n&lt;I&gt; ")]
    [InlineData("downcase", " <hr> a\n&lt;b&gt;\r\n&lt;i&gt; ")]
    [InlineData("capitalize", " <hr> a\n&lt;b&gt;\r\n&lt;I&gt; ")]
    [InlineData("lstrip | capitalize", "<hr> a\n&lt;b&gt;\r\n&lt;I&gt; ")]
    [InlineData("slice: 1, 8", "<hr> a\n&lt;")]
    [InlineData("slice: -4, 3", "&lt;I&gt;")]
    [InlineData("remove: '>'", " <hr a\n&lt;b\r\n&lt;I ")]
    [InlineData("remove: ''", " <hr> a\n&lt;b&gt;\r\n&lt;I&gt; ")]
    [InlineData("remove_first: '<'", " hr> a\n&lt;b&gt;\r\n&lt;I&gt; ")]
    [InlineData("remove_last: '<'", " <hr> a\n&lt;b&gt;\r\nI&gt; ")]
    public async Task OtherStringFiltersKeepTheParts(string filter, string expected)
    {
        var context = new TemplateContext()
            .SetValue("v", new StringValue(" <hr> a\n", encode: false))
            .SetValue("y", "<b>\r\n<I> ");

        // Only the encoder's own numeric entities are written differently.
        var result = await _parser.Parse("{{ v | append: y | " + filter + " }}").RenderAsync(context, HtmlEncoder.Default);

        Assert.Equal(expected, result.Replace("&#xD;", "\r").Replace("&#xA;", "\n"));
    }

    [Theory]
    [InlineData("{% capture c %}<p>a  b</p>{% endcapture %}{{ c | replace: '  ', ' ' | strip }}", "<p>a b</p>")]
    [InlineData("{% capture c %}<p>A</p>{% endcapture %}{{ c | append: '!' | downcase | truncate: 50 }}", "<p>a</p>!")]
    public async Task CapturedHtmlIsNotEncodedByAChainOfFilters(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Theory]
    [InlineData("split: '?' | join")]
    [InlineData("custom")]
    public async Task OtherFiltersEncodeACombinedValue(string filter)
    {
        var options = new TemplateOptions();
        // Creates a string like a filter that only knows the flag of its input.
        options.Filters.AddFilter("custom", (input, arguments, c) => new StringValue(input.ToStringValue(), ((StringValue)input).Encode));

        var context = new TemplateContext(options)
            .SetValue("rawHtml", new StringValue("<hr>", encode: false))
            .SetValue("x", Payload);

        // The raw part is encoded too, and never the other way around.
        Assert.Equal("&lt;hr&gt;" + EncodedPayload, await _parser.Parse("{{ rawHtml | append: x | " + filter + " }}").RenderAsync(context, HtmlEncoder.Default));
    }

    [Fact]
    public async Task EveryFilterEncodesTheArgument()
    {
        // Whatever the next filter does, the markup of the argument is never written as it is.
        foreach (var filter in new[] { "escape", "escape_once", "json", "strip_html", "url_encode", "url_decode", "first", "last", "size", "default: x", "base64_encode" })
        {
            var result = await RenderAsync("{{ rawHtml | append: '<script>' | " + filter + " }}");

            Assert.DoesNotContain("<script", result, System.StringComparison.OrdinalIgnoreCase);
        }

        // Unless the template asks for it.
        Assert.Equal("<hr>" + Payload, await RenderAsync("{{ rawHtml | append: x | raw }}"));
    }

    [Theory]
    [InlineData("{{ html | append: rawHtml }}", "<p>{a}{b}</p><hr>")]
    [InlineData("{{ html | prepend: rawHtml }}", "<hr><p>{a}{b}</p>")]
    [InlineData("{{ html | replace: '{a}', rawHtml }}", "<p><hr>{b}</p>")]
    [InlineData("{{ html | replace_first: '{a}', rawHtml }}", "<p><hr>{b}</p>")]
    [InlineData("{{ html | replace_last: '{a}', rawHtml }}", "<p><hr>{b}</p>")]
    [InlineData("{{ html | truncate: 7, rawHtml }}", "<p><hr>")]
    [InlineData("{{ 'a <b> c' | raw | truncatewords: 2, rawHtml }}", "a <b><hr>")]
    [InlineData("{% assign br = '<br>' | raw %}{{ i | escape | append: br }}", "&lt;i&gt;<br>")]
    [InlineData("{% capture br %}<br>{% endcapture %}{{ i | escape | append: br }}", "&lt;i&gt;<br>")]
    public async Task RawArgumentIsNotEncodedWhenInputIsRaw(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Theory]
    // Like when it's written directly, a string literal is encoded.
    [InlineData("{{ '<br>' }}", "&lt;br&gt;")]
    [InlineData("{{ html | append: '<br>' }}", "<p>{a}{b}</p>&lt;br&gt;")]
    [InlineData("{{ html | replace: 'p>', 'i>' }}", "<i&gt;{a}{b}</i&gt;")]
    // An input that is encoded makes the whole result encoded.
    [InlineData("{{ 'a' | append: rawHtml }}", "a&lt;hr&gt;")]
    [InlineData("{{ x | prepend: rawHtml }}", "&lt;hr&gt;" + EncodedPayload)]
    // No text comes from the argument.
    [InlineData("{{ html | append: nil }}{{ html | append: '' }}", "<p>{a}{b}</p><p>{a}{b}</p>")]
    [InlineData("{{ html | replace: '{a}' }}{{ html | replace_first: '{a}' }}", "<p>{b}</p><p>{b}</p>")]
    [InlineData("{{ html | truncate: 9 }}|{{ html | truncate: 3, '' }}|{{ 'a <b> c' | raw | truncatewords: 2 }}", "<p>{a}...|<p>|a <b>...")]
    [InlineData("{{ html | append: 5 }}", "<p>{a}{b}</p>5")]
    [InlineData("{{ '' | raw | append: x }}", EncodedPayload)]
    public async Task EncodesOnlyWhatIsNotRaw(string source, string expected)
    {
        Assert.Equal(expected, await RenderAsync(source));
    }

    [Fact]
    public async Task NothingIsEncodedWithoutAnEncoder()
    {
        foreach (var (filter, _) in Filters)
        {
            // Same text as an input that isn't marked as raw.
            var expected = await RenderAsync("{% assign v = 'A &lt;i&gt; Z' %}{{ v | " + filter + " }}", NullEncoder.Default);

            Assert.Contains(Payload, expected);
            Assert.Equal(expected, await RenderAsync("{{ model | " + filter + " }}", NullEncoder.Default));
        }
    }

    [Fact]
    public async Task CombinedValueReportsThatItIsEncoded()
    {
        var context = new TemplateContext();
        var raw = new StringValue("<hr>", encode: false);

        var combined = Assert.IsType<StringValue>(await StringFilters.Append(raw, new FilterArguments().Add(new StringValue("<b>")), context));

        // Custom filters that create a string from its text and its flag have to get one that is encoded.
        Assert.True(combined.Encode);
        Assert.Equal("<hr><b>", combined.ToStringValue());
        Assert.True(combined.Equals(new StringValue("<hr><b>")));

        var onlyRaw = Assert.IsType<StringValue>(await StringFilters.Append(raw, new FilterArguments().Add(raw), context));

        Assert.False(onlyRaw.Encode);

        // The flag can be changed, and then applies to the whole string.
        combined.Encode = false;
        Assert.False(combined.Encode);
        Assert.Equal("<hr><b>", await _parser.Parse("{{ v }}").RenderAsync(new TemplateContext().SetValue("v", combined), HtmlEncoder.Default));

        combined.Encode = true;
        Assert.True(combined.Encode);
        Assert.Equal("&lt;hr&gt;&lt;b&gt;", await _parser.Parse("{{ v }}").RenderAsync(new TemplateContext().SetValue("v", combined), HtmlEncoder.Default));
    }

    [Fact]
    public void ObsoleteWriteToEncodesTheArgument()
    {
        var context = CreateContext();
        var combined = StringFilters.Append(new StringValue("<hr>", encode: false), new FilterArguments().Add(new StringValue(Payload)), context).Result;

        using var writer = new System.IO.StringWriter();
#pragma warning disable CS0618 // Type or member is obsolete
        combined.WriteTo(writer, HtmlEncoder.Default, context.CultureInfo);
#pragma warning restore CS0618

        Assert.Equal("<hr>" + EncodedPayload, writer.ToString());
    }

    [Theory]
    [InlineData("append: big")]
    [InlineData("prepend: big")]
    [InlineData("replace: 'Z', big")]
    [InlineData("replace_first: 'Z', big")]
    [InlineData("replace_last: 'Z', big")]
    [InlineData("truncatewords: 2, big")]
    public async Task ArgumentsOfARawInputAreLimited(string filter)
    {
        // The input is raw and the argument isn't, so the parts of the result are tracked.
        var template = _parser.Parse("{% assign v = model | " + filter + " %}");
        var context = CreateContext().SetValue("big", new string('<', 600));
        context.MaxOutputSize = 500;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => template.RenderAsync(context, HtmlEncoder.Default).AsTask());

        Assert.Contains("maximum template output size", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
