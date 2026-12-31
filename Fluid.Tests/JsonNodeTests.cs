using System;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

public class JsonNodeTests
{
    private static readonly FluidParser _parser = new FluidParser();

    [Fact]
    public async Task JsonObjectModelSupportsCalculations()
    {
        var model = JsonNode.Parse("""
            {
              "RiscObject": [
                {
                  "GaranteeObject": [
                    { "Price": 10.25 },
                    { "Price": 20.5 }
                  ]
                }
              ]
            }
            """).AsObject();

        var template = _parser.Parse(
            "{% assign total_price = 0 %}" +
            "{% for guarantee in RiscObject[0].GaranteeObject %}" +
            "{% assign total_price = total_price | plus: guarantee.Price %}" +
            "{% endfor %}{{ total_price }}");

        Assert.Equal("30.75", await template.RenderAsync(new TemplateContext(model)));
    }

    [Theory]
    [InlineData("2020-05-18T02:13:09+00:00", "date: '%Y-%m-%d %H:%M:%S %z'", "2020-05-18 02:13:09 +0000")]
    [InlineData("2020-05-18T02:13:09+00:00", "format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 02:13:09 +00:00")]
    [InlineData("2020-05-18T02:13:09+00:00", "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 04:13:09 +02:00")]
    [InlineData("2020-05-18T02:13:09", "date: '%Y-%m-%d %H:%M:%S %z'", "2020-05-18 02:13:09 +0200")]
    [InlineData("2020-05-18T02:13:09", "format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 02:13:09 +02:00")]
    [InlineData("2020-05-18T02:13:09", "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 02:13:09 +02:00")]
    // Like Ruby's Time.now, the current time is in the time zone of the options, whatever the offset of Now.
    [InlineData("now", "date: '%Y-%m-%d %H:%M:%S %z'", "2020-05-18 04:13:09 +0200")]
    [InlineData("now", "format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 04:13:09 +02:00")]
    [InlineData("now", "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 04:13:09 +02:00")]
    [InlineData("today", "date: '%Y-%m-%d %H:%M:%S %z'", "2020-05-18 04:13:09 +0200")]
    [InlineData("today", "format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 04:13:09 +02:00")]
    [InlineData("today", "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "2020-05-18 04:13:09 +02:00")]
    [InlineData(0, "date: '%Y-%m-%d %H:%M:%S %z'", "1970-01-01 02:00:00 +0200")]
    [InlineData(0, "format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "1970-01-01 02:00:00 +02:00")]
    [InlineData(0, "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss zzz'", "1970-01-01 02:00:00 +02:00")]
    // Like Liquid, a number with a fraction isn't a timestamp.
    [InlineData(0.5, "date: '%Y-%m-%d %H:%M:%S.%L %z'", "0.5")]
    [InlineData(0.5, "format_date: 'yyyy-MM-dd HH:mm:ss.fff zzz'", "")]
    [InlineData(0.5, "time_zone: 'local' | format_date: 'yyyy-MM-dd HH:mm:ss.fff zzz'", "")]
    [InlineData("not a date", "date: '%Y'", "not a date")]
    [InlineData("not a date", "format_date: 'yyyy'", "")]
    [InlineData("not a date", "time_zone: 'local'", "")]
    [InlineData(null, "date: '%Y'", "")]
    [InlineData(null, "format_date: 'yyyy'", "")]
    [InlineData(null, "time_zone: 'local'", "")]
    public async Task JsonObjectModelSupportsDateFilters(object input, string filters, string expected)
    {
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithTimeZone(TimeZoneInfo.CreateCustomTimeZone("Fixed", TimeSpan.FromHours(2), "Fixed", "Fixed"))
            .WithNow(() => new DateTimeOffset(2020, 5, 18, 2, 13, 9, TimeSpan.Zero))
            .Build();
        var model = new JsonObject
        {
            ["nested"] = new JsonObject
            {
                ["published"] = JsonValue.Create(input)
            }
        };
        var template = _parser.Parse("{{ nested.published | " + filters + " }}");

        Assert.Equal(expected, await template.RenderAsync(new TemplateContext(model, options)));
        Assert.Equal(expected, await template.RenderAsync(new TemplateContext(JsonNode.Parse(model.ToJsonString()).AsObject(), options)));
    }

    [Fact]
    public void CustomValueConvertersTakePrecedenceForJsonValues()
    {
        var options = new TemplateOptionsBuilder().AddValueConverter(value => value is JsonValue ? "custom" : null).Build();

        var value = FluidValue.Create(JsonValue.Create(42), options);

        Assert.Equal("custom", value.ToStringValue(new TemplateContext()));
    }

    // Like in Liquid, a number beyond the range of a decimal is written like the same literal in a template.
    [Theory]
    [InlineData("79228162514264337593543950336", "79228162514264337593543950336")]
    [InlineData("-123456789012345678901234567890", "-123456789012345678901234567890")]
    [InlineData("1e30", "1.0e+30")]
    [InlineData("-1.5E+40", "-1.5e+40")]
    [InlineData("1.7976931348623157E+308", "1.7976931348623157e+308")]
    public async Task JsonNumbersBeyondDecimalAreSupported(string number, string expected)
    {
        var context = new TemplateContext(JsonNode.Parse($$"""{ "n": {{number}}, "list": [1, {{number}}] }"""));

        var template = _parser.Parse("{{ n }} {{ list | join: ',' }} {{ list | size }} {% if n == list[1] %}equal{% endif %}");

        Assert.Equal($"{expected} 1,{expected} 2 equal", await template.RenderAsync(context));
    }

    [Theory]
    [InlineData("[3e30, 1e30, 5, 2e30, -1e30, -3e30]", "-3.0e+30,-1.0e+30,5,1.0e+30,2.0e+30,3.0e+30")]
    // These have the same double.
    [InlineData("[100000000000000000000000000000000000003, 100000000000000000000000000000000000001, 100000000000000000000000000000000000002]", "100000000000000000000000000000000000001,100000000000000000000000000000000000002,100000000000000000000000000000000000003")]
    public async Task JsonNumbersBeyondDecimalAreSorted(string numbers, string expected)
    {
        var node = JsonNode.Parse($$"""{ "list": {{numbers}}, "items": [] }""");
        foreach (var number in node["list"].AsArray())
        {
            node["items"].AsArray().Add(new JsonObject { ["n"] = number.DeepClone() });
        }

        var template = _parser.Parse("{{ list | sort | join: ',' }} {{ items | sort: 'n' | map: 'n' | join: ',' }}");

        Assert.Equal($"{expected} {expected}", await template.RenderAsync(new TemplateContext(node)));
    }

    [Fact]
    public async Task SumDoesNotIgnoreJsonNumbersBeyondDecimal()
    {
        var context = new TemplateContext(JsonNode.Parse("""{ "n": 1e30, "list": [1, 1e30], "items": [{ "n": 1 }, { "n": 1e30 }] }"""));

        Assert.Equal("1.0e+30", await _parser.Parse("{{ n | sum }}").RenderAsync(context));

        // Like a sum that becomes too large for a decimal.
        await Assert.ThrowsAsync<OverflowException>(async () => await _parser.Parse("{{ list | sum }}").RenderAsync(context));
        await Assert.ThrowsAsync<OverflowException>(async () => await _parser.Parse("{{ items | sum: 'n' }}").RenderAsync(context));

        // A literal behaves in the same way.
        await Assert.ThrowsAsync<OverflowException>(async () => await _parser.Parse("{% assign n = 1000000000000000000000000000000 %}{{ n | sort | sum }}").RenderAsync(new TemplateContext()));
    }

    [Theory]
    [InlineData("1e-40")]
    [InlineData("-1e-40")]
    [InlineData("1e-400")]
    [InlineData("0e500")]
    public async Task JsonNumbersTooSmallForADecimalAreNotLargeNumbers(string number)
    {
        var context = new TemplateContext(JsonNode.Parse($$"""{ "n": {{number}} }"""));

        Assert.Equal("small", await _parser.Parse("{% if n < 1 and n > -1 %}small{% endif %}").RenderAsync(context));
    }

    [Fact]
    public async Task JsonNumbersBeyondDoubleAreNotSupported()
    {
        foreach (var number in new[] { "1e400", "-1e400", new string('9', 400) })
        {
            var context = new TemplateContext(JsonNode.Parse($$"""{ "n": {{number}} }"""));

            await Assert.ThrowsAsync<OverflowException>(async () => await _parser.Parse("{{ n }}").RenderAsync(context));
        }
    }

    [Fact]
    public async Task JsonNumbersBeyondDecimalAreUnique()
    {
        // Different integers with the same double.
        var context = new TemplateContext(JsonNode.Parse("""
            { "list": [100000000000000000000000000000000000001, 100000000000000000000000000000000000002, 100000000000000000000000000000000000001] }
            """));

        Assert.Equal("2", await _parser.Parse("{{ list | uniq | size }}").RenderAsync(context));
        Assert.NotEqual(
            BigNumberValue.Create("100000000000000000000000000000000000001").GetHashCode(),
            BigNumberValue.Create("100000000000000000000000000000000000002").GetHashCode());

        // An integer and a float that are equal.
        Assert.Equal(BigNumberValue.Create("79228162514264337593543950336"), BigNumberValue.Create("79228162514264337593543950336.0"));
        Assert.Equal(
            BigNumberValue.Create("79228162514264337593543950336").GetHashCode(),
            BigNumberValue.Create("79228162514264337593543950336.0").GetHashCode());
    }

    [Fact]
    public void JsonValuesCreatedFromClrScalarsAreConverted()
    {
        var options = new TemplateOptionsBuilder().Build();

        Assert.Equal(42, FluidValue.Create(JsonValue.Create(42), options).ToNumberValue(new TemplateContext()));
        Assert.Equal("hello", FluidValue.Create(JsonValue.Create("hello"), options).ToStringValue(new TemplateContext()));
        Assert.Equal("hello", FluidValue.Create(JsonValue.Create<object>("hello"), options).ToStringValue(new TemplateContext()));
        Assert.True(FluidValue.Create(JsonValue.Create(true), options).ToBooleanValue(new TemplateContext()));
        Assert.Equal("1.0e+30", FluidValue.Create(JsonValue.Create(1e30), options).ToStringValue(new TemplateContext()));
    }
}
