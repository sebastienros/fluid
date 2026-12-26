using Fluid.Filters;
using Fluid.Tests.Domain;
using Fluid.Values;
using Newtonsoft.Json.Linq;
using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests;

public class MiscFiltersTests
{
    private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly string RoundTripDateTimePattern = "%Y-%m-%dT%H:%M:%S.%L%:z"; // Equivalent to "o" format

    [Fact]
    public async Task DefaultReturnsValueIfDefined()
    {
        var input = StringValue.Create("foo");

        var arguments = new FilterArguments().Add(StringValue.Create("bar"));
        var context = new TemplateContext();

        var result = await MiscFilters.Default(input, arguments, context);

        Assert.Equal("foo", result.ToStringValue(context));
    }

    [Theory]
    [InlineData("foo", "foo", "bar", false)]
    [InlineData("bar", null, "bar", false)]
    [InlineData("bar", false, "bar", false)]
    [InlineData("bar", new int[0], "bar", false)]
    [InlineData("bar", "", "bar", false)]
    [InlineData("bar", "empty", "bar", false)]
    [InlineData("foo", "foo", "bar", true)]
    [InlineData("bar", null, "bar", true)]
    [InlineData("bar", "", "bar", true)]
    [InlineData(false, false, "bar", true)]
    [InlineData("bar", new int[0], "bar", true)]
    [InlineData("bar", "empty", "bar", true)]
    public async Task DefaultReturnsDefaultIfNotDefinedOrEmptyOrFalse(object expected, object input, object @default, bool allowFalse)
    {
        var arguments = new FilterArguments()
            .Add(FluidValue.Create(@default, TemplateOptions.Default))
            .Add("allow_false", FluidValue.Create(allowFalse, TemplateOptions.Default));

        var context = new TemplateContext();
        var result = await MiscFilters.Default("empty" == input as string ? EmptyValue.Instance : FluidValue.Create(input, TemplateOptions.Default), arguments, context);

        Assert.Equal(expected, result.ToObjectValue(context));
    }

    [Theory]
    // The default value is equal to the value of the named argument.
    [InlineData("{{ missing | default: true, allow_false: true }}", "true")]
    [InlineData("{{ missing | default: false, allow_false: false }}", "false")]
    [InlineData("{{ nil | default: true, allow_false: true }}", "true")]
    [InlineData("{{ '' | default: true, allow_false: true }}", "true")]
    // The named argument comes first.
    [InlineData("{{ missing | default: allow_false: true, true }}", "true")]
    [InlineData("{{ missing | default: allow_false: true, 'x' }}", "x")]
    // The input is kept when it has a value.
    [InlineData("{{ false | default: true, allow_false: true }}", "false")]
    [InlineData("{{ 'a' | default: true, allow_false: true }}", "a")]
    // Unaffected cases.
    [InlineData("{{ missing | default: 'x', allow_false: true }}", "x")]
    [InlineData("{{ false | default: 'x' }}", "x")]
    [InlineData("[{{ missing | default: allow_false: true }}]", "[]")]
    // Like Liquid, where named arguments are a keyword hash, a repeated name keeps its last value.
    [InlineData("{{ false | default: 'D', allow_false: true, allow_false: false }}", "D")]
    [InlineData("{{ false | default: 'D', allow_false: false, allow_false: true }}", "false")]
    [InlineData("{{ missing | default: 'D', allow_false: true, allow_false: true }}", "D")]
    [InlineData("{{ 'Hello' | unknown: x: 1, x: 2 }}", "Hello")]
    public async Task DefaultUsesTheFirstUnnamedArgument(string source, string expected)
    {
        var template = new FluidParser().Parse(source);

        Assert.Equal(expected, await template.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public void RepeatedNamedArgumentKeepsItsPositionAndLastValue()
    {
        var arguments = new FilterArguments()
            .Add(StringValue.Create("D"))
            .Add("name", BooleanValue.True)
            .Add("name", BooleanValue.False);

        Assert.Equal(2, arguments.Count);
        Assert.Equal(BooleanValue.False, arguments["name"]);
        Assert.Equal(BooleanValue.False, arguments.At(1));
        Assert.Equal(["name"], arguments.Names);
    }

    [Fact]
    public void GetFirstPositionalGoesByPositionNotValue()
    {
        Assert.Equal(NilValue.Instance, new FilterArguments().GetFirstPositional());
        Assert.Equal(NilValue.Instance, new FilterArguments().Add("name", BooleanValue.True).GetFirstPositional());

        Assert.Equal(BooleanValue.True, new FilterArguments(BooleanValue.True, BooleanValue.False).GetFirstPositional());
        Assert.Equal(BooleanValue.True, new FilterArguments().Add(BooleanValue.True).Add("name", BooleanValue.True).GetFirstPositional());
        Assert.Equal(BooleanValue.True, new FilterArguments().Add("name", BooleanValue.True).Add(BooleanValue.True).GetFirstPositional());
        Assert.Equal(NumberValue.Create(1), new FilterArguments().Add("a", NumberValue.Create(1)).Add("b", NumberValue.Create(2)).Add(NumberValue.Create(1)).GetFirstPositional());
    }

    [Fact]
    public async Task CompactRemovesNilValues()
    {
        var input = ArrayValue.Create(new FluidValue[] {
            StringValue.Create("a"),
            NumberValue.Zero,
            NilValue.Instance,
            StringValue.Create("b")
            });

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Compact(input, arguments, context);

        Assert.Equal(3, await result.EnumerateAsync(context).CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }


    [Fact]
    public async Task EncodeUrl()
    {
        var input = StringValue.Create("john@liquid.com");

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.UrlEncode(input, arguments, context);

        Assert.Equal("john%40liquid.com", result.ToStringValue(context));
    }

    [Fact]
    public async Task DecodeUrl()
    {
        var input = StringValue.Create("john%40liquid.com");

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.UrlDecode(input, arguments, context);

        Assert.Equal("john@liquid.com", result.ToStringValue(context));
    }

    [Theory]
    [InlineData("a<>:a?", "YTw+OmE/")]
    [InlineData("Hell", "SGVsbA==")]
    [InlineData("Hello", "SGVsbG8=")]
    public async Task Base64Encode(string value, string expected)
    {
        var input = StringValue.Create(value);

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Base64Encode(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("YTw+OmE/", "a<>:a?")]
    [InlineData("SGVsbA==", "Hell")]
    [InlineData("SGVsbG8=", "Hello")]
    public async Task Base64Decode(string value, string expected)
    {
        var input = StringValue.Create(value);

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Base64Decode(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("a<>:a?", "YTw-OmE_")]
    [InlineData("Hell", "SGVsbA")]
    [InlineData("Hello", "SGVsbG8")]
    public async Task Base64UrlSafeEncode(string value, string expected)
    {
        // Arrange
        var input = StringValue.Create(value);
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.Base64UrlSafeEncode(input, arguments, context);

        // Assert
        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("YTw-OmE_", "a<>:a?")]
    [InlineData("SGVsbA", "Hell")]
    [InlineData("SGVsbG8", "Hello")]
    public async Task Base64UrlSafeDecode(string value, string expected)
    {
        // Arrange
        var input = StringValue.Create(value);
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.Base64UrlSafeDecode(input, arguments, context);

        // Assert
        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("Have <em>you</em> read <strong>Ulysses</strong>?", "Have you read Ulysses?")]
    [InlineData("Have you read Ulysses?", "Have you read Ulysses?")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public async Task StripHtml(string value, string expected)
    {
        var input = StringValue.Create(value);

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.StripHtml(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task Escape()
    {
        var input = StringValue.Create("Have you read 'James & the Giant Peach'?");

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Escape(input, arguments, context);

        Assert.Equal("Have you read &#39;James &amp; the Giant Peach&#39;?", result.ToStringValue(context));
    }

    [Fact]
    public async Task EscapeOnce()
    {
        var input = StringValue.Create("1 &lt; 2 &amp; 3");

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.EscapeOnce(input, arguments, context);

        Assert.Equal("1 &lt; 2 &amp; 3", result.ToStringValue(context));
    }

    [Fact]
    public async Task EscapeReturnsNonEncodableStringValue()
    {
        // The escape filter should return a StringValue with Encode = false
        // to prevent double-encoding when rendered with an encoder
        var input = StringValue.Create("<div>test</div>");
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Escape(input, arguments, context);

        Assert.IsType<StringValue>(result);
        var stringValue = (StringValue)result;
        Assert.False(stringValue.Encode, "Escape filter should return StringValue with Encode = false");
    }

    [Fact]
    public async Task EscapeOnceReturnsNonEncodableStringValue()
    {
        // The escape_once filter should return a StringValue with Encode = false
        // to prevent double-encoding when rendered with an encoder
        var input = StringValue.Create("&lt;div&gt;test&lt;/div&gt;");
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.EscapeOnce(input, arguments, context);

        Assert.IsType<StringValue>(result);
        var stringValue = (StringValue)result;
        Assert.False(stringValue.Encode, "EscapeOnce filter should return StringValue with Encode = false");
    }

    [Theory]
    [InlineData("%a", "Tue")]
    [InlineData("%a", "Sun", "2022-06-26 00:00:00 -0500")]
    [InlineData("%^a", "TUE")]
    [InlineData("%A", "Tuesday")]
    [InlineData("%^A", "TUESDAY")]
    [InlineData("%b", "Aug")]
    [InlineData("%^b", "AUG")]
    [InlineData("%B", "August")]
    [InlineData("%^B", "AUGUST")]
    [InlineData("%c", "Tue Aug  1 17:04:36 2017")]
    [InlineData("%^c", "TUE AUG  1 17:04:36 2017")]
    [InlineData("%C", "20")]
    [InlineData("%C", "02", "0217-01-01")]
    [InlineData("%d", "01")]
    [InlineData("%_d", " 1")]
    [InlineData("%-d", "1")]
    [InlineData("%D", "08/01/17")]
    [InlineData("%e", " 1")]
    [InlineData("%F", "2017-08-01")]
    [InlineData("%G", "2022", "2023-01-01 12:00:00")]
    [InlineData("%G", "2024", "2024-01-01 12:00:00")]
    [InlineData("%g", "22", "2023-01-01 12:00:00")]
    [InlineData("%g", "24", "2024-01-01 12:00:00")]
    [InlineData("%H", "17")]
    [InlineData("%I", "05")]
    [InlineData("%j", "213")]
    [InlineData("%k", "17")]
    [InlineData("%l", " 5")]
    [InlineData("%L", "123")]
    [InlineData("%m", "08")]
    [InlineData("%_m", " 8")]
    [InlineData("%-m", "8")]
    [InlineData("%M", "04")]
    [InlineData("%n", "\n")]
    [InlineData("%N", "123456700")] // .NET keeps 7 digits of the fraction, Ruby keeps 123456789
    [InlineData("%3N", "123")]
    [InlineData("%1N", "1")]
    [InlineData("%p", "PM")]
    [InlineData("%P", "pm")]
    [InlineData("%r", "05:04:36 PM")]
    [InlineData("%R", "17:04")]
    [InlineData("%s", "1501578276")]
    [InlineData("%20s", "00000000001501578276")]
    [InlineData("%_20s", "          1501578276")]
    [InlineData("%S", "36")]
    [InlineData("%t", "\t")]
    [InlineData("%T", "17:04:36")]
    [InlineData("%u", "2")]
    [InlineData("%u", "7", "2022-06-26 00:00:00")]
    [InlineData("%U", "52", "2016-12-31T12:00:00")] // Saturday 12/31
    [InlineData("%U", "01", "2017-01-01T12:00:00")] // Sunday 01/01 - week begins on a Sunday (for %U)
    [InlineData("%U", "01", "2017-01-02T12:00:00")] // Monday 01/02 - week begins on a Sunday (for %U)
    [InlineData("%U", "26", "2022-06-26T00:00:00")]
    [InlineData("%v", " 1-AUG-2017")]
    [InlineData("%^v", " 1-AUG-2017")]
    [InlineData("%V", "31")]
    [InlineData("%W", "52", "2016-12-31T12:00:00")] // Saturday 12/31
    [InlineData("%W", "00", "2017-01-01T12:00:00")] // Sunday 01/01 - still not first week of the year
    [InlineData("%W", "01", "2017-01-02T12:00:00")] // Monday 01/02 - week begins on a Monday (for %W)
    [InlineData("%W", "25", "2022-06-26T00:00:00")]
    [InlineData("%y", "17")]
    [InlineData("%Y", "2017")]
    [InlineData("%Y", "0217", "0217-01-01")]
    [InlineData("%y", "17", "0217-01-01")]
    [InlineData("%y", "07", "0207-01-01")]
    [InlineData("%z", "+0800")]
    // Like a Ruby Time with a fixed offset: +08:00 isn't the offset of the time zone of the context, UTC.
    [InlineData("%Z", "")]
    [InlineData("%:z", "+08:00")]
    [InlineData("%+", "Tue Aug  1 17:04:36  2017")]
    [InlineData("%%", "%")]
    [InlineData("It is %r", "It is 05:04:36 PM")]
    [InlineData("Chained %z%:z%a%a%^a", "Chained +0800+08:00TueTueTUE")]
    [InlineData("%Y-%m-%dT%H:%M:%S.%L", "2017-08-01T17:04:36.123")]
    public async Task Date(string format, string expected, string dateTime = "2017-08-01T17:04:36.123456789+08:00")
    {
        // This test sets the CultureInfo.DateTimeFormat so it's not impacted by changes in ICU
        // see https://github.com/dotnet/runtime/issues/95620
        var enUsCultureInfo = new CultureInfo("en-US", useUserOverride: false);
        enUsCultureInfo.DateTimeFormat.FullDateTimePattern = "dddd, MMMM d, yyyy h:mm:ss tt";

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(enUsCultureInfo)
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        StringValue.Create(dateTime).TryGetDateTimeInput(new TemplateContext(), out var customDateTime);
        var input = DateTimeValue.Create(customDateTime);

        var result = await MiscFilters.Date(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("%a", "d2")]
    [InlineData("%A", "day2")]
    [InlineData("%b", "m8")]
    [InlineData("%B", "month8")]
    [InlineData("%^a %^B", "D2 MONTH8")]
    public async Task DateUsesTheCultureNames(string format, string expected)
    {
        // Names are set explicitly so the test doesn't depend on ICU data. The genitive names are
        // different on purpose: the filter reads the regular ones.
        var cultureInfo = new CultureInfo("en-US", useUserOverride: false);
        var dateTimeFormat = cultureInfo.DateTimeFormat;
        dateTimeFormat.AbbreviatedDayNames = ["d0", "d1", "d2", "d3", "d4", "d5", "d6"];
        dateTimeFormat.DayNames = ["day0", "day1", "day2", "day3", "day4", "day5", "day6"];
        dateTimeFormat.AbbreviatedMonthNames = ["m1", "m2", "m3", "m4", "m5", "m6", "m7", "m8", "m9", "m10", "m11", "m12", ""];
        dateTimeFormat.MonthNames = ["month1", "month2", "month3", "month4", "month5", "month6", "month7", "month8", "month9", "month10", "month11", "month12", ""];
        dateTimeFormat.AbbreviatedMonthGenitiveNames = ["g1", "g2", "g3", "g4", "g5", "g6", "g7", "g8", "g9", "g10", "g11", "g12", ""];
        dateTimeFormat.MonthGenitiveNames = ["gen1", "gen2", "gen3", "gen4", "gen5", "gen6", "gen7", "gen8", "gen9", "gen10", "gen11", "gen12", ""];

        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(cultureInfo)
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        // A Tuesday in August.
        var input = DateTimeValue.Create(new DateTimeOffset(2017, 8, 1, 17, 4, 36, TimeSpan.Zero));

        var result = await MiscFilters.Date(input, new FilterArguments(StringValue.Create(format)), context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("%d|%-d|%_d|%4d|%_4d", "01|1| 1|0001|   1")]
    [InlineData("%m|%-m|%e|%-e|%3e", "08|8| 1|1|  1")]
    [InlineData("%H|%-H|%_H|%4H", "07|7| 7|0007")]
    [InlineData("%I|%l|%-l", "07| 7|7")]
    [InlineData("%M|%S|%L", "04|36|123")]
    [InlineData("%Y|%6Y|%-Y|%y|%C", "2017|002017|2017|17|20")]
    [InlineData("%j|%-j|%5j", "213|213|00213")]
    [InlineData("%U|%W|%V", "31|31|31")]
    [InlineData("%s|%12s", "1501571076|001501571076")]
    [InlineData("%F %T", "2017-08-01 07:04:36")]
    public async Task DateWritesNumbers(string format, string expected)
    {
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var input = DateTimeValue.Create(new DateTimeOffset(2017, 8, 1, 7, 4, 36, 123, TimeSpan.Zero));

        var result = await MiscFilters.Date(input, new FilterArguments(StringValue.Create(format)), context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task DateLargeFormat()
    {
        const int Repetitions = 100_000;
        var format = string.Concat(Enumerable.Repeat("%D", Repetitions));
        var input = DateTimeValue.Create(new DateTimeOffset(2017, 8, 1, 0, 0, 0, TimeSpan.Zero));

        var result = await MiscFilters.Date(
            input,
            new FilterArguments(StringValue.Create(format)),
            new TemplateContext());

        Assert.Equal(Repetitions * 8, result.ToStringValue(new TemplateContext()).Length);
    }

    [Theory]
    [InlineData("2020-05-18T12:00:00+01:00", "%l:%M%P", "12:00pm")]
    [InlineData("2020-05-18T08:00:00+01:00", "%l:%M%P", " 8:00am")]
    [InlineData("2020-05-18T20:00:00+01:00", "%l:%M%P", " 8:00pm")]
    [InlineData("2020-05-18T20:00:00+01:00", "%-l:%M%P", "8:00pm")]
    [InlineData("2020-05-18T20:00:00+01:00", "%I:%M%P", "08:00pm")]
    [InlineData("2020-05-18T23:59:00+01:00", "%l:%M%P", "11:59pm")]
    [InlineData("2020-05-18T00:00:00+01:00", "%l:%M%P", "12:00am")]
    [InlineData("2020-05-18T11:59:00+01:00", "%l:%M%P", "11:59am")]
    public async Task Time12hFormatFormDateTimeOffset(string dateTimeOffset, string format, string expected)
    {
        var input = DateTimeValue.Create(DateTimeOffset.Parse(dateTimeOffset));

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder().WithCultureInfo(CultureInfo.InvariantCulture).Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("2020-05-18T02:13:09+00:00", "America/New_York", "2020-05-17T22:13:09-04:00")]
    [InlineData("2020-05-18T02:13:09+00:00", "Europe/London", "2020-05-18T03:13:09+01:00")]
    [InlineData("2020-05-18T02:13:09+00:00", "Europe/wrongTZ", "2020-05-18T02:13:09+00:00")]
    public async Task ChangeTimeZone(string initialDateTime, string timeZone, string expected)
    {
        var input = DateTimeValue.Create(DateTimeOffset.Parse(initialDateTime));

        var arguments = new FilterArguments(StringValue.Create(timeZone));
        var options = new TemplateOptionsBuilder().WithCultureInfo(CultureInfo.InvariantCulture).Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.ChangeTimeZone(input, arguments, context);

        Assert.Equal(expected, ((DateTimeOffset)result.ToObjectValue(context)).ToString("yyyy-MM-ddTHH:mm:ssK"));
    }

    [Fact]
    public async Task ChangeTimeZoneUsesConfiguredResolver()
    {
        var input = DateTimeValue.Create(DateTimeOffset.Parse("2020-05-18T02:13:09+00:00"));
        var arguments = new FilterArguments(StringValue.Create("Custom"));
        var customTimeZone = TimeZoneInfo.CreateCustomTimeZone("Custom", TimeSpan.FromHours(3), "Custom", "Custom");
        var resolvedId = "";
        var options = new TemplateOptionsBuilder()
            .WithTimeZoneResolver(id =>
            {
                resolvedId = id;
                return customTimeZone;
            })
            .Build();

        var result = await MiscFilters.ChangeTimeZone(input, arguments, new TemplateContext(options));

        Assert.Equal("Custom", resolvedId);
        Assert.Equal(
            "2020-05-18T05:13:09+03:00",
            ((DateTimeOffset)result.ToObjectValue(new TemplateContext())).ToString("yyyy-MM-ddTHH:mm:ssK"));
    }

    [Theory]
    [InlineData("2022-12-13T21:02:18.399+00:00", "utc", "2022-12-13T21:02:18.399+00:00")]
    [InlineData("2022-12-13T21:02:18.399+00:00", "America/New_York", "2022-12-13T21:02:18.399+00:00")]
    [InlineData("2022-12-13T21:02:18.399+00:00", "Australia/Adelaide", "2022-12-13T21:02:18.399+00:00")]
    [InlineData("2022-12-13T21:02:18.399", "utc", "2022-12-13T21:02:18.399+00:00")]
    [InlineData("2022-12-13T21:02:18.399", "America/New_York", "2022-12-13T21:02:18.399-05:00")]
    [InlineData("2022-12-13T21:02:18.399", "Australia/Adelaide", "2022-12-13T21:02:18.399+10:30")]
    [InlineData("2022-12-13T21:02:18.399+01:00", "utc", "2022-12-13T21:02:18.399+01:00")] // Parsed as UTC+1, converted to UTC
    public async Task DateFilterUsesContextTimezone(string initialDateTime, string timeZone, string expected)
    {
        // - When a TZ is provided in the source string, the resulting DateTimeOffset uses it
        // - When no TZ is provided, we assume the local offset (context.TimeZone)

        var input = StringValue.Create(initialDateTime);
        var context = new TemplateContext { TimeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZone) };

        var date = await MiscFilters.Date(input, new FilterArguments(StringValue.Create(RoundTripDateTimePattern)), context);

        Assert.Equal(expected, date.ToStringValue(context));
    }

    [Theory]
    [InlineData("2020-05-18T02:13:09+00:00", "America/New_York", "%l:%M%P", "10:13pm")]
    [InlineData("2020-05-18T02:13:09+00:00", "Europe/London", "%l:%M%P", "3:13am")]
    [InlineData("2020-05-18T02:13:09+00:00", "Europe/wrongTZ", "%l:%M%P", "2:13am")]
    [InlineData("2020-05-18T02:13:09+00:00", "Australia/Adelaide", "%l:%M%P", "11:43am")]
    public async Task ChangeTimeZoneAndApply12hFormat(string initialDateTime, string timeZone, string format, string expected)
    {
        var input = DateTimeValue.Create(DateTimeOffset.Parse(initialDateTime));
        var timeZoneArgument = new FilterArguments(StringValue.Create(timeZone));
        var formatArgument = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder().WithCultureInfo(CultureInfo.InvariantCulture).Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.ChangeTimeZone(input, timeZoneArgument, context);
        result = await MiscFilters.Date(result, formatArgument, context);

        Assert.Equal(expected, result.ToStringValue(context).Trim());
    }

    [Fact]
    public async Task ShouldChangeToLocalTimeZone()
    {
        // - When a TZ is provided in the source string, the resulting DateTimeOffset uses it
        // - When no TZ is provided, we assume the local offset (context.TimeZone)

        var input = StringValue.Create("2022-12-13T21:02:18.399+01:00");
        var context = new TemplateContext { TimeZone = Pacific };

        var date = await MiscFilters.ChangeTimeZone(input, new FilterArguments(StringValue.Create("local")), context);
        var formatted = await MiscFilters.Date(date, new FilterArguments(StringValue.Create(RoundTripDateTimePattern)), context);

        Assert.Equal("2022-12-13T12:02:18.399-08:00", formatted.ToStringValue(context));
    }

    [Fact]
    public async Task DateResolvesNow()
    {
        var input = StringValue.Create("now");
        var format = "%D";

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithNow(() => new DateTimeOffset(new DateTime(2017, 8, 1, 5, 4, 36, 123), new TimeSpan(0)))
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, arguments, context);

        Assert.Equal("08/01/17", result.ToStringValue(context));
    }

    [Fact]
    public async Task DateResolvesToday()
    {
        var input = StringValue.Create("today");
        var format = "%D";

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithNow(() => new DateTimeOffset(new DateTime(2017, 8, 1, 5, 4, 36, 123), new TimeSpan(0)))
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, arguments, context);

        Assert.Equal("08/01/17", result.ToStringValue(context));
    }

    // Checked with the Liquid gem, where Time.now is in the TZ time zone: the instant of Now, in the context's time zone.
    [Theory]
    [InlineData("UTC", "2026-03-04 18:00:00 +0000 1772647200")]
    [InlineData("America/New_York", "2026-03-04 13:00:00 -0500 1772647200")]
    [InlineData("Asia/Tokyo", "2026-03-05 03:00:00 +0900 1772647200")]
    public async Task NowIsInTheContextTimeZone(string timeZone, string expected)
    {
        var context = new TemplateContext
        {
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZone),
            Now = () => new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.FromHours(-8)),
        };

        var source = "{{ 'now' | date: '%F %T %z %s' }}|{{ 'Today' | date: '%F %T %z %s' }}|{{ 'now' | format_date: 'yyyy-MM-dd HH:mm:ss zzz' }}";
        var offset = expected.Split(' ')[2];

        Assert.Equal($"{expected}|{expected}|{expected.Substring(0, 19)} {offset.Substring(0, 3)}:{offset.Substring(3)}", await new FluidParser().Parse(source).RenderAsync(context));
    }

    [Fact]
    public async Task NowFollowsDaylightSavingTimeOfTheContextTimeZone()
    {
        var context = new TemplateContext { TimeZone = Eastern, Now = () => new DateTimeOffset(2026, 7, 4, 16, 0, 0, TimeSpan.Zero) };

        Assert.Equal("2026-07-04 12:00 -0400", await new FluidParser().Parse("{{ 'now' | date: '%F %R %z' }}").RenderAsync(context));
    }

    [Fact]
    public async Task FormatDate()
    {
        var input = StringValue.Create("now");
        var format = "d";

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithNow(() => new DateTimeOffset(new DateTime(2017, 8, 1, 5, 4, 36, 123), new TimeSpan(0)))
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.FormatDate(input, arguments, context);

        Assert.Equal("08/01/2017", result.ToStringValue(context));
    }

    [Fact]
    public async Task DateIsParsed()
    {
        var input = StringValue.Create("08/01/2017");
        var format = "%D";

        var arguments = new FilterArguments(StringValue.Create(format));
        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, arguments, context);

        // Like Ruby, the invariant culture reads dd/mm/yyyy.
        Assert.Equal("01/08/17", result.ToStringValue(context));
    }

    [Fact]
    public async Task FormatStringWithoutArgumentsDoesNotThrow()
    {
        var input = StringValue.Create("literal text");
        var context = new TemplateContext();

        var result = await MiscFilters.FormatString(input, FilterArguments.Empty, context);

        Assert.Equal("literal text", result.ToStringValue(context));
    }

    [Fact]
    public async Task DateWithoutFormatShouldReturnInput()
    {
        var input = StringValue.Create("01/08/2017");

        var options = new TemplateOptionsBuilder()
            .WithCultureInfo(CultureInfo.InvariantCulture)
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build();
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, FilterArguments.Empty, context);

        Assert.IsType<DateTimeValue>(result);
        Assert.Equal("2017-08-01 00:00:00 +0000", result.ToStringValue(context));
    }

    [Theory]
    [InlineData(0, "1969-12-31T19:00:00.000-05:00")]
    [InlineData(10, "1969-12-31T19:00:10.000-05:00")]
    [InlineData(-10, "1969-12-31T18:59:50.000-05:00")]
    public async Task DateNumberIsParsedAsSeconds(long number, string expected)
    {
        // The resulting DateTimeValue should use the default TimeZone

        var options = new TemplateOptionsBuilder().WithTimeZone(Eastern).Build();
        var input = NumberValue.Create(number);
        var format = new FilterArguments(StringValue.Create(RoundTripDateTimePattern));
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("0", "1970-01-01T00:00:00.000-05:00")]
    [InlineData("1:2", "1970-01-01T01:02:00.000-05:00")]
    [InlineData("1:2:3.1", "1970-01-01T01:02:03.100-05:00")]
    [InlineData("1.2:3", "1970-01-02T02:03:00.000-05:00")]
    [InlineData("-1:00", "1969-12-31T23:00:00.000-05:00")]
    public async Task DateTimeSpanIsATimeOfDayInTheTimeZone(string timespan, string expected)
    {
        var options = new TemplateOptionsBuilder().WithTimeZone(Eastern).Build();
        var input = FluidValue.Create(TimeSpan.Parse(timespan), options);
        var format = new FilterArguments(StringValue.Create(RoundTripDateTimePattern));
        var context = new TemplateContext(options);

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task NoTimeZoneIsParsedAsLocal()
    {
        var input = StringValue.Create("1970-01-01 00:00:00");
        var format = new FilterArguments(StringValue.Create(RoundTripDateTimePattern));
        var context = new TemplateContext { TimeZone = Pacific };

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal("1970-01-01T00:00:00.000-08:00", result.ToStringValue(context));
    }

    [Fact]
    public async Task TimeZoneIsParsed()
    {
        // This test ensures that when a TZ is specified it uses it instead of the settings one
        var input = StringValue.Create("1970-01-01 00:00:00 -05:00");

        var format = new FilterArguments(StringValue.Create("%s"));
        var context = new TemplateContext { TimeZone = TimeZoneInfo.Utc };

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal("18000", result.ToStringValue(context));
    }

    [Fact]
    public async Task DefaultTimeZoneIsSetWhenNotParsed()
    {
        // This test ensures that when a TZ is specified it uses it instead of the settings one
        var input = StringValue.Create("1970-01-01 00:00:00");

        var format = new FilterArguments(StringValue.Create("%s"));
        var context = new TemplateContext { TimeZone = Eastern };

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal("18000", result.ToStringValue(context));
    }

    [Fact]
    public async Task DefaultTimeZoneAppliesDaylightSaving()
    {
        // This test ensures that the DST is respected when TZ is rendered

        var input = StringValue.Create("2021-01-01 00:00:00");

        var format = new FilterArguments(StringValue.Create("%z"));
        var context = new TemplateContext { TimeZone = Pacific };

        var result = await MiscFilters.Date(input, format, context);

        Assert.Equal("-0800", result.ToStringValue(context));

        input = StringValue.Create("2021-06-01 00:00:00");

        result = await MiscFilters.Date(input, format, context);

        Assert.Equal("-0700", result.ToStringValue(context));
    }

    // Checked with the Liquid gem (TZ set to the time zone): a time skipped when the clocks move forward is read at the
    // offset before the gap and shown at the offset after it, a time that exists twice is read at the standard offset.
    [Theory]
    [InlineData("America/New_York", "2026-03-08 02:30:00", "2026-03-08 03:30:00 -0400 1772955000")]
    [InlineData("America/New_York", "2026-03-08 02:00:00", "2026-03-08 03:00:00 -0400 1772953200")]
    [InlineData("America/New_York", "2026-03-08T02:59:59", "2026-03-08 03:59:59 -0400 1772956799")]
    [InlineData("America/New_York", "March 8, 2026 2:30 am", "2026-03-08 03:30:00 -0400 1772955000")]
    [InlineData("America/New_York", "2026-03-08 01:59:59", "2026-03-08 01:59:59 -0500 1772953199")]
    [InlineData("America/New_York", "2026-03-08 03:00:00", "2026-03-08 03:00:00 -0400 1772953200")]
    [InlineData("America/New_York", "2026-11-01 01:30:00", "2026-11-01 01:30:00 -0500 1793514600")]
    [InlineData("Europe/Paris", "2026-03-29 02:30:00", "2026-03-29 03:30:00 +0200 1774747800")]
    [InlineData("Australia/Lord_Howe", "2026-10-04 02:15:00", "2026-10-04 02:45:00 +1100 1791042300")]
    [InlineData("America/Santiago", "2026-09-06 00:30:00", "2026-09-06 01:30:00 -0300 1788669000")]
    public async Task DateReadsTimesInADaylightSavingGapLikeRuby(string timeZone, string input, string expected)
    {
        var context = new TemplateContext { TimeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZone) };

        var result = await MiscFilters.Date(StringValue.Create(input), new FilterArguments(StringValue.Create("%F %T %z %s")), context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task DateReadsTheDaySamoaSkippedLikeRuby()
    {
        // Samoa moved from -10:00 to +14:00, its standard offset, and skipped 2011-12-30: the time is read at -10:00,
        // like Ruby. Windows' time zone data has no gap on this day, so only the instant is the same everywhere.
        var context = new TemplateContext { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Apia") };

        var result = await MiscFilters.Date(StringValue.Create("2011-12-30 12:00:00"), new FilterArguments(StringValue.Create("%F %T %z %s")), context);

        Assert.EndsWith(" 1325282400", result.ToStringValue(context));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal("2011-12-31 12:00:00 +1400 1325282400", result.ToStringValue(context));
        }
    }

    [Fact]
    public async Task DateReadsTimesInADaylightSavingGapWithACulture()
    {
        var context = new TemplateContext { TimeZone = Eastern, CultureInfo = new CultureInfo("en-US") };

        var result = await MiscFilters.Date(StringValue.Create("3/8/2026 2:30 AM"), new FilterArguments(StringValue.Create("%F %T %z %s")), context);

        Assert.Equal("2026-03-08 03:30:00 -0400 1772955000", result.ToStringValue(context));
    }

    [Fact]
    public async Task DateNumberIsParsedInLocalTimeZone()
    {
        // This test is issued from a template running in Ruby on a system with -5 TZ
        // {{ 0 | date: '%c' }}

        var input = NumberValue.Create(0);
        var format = new FilterArguments(StringValue.Create("%+"));
        var context = new TemplateContext { TimeZone = Eastern };

        var result = await MiscFilters.Date(input, format, context);

        // The abbreviation comes from the time zone database, which Windows doesn't have.
        Assert.Equal(OperatingSystem.IsWindows() ? "Wed Dec 31 19:00:00 -05:00 1969" : "Wed Dec 31 19:00:00 EST 1969", result.ToStringValue(context));
    }

    [Fact]
    public async Task DateIsParsedWithCulture()
    {
        var input = StringValue.Create("08/01/2017");
        var format = "%d/%m/%Y";

        var arguments = new FilterArguments(StringValue.Create(format));

        var context = new TemplateContext(new TemplateOptionsBuilder()
            .WithCultureInfo(new CultureInfo("fr-FR", useUserOverride: false))
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build());
        var resultFR = await MiscFilters.Date(input, arguments, context);

        context = new TemplateContext(new TemplateOptionsBuilder()
            .WithCultureInfo(new CultureInfo("en-US", useUserOverride: false))
            .WithTimeZone(TimeZoneInfo.Utc)
            .Build());
        var resultUS = await MiscFilters.Date(input, arguments, context);

        Assert.Equal("08/01/2017", resultFR.ToStringValue(context));
        Assert.Equal("01/08/2017", resultUS.ToStringValue(context));
    }

    [Theory]
    // Like Ruby's strftime, which Liquid uses: fixed patterns for %c, %x and %X, E and O modifiers, the # flag,
    // widths on text, and unknown conversions written as is.
    [InlineData("{{ 0 | date: '%c|%x|%X|%v|%Z|%::z|%:::z' }}", "Thu Jan  1 00:00:00 1970|01/01/70|00:00:00| 1-JAN-1970|UTC|+00:00:00|+00")]
    [InlineData("{{ 0 | date: '%EY %Oy %Ec|%#a %#b %#p %#Z %^P %#P' }}", "1970 70 Thu Jan  1 00:00:00 1970|THU JAN am utc AM AM")]
    [InlineData("{{ 0 | date: '%10p|%^10b|%010A|%3P|%10%|%10n|%3t|%10Z' }}", "        AM|       JAN|00Thursday| am|         %|         \n|  \t|       UTC")]
    [InlineData("{{ 0 | date: '%10u|%0e|%0k|%-L|%0N|%_z|%6z|%010z|%_10z|%-z' }}", "0000000004|01|00|000|000000000| +000|+00000|+000000000|      +000|+0000")]
    [InlineData("{{ 0 | date: '%10q|%:y|%:a|%Ez|%5E|%::::z|%--d|%-_d|%W|%-|%j' }}", "%10q|%:y|%:a|%Ez|%5E|%::::z|1|1|00|%-|001")]
    // Flags come before the width: after it, the conversion is written as is.
    [InlineData("{{ 0 | date: '%3-v|%3^a|%3_d|%3#b|%3:z|%-3d|%_3d|%03d|%^-3d' }}", "%3-v|%3^a|%3_d|%3#b|+00:00|1|  1|001|1")]
    [InlineData("{{ 0 | date: '%^c|%10x|%_10X|%-10D|%^r|%15F|%10c' }}", "THU JAN  1 00:00:00 1970|  01/01/70|  00:00:00|  01/01/70|12:00:00 AM|     1970-01-01|Thu Jan  1 00:00:00 1970")]
    [InlineData("{{ '2024-02-29T13:05:09.1234567Z' | date: '%L %N %3N %12N %1N %-N %_5L|%U %W %G %V %g %u %w %C %s' }}", "123 123456700 123 123456700000 1 123456700 12345|08 09 2024 09 24 4 4 20 1709211909")]
    [InlineData("{{ '2024-02-29T13:05:09-05:30' | date: '%z|%:z|%::z|%:::z|%_z|%_:z' }}", "-0530|-05:30|-05:30:00|-05:30| -530| -5:30")]
    [InlineData("{{ '2024-02-29T13:05:09+02:00' | date: '%:::z' }}|{{ 1709211909 | date: '%l %0l %I %k %H %P %p' }}", "+02| 1 01 01 13 13 pm PM")]
    // Like Ruby, a time with another offset than the one of the time zone has no zone name.
    [InlineData("{{ '2024-02-29T13:05:09+02:00' | date: '[%Z]' }}", "[]")]
    public async Task DateFormatsLikeRuby(string source, string expected)
    {
        var context = new TemplateContext { TimeZone = TimeZoneInfo.Utc };
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(context));
    }

    [Theory]
    // Like Ruby, a format that ends inside a conversion is invalid.
    [InlineData("%")]
    [InlineData("%Y %-")]
    [InlineData("a%10")]
    public async Task DateFormatEndingInsideAConversionIsInvalid(string format)
    {
        var template = new FluidParser().Parse("{{ 0 | date: '" + format + "' }}");
        var exception = await Assert.ThrowsAsync<LiquidException>(() => template.RenderAsync(new TemplateContext()).AsTask());
        Assert.Equal("invalid format: " + format, exception.Message);
    }

    [Theory]
    // Timestamps beyond a decimal or a date are returned unchanged.
    [InlineData("{{ 170070921190921190709211909 | date: '%Y' }}", "170070921190921190709211909")]
    [InlineData("{{ 253402300800 | date: '%Y' }}|{{ 253402300799 | date: '%Y' }}", "253402300800|9999")]
    public async Task DateOfHugeTimestamps(string source, string expected)
    {
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(new TemplateContext { TimeZone = TimeZoneInfo.Utc }));
    }

    [Theory]
    // Like Liquid, which downcases the string: any casing is the current time, but not with spaces.
    [InlineData("{{ 'now' | date: '%F' }}|{{ 'Now' | date: '%F' }}|{{ 'TODAY' | date: '%F' }}|{{ 'ToDay' | date: '%F' }}|{{ ' now ' | date: '%F' }}", "2017-08-01|2017-08-01|2017-08-01|2017-08-01| now ")]
    // Strings are parsed like Ruby's Time.parse: zone names, the ctime format, dd/mm/yyyy.
    [InlineData("{{ '2020-06-15 12:00:00 UTC' | date: '%F %R %z' }}|{{ '2020-06-15T12:00:00 PST' | date: '%F %R %z' }}|{{ '2020-06-15 12:00 edt' | date: '%F %R %z' }}", "2020-06-15 12:00 +0000|2020-06-15 12:00 -0800|2020-06-15 12:00 -0400")]
    [InlineData("{{ 'Fri Jul 16 01:00:00 2004' | date: '%F %R %z' }}|{{ 'Thu, 29 Nov 2001 14:33:20 +0100' | date: '%F %T %z' }}", "2004-07-16 01:00 +0000|2001-11-29 14:33:20 +0100")]
    [InlineData("{{ '15/06/2020' | date: '%F' }}|{{ '06/15/2020' | date: '%F' }}|{{ '15.06.2020' | date: '%F' }}|{{ '5/6/20' | date: '%F' }}", "2020-06-15|06/15/2020|2020-06-15|2005-06-20")]
    [InlineData("{{ '15 June 2020' | date: '%F' }}|{{ 'June 15, 2020 3pm' | date: '%F %R' }}|{{ '15-jun-2020' | date: '%F' }}|{{ '20200615T120000Z' | date: '%F %R %z' }}", "2020-06-15|2020-06-15 15:00|2020-06-15|2020-06-15 12:00 +0000")]
    // Missing fields come from the current time, up to the first one in the string.
    [InlineData("{{ '5 May' | date: '%F' }}|{{ 'Jun 15' | date: '%F %R' }}|{{ '12:30' | date: '%F %T' }}|{{ 'may' | date: '%F' }}", "2017-05-05|2017-06-15 00:00|2017-08-01 12:30:00|2017-05-01")]
    // Days after the end of the month and the 60th second overflow, other values out of range are not dates.
    [InlineData("{{ '2021-02-31' | date: '%F' }}|{{ '2020-06-15 23:59:60' | date: '%F %T' }}|{{ '2020-13-01' | date: '%F' }}|{{ '25:00' | date: '%F' }}", "2021-03-03|2020-06-16 00:00:00|2020-13-01|25:00")]
    // Strings without a date or time, numbers without a date pattern and offsets Ruby doesn't read.
    [InlineData("{{ '1,2,3' | date: '%F' }}|{{ '1 2 3' | date: '%F' }}|{{ '3 2' | date: '%F' }}|{{ '2,3' | date: '%F' }}|{{ '2020-06' | date: '%F' }}|{{ 'monday' | date: '%F' }}", "1,2,3|1 2 3|3 2|2,3|2020-06|monday")]
    [InlineData("{{ '2020-06-15T12:00:00+5' | date: '%T %z' }}|{{ 'Thu Nov 29 2001 14:33:20 GMT+0100' | date: '%T %z' }}|{{ '2020-06-15 12:00 +0530' | date: '%T %z' }}", "12:00:00 +0000|14:33:20 +0000|12:00:00 +0530")]
    // .NET offsets are whole minutes: the seconds of an offset move to the time, which keeps the instant of Ruby (%s).
    [InlineData("{{ '2020-06-15 12:00:00 +05:30:15' | date: '%s %T %z' }}|{{ '2020-06-15 12:00:00 -05:30:15' | date: '%s %T %z' }}|{{ '2020-06-15 12:00:00 +053015' | date: '%s' }}|{{ '2020-06-15 00:00:10 +00:00:15' | date: '%s %F %T %z' }}", "1592202585 11:59:45 +0530|1592242215 12:00:15 -0530|1592202585|1592179195 2020-06-14 23:59:55 +0000")]
    // An apostrophe can follow the day.
    [InlineData("{{ \"30'March 2020\" | date: '%F' }}|{{ \"5'may\" | date: '%F' }}", "2020-03-30|2017-05-05")]
    // Digits alone are a timestamp, even one that is out of range, and Ruby fails to apply am or pm to an hour over 32 bits.
    [InlineData("{{ '99999999999999999999' | date: '%F' }}|{{ '2020-06-15 3000000000pm' | date: '%F' }}|{{ '2020-06-15 2147483647pm' | date: '%F %R' }}", "99999999999999999999|2020-06-15 3000000000pm|2020-06-15 19:00")]
    // Like Liquid, only digits are a timestamp: Ruby's Time.parse doesn't read digits with a fraction.
    [InlineData("{{ '1592222400.75' | date: '%F' }}|{{ '0.5' | date: '%F' }}|{{ '1592222400.' | date: '%F' }}|{{ '-1.5' | date: '%F' }}|{{ '1e3' | date: '%F' }}|{{ '1,5' | date: '%F' }}", "1592222400.75|0.5|1592222400.|-1.5|1e3|1,5")]
    // Like Liquid, a number with a fraction isn't a timestamp: Ruby's Time.at is only called with an Integer.
    [InlineData("{{ 1592222400.75 | date: '%F' }}|{{ 1592222400.0 | date: '%F' }}|{{ 1592222400 | times: 1.0 | date: '%F' }}|{{ 1592222400 | date: '%F' }}|{{ -86400 | date: '%F' }}", "1592222400.75|1592222400.0|1592222400.0|2020-06-15|1969-12-31")]
    // Ordinal dates: an hour of 24 or 60 seconds stay in the day of the year, and the day has to exist.
    [InlineData("{{ '2020-166 12:00' | date: '%F %R' }}|{{ '2020-166 24:00' | date: '%F %R' }}|{{ '2020-166 23:59:60' | date: '%F %T' }}|{{ '2021-365 24:00' | date: '%F %R' }}", "2020-06-14 12:00|2020-06-14 00:00|2020-06-14 00:00:00|2021-12-31 00:00")]
    [InlineData("{{ '2020-001 24:00' | date: '%F' }}|{{ '2020-366' | date: '%F' }}|{{ '2021-366' | date: '%F' }}|{{ '2020166T2400' | date: '%F %R' }}", "2020-001 24:00|2020-12-31|2021-366|2020-06-14 00:00")]
    public async Task DateParsesStringsLikeRuby(string source, string expected)
    {
        var context = new TemplateContext { TimeZone = TimeZoneInfo.Utc, Now = () => new DateTimeOffset(2017, 8, 1, 5, 4, 36, TimeSpan.Zero) };
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(context));
    }

    [Fact]
    public async Task DateDoesNotParseLongStrings()
    {
        // Ruby's Date._parse rejects strings longer than 128 characters.
        var date = "2020-01-01" + new string(' ', 117) + "x";
        var template = new FluidParser().Parse("{{ d | date: '%F' }}");

        var context = new TemplateContext { TimeZone = TimeZoneInfo.Utc };
        context.SetValue("d", date);
        Assert.Equal("2020-01-01", await template.RenderAsync(context));

        context.SetValue("d", date + "x");
        Assert.Equal(date + "x", await template.RenderAsync(context));

        // The limit applies to the downcased string, where U+0130 is two characters.
        context.SetValue("d", date.Substring(0, 127) + "I");
        Assert.Equal("2020-01-01", await template.RenderAsync(context));

        context.SetValue("d", date.Substring(0, 127) + "\u0130");
        Assert.Equal(date.Substring(0, 127) + "\u0130", await template.RenderAsync(context));
    }

    [Theory]
    [InlineData("fr-FR", "15 juin 2020", "2020-06-15")]
    [InlineData("fr-FR", "2020-06-15 12:00:00 UTC", "2020-06-15")]
    [InlineData("en-US", "Fri Jul 16 01:00:00 2004", "2004-07-16")]
    public async Task DateParsesWithCultureThenLikeRuby(string culture, string date, string expected)
    {
        // A culture reads its own formats, then the ones of Time.parse.
        var context = new TemplateContext { CultureInfo = new CultureInfo(culture, useUserOverride: false), TimeZone = TimeZoneInfo.Utc };
        context.SetValue("d", date);
        Assert.Equal(expected, await new FluidParser().Parse("{{ d | date: '%F' }}").RenderAsync(context));
    }

    [Fact]
    public async Task DateIsRenderedWithCulture()
    {
        // This tests 4 things:
        // - The date is parsed with the specified culture (July vs February)
        // - The date is rendered with the specified culture (French vs English)
        // - The date is rendered with the specified timezone (UTC)
        // - The uppercase modifier is applied with the culture (Turkish i)

        var input = StringValue.Create("07/02/2017");
        var format = "%^A %-d %^B %Y %H:%M:%S";

        var arguments = new FilterArguments(StringValue.Create(format));

        var context = new TemplateContext { CultureInfo = new CultureInfo("fr-FR", useUserOverride: false), TimeZone = TimeZoneInfo.Utc };
        var resultFR = await MiscFilters.Date(input, arguments, context);

        context = new TemplateContext { CultureInfo = new CultureInfo("tr-TR", useUserOverride: false), TimeZone = TimeZoneInfo.Utc };
        var resultTR = await MiscFilters.Date(input, arguments, context);

        context = new TemplateContext { CultureInfo = new CultureInfo("en-US", useUserOverride: false), TimeZone = TimeZoneInfo.Utc };
        var resultUS = await MiscFilters.Date(input, arguments, context);

        Assert.Equal("SALI 7 ŞUBAT 2017 00:00:00", resultTR.ToStringValue(context));
        Assert.Equal("MARDI 7 FÉVRIER 2017 00:00:00", resultFR.ToStringValue(context));
        Assert.Equal("SUNDAY 2 JULY 2017 00:00:00", resultUS.ToStringValue(context));
    }

    // The expected results are the ones of StringUtils.to_utf8_handle in https://github.com/Shopify/liquid-spec.
    [Theory]
    [InlineData("SomeThing", "something")]
    [InlineData("capsONInside", "capsoninside")]
    [InlineData("CAPSOnOUTSIDE", "capsonoutside")]
    [InlineData("ALLCAPS", "allcaps")]
    [InlineData("One1Two2Three3", "one1two2three3")]
    [InlineData("ONE1TWO2THREE3", "one1two2three3")]
    [InlineData("First_Second_ThirdHi", "first_second_thirdhi")]
    [InlineData("100% M & Ms!!!", "100-m-ms")]
    [InlineData("!!!100% M & Ms", "100-m-ms")]
    [InlineData("!HelloWorld", "helloworld")]
    [InlineData("hello world", "hello-world")]
    [InlineData("  my-first-post  ", "my-first-post")]
    [InlineData("red t-shirt", "red-t-shirt")]
    [InlineData("product 2 pack", "product-2-pack")]
    [InlineData("men's shoes", "mens-shoes")]
    [InlineData("men\u2019s shoes", "men-s-shoes")]
    [InlineData("HELLO WORLD", "hello-world")]
    [InlineData("T-SHIRT XL", "t-shirt-xl")]
    [InlineData("ROCK'N'ROLL", "rocknroll")]
    [InlineData("ALLCAPS!", "allcaps")]
    [InlineData("CAFÉ CRÈME", "cafe-creme")]
    [InlineData("shirt (red) [new]", "shirt-red-new")]
    [InlineData("item[0]", "item0")]
    [InlineData("24\"TV", "24tv")]
    [InlineData("cafe\u0301s", "cafes")]
    [InlineData(" - ", "")]
    [InlineData("", "")]
    [InlineData("Land-Österreich", "land-osterreich")]
    [InlineData("Straße", "strasse")]
    [InlineData("สวัสดี", "สวัสดี")]
    [InlineData("Привет Мир", "привет-мир")]
    [InlineData("日本語 テスト", "日本語-テスト")]
    [InlineData("I ❤ Fluid", "i-❤-fluid")]
    [InlineData("_private_", "_private_")]
    [InlineData("Men's T-Shirts (Red)", "mens-t-shirts-red")]
    [InlineData("İstanbul", "i\u0307stanbul")]
    [InlineData("½ price", "price")]
    [InlineData("Health potion", "health-potion")]
    [InlineData("D'Angelo", "dangelo")]
    [InlineData("iPad (10th gen)", "ipad-10th-gen")]
    [InlineData("a--b", "a-b")]
    public async Task Handleize(string text, string expected)
    {
        var input = StringValue.Create(text);

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Handleize(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task HandleizeShouldNotDependOnTheCulture()
    {
        var context = new TemplateContext { CultureInfo = new CultureInfo("tr-TR", useUserOverride: false) };
        var result = await MiscFilters.Handleize(StringValue.Create("BIG TITLE"), new FilterArguments(), context);

        Assert.Equal("big-title", result.ToStringValue(context));
    }

    [Fact]
    public async Task HandleizeShouldSeparateWordsOnLoneSurrogates()
    {
        var context = new TemplateContext();
        var result = await MiscFilters.Handleize(StringValue.Create("\u00C9a\uD83Db\uDE00"), new FilterArguments(), context);

        Assert.Equal("ea-b", result.ToStringValue(context));
    }

    [Fact]
    public async Task HandleizeLargeInput()
    {
        var value = new string('a', 377_000);
        var result = await MiscFilters.Handleize(StringValue.Create(value), new FilterArguments(), new TemplateContext());

        Assert.Equal(value, result.ToStringValue(new TemplateContext()));
    }

    [Theory]
    [InlineData("Hello World!", "\"Hello World!\"")]
    [InlineData("\"", "\"\\u0022\"")]
    [InlineData("'", "\"\\u0027\"")]
    [InlineData(123, "123")]
    [InlineData(123.12, "123.12")]
    [InlineData(-123.12, "-123.12")]
    [InlineData(null, "null")]
    [InlineData("", "\"\"")]
    [InlineData(new int[] { 1, 2, 3 }, "[1,2,3]")]
    [InlineData(new string[] { "a", "b", "c" }, "[\"a\",\"b\",\"c\"]")]
    [InlineData(new object[0], "[]")]
    [InlineData(new object[] { 1, "a", true }, "[1,\"a\",true]")]
    public async Task Json(object value, string expected)
    {
        var input = FluidValue.Create(value, TemplateOptions.Default);

        var arguments = new FilterArguments();
        var context = new TemplateContext();

        var result = await MiscFilters.Json(input, arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Fact]
    public async Task JsonShouldIgnoreStaticMembers()
    {
        var model = new JsonWithStaticMember { Id = 100 };
        var input = FluidValue.Create(model, TemplateOptions.Default);
        var options = new TemplateOptionsBuilder().Build();

        var result = await MiscFilters.Json(input, new FilterArguments(), new TemplateContext(options));
        Assert.Equal("{\"Id\":100}", result.ToStringValue(new TemplateContext()));
    }

    [Fact]
    public async Task JsonShouldWriteNullIfDictionaryNotReturnFluidIndexable()
    {
        var model = new
        {
            Id = 1,
            WithoutIndexable = new DictionaryWithoutIndexableTestObjects(new { }),
            Bool = true
        };
        var options = new TemplateOptionsBuilder().Build();
        var input = FluidValue.Create(model, options);
        var result = await MiscFilters.Json(input, new FilterArguments(), new TemplateContext(options));
        Assert.Equal("{\"Id\":1,\"WithoutIndexable\":null,\"Bool\":true}", result.ToStringValue(new TemplateContext()));
    }

    [Fact]
    public async Task JsonShouldWriteValuesWithCorrectDataTypeForJObjectInput()
    {
        var model = new JObject
        {
            ["a"] = true,
            ["b"] = 1,
            ["c"] = new DateTimeOffset(2017, 6, 8, 12, 53, 10, new TimeSpan(-7, 0, 0)),
            ["d"] = "string",
            ["e"] = null,
            ["f"] = new JObject
            {
                ["f_a"] = 1.2,
                ["f_b"] = false,
                ["f_c"] = ""
            },
            ["g"] = new JArray
            {
                "val1", "val2"
            }
        };
        var input = FluidValue.Create(model, TemplateOptions.Default);
        var result = await MiscFilters.Json(input, new FilterArguments(), new TemplateContext(TemplateOptions.Default));
        var expected = "{\"a\":true,\"b\":1,\"c\":\"06/08/2017 12:53:10 -07:00\",\"d\":\"string\",\"e\":null,\"f\":{\"f_a\":1.2,\"f_b\":false,\"f_c\":\"\"},\"g\":[\"val1\",\"val2\"]}";
        Assert.Equal(expected, result.ToStringValue(new TemplateContext()));
    }

    [Fact]
    public async Task JsonShouldEncodeUnicodeChars()
    {
        var input = FluidValue.Create("你好，这是一条短信", TemplateOptions.Default);
        var result = await MiscFilters.Json(input, new FilterArguments(), new TemplateContext(TemplateOptions.Default));
        var expected = @"""\u4F60\u597D\uFF0C\u8FD9\u662F\u4E00\u6761\u77ED\u4FE1""";
        Assert.Equal(expected, result.ToStringValue(new TemplateContext()));
    }

    [Fact]
    public async Task JsonShouldUseJsonSerializerOption()
    {
        var options = new TemplateOptionsBuilder()
            .WithJsonSerializerOptions(new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            })
            .Build();

        var input = FluidValue.Create("你好，这是一条短信", options);
        var result = await MiscFilters.Json(input, new FilterArguments(), new TemplateContext(options));
        var expected = @"""你好，这是一条短信""";
        Assert.Equal(expected, result.ToStringValue(new TemplateContext()));
    }

    [Fact]
    public async Task JsonShouldSerializeEnumsAsStrings()
    {
        var options = new TemplateOptionsBuilder().Build();

        var input = FluidValue.Create(Colors.Red, options);
        var context = new TemplateContext(options);
        var result = await MiscFilters.Json(input, new FilterArguments(), context);

        // Enum is converted to StringValue by default, so it's serialized as a string
        Assert.Equal("\"Red\"", result.ToStringValue(context));
    }

    [Fact]
    public async Task JsonShouldSerializeEnumsInObjectsAsStrings()
    {
        var options = new TemplateOptionsBuilder()
            .WithJsonSerializerOptions(new JsonSerializerOptions
            {
                Converters = { new JsonStringEnumConverter() }
            })
            .Build();

        var input = FluidValue.Create(new Person { EyesColor = Colors.Red }, options);
        var context = new TemplateContext(options);
        var result = await MiscFilters.Json(input, new FilterArguments(), context);

        // Enum should be serialized as string ("Red")
        Assert.Equal("{\"Firstname\":null,\"Lastname\":null,\"EyesColor\":\"Red\",\"Address\":null}", result.ToStringValue(context));
    }

    [Theory]
    [InlineData("", "", "", "0")]
    [InlineData(123456, "", "", "123456")]
    [InlineData(123456.00, "", "en-US", "123456")]
    [InlineData(123456.00, "N2", "en-US", "123,456.00")]
    [InlineData(123456.00, "C2", "en-US", "$123,456.00")]

    // Skip tests with spaces as Linux and Windows implementation don't use the same space
    //[InlineData(123456.00, "C2", "fr-FR", "123 456,00 €")]
    //[InlineData("123456.00", "C2", "fr-FR", "123 456,00 €")]
    public async Task FormatNumber(object input, string format, string culture, string expected)
    {
        var cultureInfo = String.IsNullOrEmpty(culture)
            ? CultureInfo.InvariantCulture
            : CultureInfo.CreateSpecificCulture(culture)
            ;

        var arguments = new FilterArguments(StringValue.Create(format));
        var context = new TemplateContext(new TemplateOptionsBuilder().WithCultureInfo(cultureInfo).Build());

        var result = await MiscFilters.FormatNumber(FluidValue.Create(input, context.Options), arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("", new object[] { 123 }, "", "")]
    [InlineData("{0}", new object[] { 123 }, "", "123")]
    [InlineData("hello {0}", new object[] { "world", 123 }, "", "hello world")]
    [InlineData("{0:C2} {1:N2}", new object[] { 123, 456 }, "fr-FR", "123,00 € 456,00")]
    public async Task FormatString(object input, object[] args, string culture, string expected)
    {
        var cultureInfo = String.IsNullOrEmpty(culture)
            ? CultureInfo.InvariantCulture
            : CultureInfo.CreateSpecificCulture(culture)
            ;

        var context = new TemplateContext(new TemplateOptionsBuilder().WithCultureInfo(cultureInfo).Build());
        var arguments = new FilterArguments(args.Select(x => FluidValue.Create(x, context.Options)).ToArray());

        var result = await MiscFilters.FormatString(FluidValue.Create(input, context.Options), arguments, context);

        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    [InlineData("de-DE", "1.234,50", "01. März 2017", "1.234,5")]
    [InlineData("de", "1.234,50", "01. März 2017", "1.234,5")] // A neutral culture resolves to its specific culture.
    [InlineData("not a culture", "1,234.50", "01. March 2017", "1,234.5")] // An invalid name uses the invariant culture of the context.
    public async Task FormatFiltersUseTheCultureArgument(string culture, string expectedNumber, string expectedDate, string expectedString)
    {
        var context = new TemplateContext();
        var number = NumberValue.Create(1234.5m);
        var date = FluidValue.Create(new DateTimeOffset(2017, 3, 1, 0, 0, 0, TimeSpan.Zero), context.Options);
        var name = StringValue.Create(culture);

        // The second iteration uses the cached culture.
        for (var i = 0; i < 2; i++)
        {
            var formattedNumber = await MiscFilters.FormatNumber(number, new FilterArguments(StringValue.Create("N2"), name), context);
            Assert.Equal(expectedNumber, formattedNumber.ToStringValue(context));

            var formattedDate = await MiscFilters.FormatDate(date, new FilterArguments(StringValue.Create("dd. MMMM yyyy"), name), context);
            Assert.Equal(expectedDate, formattedDate.ToStringValue(context));

            var formattedString = await MiscFilters.FormatString(StringValue.Create("{0:N1}"), new FilterArguments(number).Add("culture", name), context);
            Assert.Equal(expectedString, formattedString.ToStringValue(context));
        }
    }

    [Fact]
    public async Task FormatNumberUsesEachCultureWhenNamesShareACacheSlot()
    {
        // There are more specific cultures than slots in the culture cache, so some names replace others.
        var context = new TemplateContext();
        var number = NumberValue.Create(1234.5m);

        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            var formatted = await MiscFilters.FormatNumber(number, new FilterArguments(StringValue.Create("C2"), StringValue.Create(culture.Name)), context);
            Assert.Equal(1234.5m.ToString("C2", CultureInfo.CreateSpecificCulture(culture.Name)), formatted.ToStringValue(context));
        }
    }

    [Fact]
    public async Task MD5()
    {
        // Arrange
        var input = StringValue.Create("Fluid");
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.MD5(input, arguments, context);

        // Assert
        Assert.Equal("c2e7db5ac7ab74ea4bb9a7a89d251f3a", result.ToStringValue(context));
    }

    [Fact]
    public async Task Sha1()
    {
        // Arrange
        var input = StringValue.Create("Fluid");
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.Sha1(input, arguments, context);

        // Assert
        Assert.Equal("8bc9b7abbb676300656203a17863a0f0b8a2c2bf", result.ToStringValue(context));
    }

    [Fact]
    public async Task Sha256()
    {
        // Arrange
        var input = StringValue.Create("Fluid");
        var arguments = new FilterArguments();
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.Sha256(input, arguments, context);

        // Assert
        Assert.Equal("c7ac4687585ab5d3d5030db5a5cfc959fdf4e608cc396f1f615db345e35adb9e", result.ToStringValue(context));
    }

    [Theory]
    // Like Shopify, a nil key or message is an empty string.
    [InlineData(null, "Fluid", "47ab4d87fabf7a7162d59c57298780904de9e245")]
    [InlineData("secret_key", null, "9ccad9184d941469b4e96cb84794e9bb488414d2")]
    [InlineData("secret_key", "", "9ccad9184d941469b4e96cb84794e9bb488414d2")]
    [InlineData(null, null, "fbdb1d1b18aa6c08324b7d64b71fb76370690e1d")]
    [InlineData("", "", "fbdb1d1b18aa6c08324b7d64b71fb76370690e1d")]
    [InlineData("", "Fluid", "47ab4d87fabf7a7162d59c57298780904de9e245")]
    [InlineData("secret_key", "Fluid", "1061ea276551355150b8581aa64dca829d41e357")]
    public async Task HmacSha1(string key, string value, string expected)
    {
        // Arrange
        FluidValue input = value is null
            ? NilValue.Instance
            : StringValue.Create(value);
        var arguments = new FilterArguments(FluidValue.Create(key, TemplateOptions.Default));
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.HmacSha1(input, arguments, context);

        // Assert
        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    // Like Shopify, a nil key or message is an empty string.
    [InlineData(null, "Fluid", "e9f2db8bd3900c469e4b560227c5d53b48f644208a13de05bb400f7611d1a623")]
    [InlineData("secret_key", null, "f304c11274cabc93abe79f3abb848b94026d3e1c9a49071ea96fbece9b9f2bb0")]
    [InlineData("secret_key", "", "f304c11274cabc93abe79f3abb848b94026d3e1c9a49071ea96fbece9b9f2bb0")]
    [InlineData(null, null, "b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad")]
    [InlineData("", "", "b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad")]
    [InlineData("", "Fluid", "e9f2db8bd3900c469e4b560227c5d53b48f644208a13de05bb400f7611d1a623")]
    [InlineData("secret_key", "Fluid", "ac08ee5cdd007e1069680e93eb512049f5ff12afd0fe101de5c9b5043a047ea4")]
    public async Task HmacSha256(string key, string value, string expected)
    {
        // Arrange
        FluidValue input = value is null
            ? NilValue.Instance
            : StringValue.Create(value);
        var arguments = new FilterArguments(FluidValue.Create(key, TemplateOptions.Default));
        var context = new TemplateContext();

        // Act
        var result = await MiscFilters.HmacSha256(input, arguments, context);

        // Assert
        Assert.Equal(expected, result.ToStringValue(context));
    }

    [Theory]
    // Like Shopify, an empty or nil value is hashed as an empty string instead of rendering nothing.
    [InlineData("{{ '' | md5 }}", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("{{ nil | md5 }}", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("{{ missing | md5 }}", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("{{ empty | md5 }}", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("{{ '' | sha1 }}", "da39a3ee5e6b4b0d3255bfef95601890afd80709")]
    [InlineData("{{ nil | sha1 }}", "da39a3ee5e6b4b0d3255bfef95601890afd80709")]
    [InlineData("{{ missing | sha1 }}", "da39a3ee5e6b4b0d3255bfef95601890afd80709")]
    [InlineData("{{ blank | sha1 }}", "da39a3ee5e6b4b0d3255bfef95601890afd80709")]
    [InlineData("{{ '' | sha256 }}", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("{{ nil | sha256 }}", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("{{ missing | sha256 }}", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("{{ nil | hmac_sha1: 'k' }}", "3a84a218ee6665209bb70e84525dd837645a1965")]
    [InlineData("{{ missing | hmac_sha1: 'k' }}", "3a84a218ee6665209bb70e84525dd837645a1965")]
    [InlineData("{{ '' | hmac_sha1: 'k' }}", "3a84a218ee6665209bb70e84525dd837645a1965")]
    [InlineData("{{ 'a' | hmac_sha1: nil }}", "7f984109f39759f3f41dba04f5183741e36f1445")]
    [InlineData("{{ 'a' | hmac_sha1: missing }}", "7f984109f39759f3f41dba04f5183741e36f1445")]
    [InlineData("{{ 'a' | hmac_sha1: '' }}", "7f984109f39759f3f41dba04f5183741e36f1445")]
    [InlineData("{{ nil | hmac_sha1: nil }}", "fbdb1d1b18aa6c08324b7d64b71fb76370690e1d")]
    [InlineData("{{ nil | hmac_sha256: 'k' }}", "8bb990c40a7d61cb97597a942125025be50ac8beb74436e3735b98893a7f6620")]
    [InlineData("{{ missing | hmac_sha256: 'k' }}", "8bb990c40a7d61cb97597a942125025be50ac8beb74436e3735b98893a7f6620")]
    [InlineData("{{ '' | hmac_sha256: 'k' }}", "8bb990c40a7d61cb97597a942125025be50ac8beb74436e3735b98893a7f6620")]
    [InlineData("{{ 'a' | hmac_sha256: nil }}", "9615a95d4a336118c435b9cd54c5e8644ab956b573aa2926274a1280b6674713")]
    [InlineData("{{ 'a' | hmac_sha256: missing }}", "9615a95d4a336118c435b9cd54c5e8644ab956b573aa2926274a1280b6674713")]
    [InlineData("{{ 'a' | hmac_sha256: '' }}", "9615a95d4a336118c435b9cd54c5e8644ab956b573aa2926274a1280b6674713")]
    [InlineData("{{ nil | hmac_sha256: nil }}", "b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad")]
    public async Task HashFiltersHashEmptyAndNilValues(string source, string expected)
    {
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(new TemplateContext()));
    }

    [Theory]
    // Like Shopify, the hash filters take no argument and the HMAC ones only a key, which is required.
    [InlineData("{{ 'a' | md5: 1 }}", "Wrong number of arguments for 'md5' (given 1, expected 0)")]
    [InlineData("{{ 'a' | sha1: 1 }}", "Wrong number of arguments for 'sha1' (given 1, expected 0)")]
    [InlineData("{{ 'a' | sha256: 1 }}", "Wrong number of arguments for 'sha256' (given 1, expected 0)")]
    [InlineData("{{ 'a' | hmac_sha1 }}", "Wrong number of arguments for 'hmac_sha1' (given 0, expected 1)")]
    [InlineData("{{ 'a' | hmac_sha1: 'k', 1 }}", "Wrong number of arguments for 'hmac_sha1' (given 2, expected 1)")]
    [InlineData("{{ 'a' | hmac_sha256 }}", "Wrong number of arguments for 'hmac_sha256' (given 0, expected 1)")]
    [InlineData("{{ 'a' | hmac_sha256: 'k', 1 }}", "Wrong number of arguments for 'hmac_sha256' (given 2, expected 1)")]
    public async Task HashFiltersCheckTheirArguments(string source, string expected)
    {
        var template = new FluidParser().Parse(source);
        var exception = await Assert.ThrowsAsync<LiquidException>(() => template.RenderAsync(new TemplateContext()).AsTask());
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task HashFiltersHashAValueWithoutStringAsAnEmptyString()
    {
        // An object whose ToString() returns null has a null string value.
        var input = FluidValue.Create(new NullToString(), TemplateOptions.Default);
        Assert.Null(input.ToStringValue(new TemplateContext()));

        await AssertHashesMatchUtf8BytesAsync(input, "", "secret_key");

        var context = new TemplateContext();
        var keyArguments = new FilterArguments(input);
        Assert.Equal("7f984109f39759f3f41dba04f5183741e36f1445", (await MiscFilters.HmacSha1(StringValue.Create("a"), keyArguments, context)).ToStringValue(context));
        Assert.Equal("9615a95d4a336118c435b9cd54c5e8644ab956b573aa2926274a1280b6674713", (await MiscFilters.HmacSha256(StringValue.Create("a"), keyArguments, context)).ToStringValue(context));
    }

    private sealed class NullToString
    {
        public override string ToString() => null;
    }

    // Hashes of the UTF-8 bytes, from Python's hashlib and hmac.
    [Theory]
    [InlineData("héllo wörld, 日本語 😀", 1, "secret_key",
        "524bc5b981501072b560909ac600105f",
        "25966f8cf10d6c1b477e47e941b0758210ee1bd4",
        "62bfd2d1749540ef6766c0ec7842b9a14c415534ea282531315a250de461cf4a",
        "6a50d391b6a52aeeb1087cf5f7537f37e86c263e",
        "d4a6aee8ea9953c86ad10e891cb1a56b794f7b2d1b5a81e75252c9529ad0a988")]
    [InlineData("日本語😀", 50000, "secret_key",
        "7321371bd6d15bb3280407def2294568",
        "d4b7d9e22a5a58b93e42b821d68151656749c4ef",
        "38c9b99f217ab2ee30861fc77850ce64a9cb9886912b66a65e8c94cdc7ce8dd3",
        "d55a4430ace4bb0b741547a4d4b68fc37bbc654a",
        "cb9c08d2a9fc777d7f67ba228c25aec570150d6c56bb224c92339c82714dc460")]
    [InlineData("Fluid", 1, "clé 🔑",
        "c2e7db5ac7ab74ea4bb9a7a89d251f3a",
        "8bc9b7abbb676300656203a17863a0f0b8a2c2bf",
        "c7ac4687585ab5d3d5030db5a5cfc959fdf4e608cc396f1f615db345e35adb9e",
        "9921193647e9656f81040749fa1ebbedac300f25",
        "cbff0d48811e9b1f66aedf5b390b219e57531f2bdaf12965a621fa187cd4aa05")]
    public async Task HashFiltersHashUtf8Bytes(string unit, int count, string key, string md5, string sha1, string sha256, string hmacSha1, string hmacSha256)
    {
        var input = StringValue.Create(string.Concat(Enumerable.Repeat(unit, count)));

        await AssertHashesAsync(input, key, md5, sha1, sha256, hmacSha1, hmacSha256);
    }

    [Fact]
    public async Task HashFiltersReplaceLoneSurrogates()
    {
        // Like Encoding.UTF8.GetBytes, which encodes U+FFFD in place of a surrogate that has no pair.
        foreach (var count in new[] { 1, 100, 10_000 })
        {
            var input = StringValue.Create(string.Concat(Enumerable.Repeat("a\ud83db\udc00", count)));
            var expected = string.Concat(Enumerable.Repeat("a\ufffdb\ufffd", count));

            await AssertHashesMatchUtf8BytesAsync(input, expected, "secret_key");
        }
    }

    [Theory]
    [InlineData("a")]
    [InlineData("é")]
    [InlineData("日")]
    [InlineData("😀")]
    [InlineData("aé日😀")]
    public async Task HashFiltersHashValuesOfAnyLength(string unit)
    {
        // Around the sizes where an implementation may switch from the stack to a rented buffer, or read in chunks.
        foreach (var count in new[] { 1, 2, 21, 22, 42, 43, 63, 64, 65, 84, 85, 86, 127, 128, 129, 255, 256, 257, 341, 342, 511, 512, 513, 1023, 1024, 1025, 4095, 4096, 4097, 81_920, 100_000 })
        {
            var value = string.Concat(Enumerable.Repeat(unit, count));

            // The value is also the key, to cover keys of all these lengths.
            await AssertHashesMatchUtf8BytesAsync(StringValue.Create(value), value, value);
        }
    }

    private static Task AssertHashesMatchUtf8BytesAsync(FluidValue input, string expectedValue, string key)
    {
        var bytes = Encoding.UTF8.GetBytes(expectedValue);
        var keyBytes = Encoding.UTF8.GetBytes(key);

#pragma warning disable CA5350, CA5351 // Weak and broken algorithms, which these filters expose.
        return AssertHashesAsync(input, key,
            Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes)),
            Convert.ToHexStringLower(SHA1.HashData(bytes)),
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            Convert.ToHexStringLower(HMACSHA1.HashData(keyBytes, bytes)),
            Convert.ToHexStringLower(HMACSHA256.HashData(keyBytes, bytes)));
#pragma warning restore CA5350, CA5351
    }

    private static async Task AssertHashesAsync(FluidValue input, string key, string md5, string sha1, string sha256, string hmacSha1, string hmacSha256)
    {
        var context = new TemplateContext();
        var none = new FilterArguments();
        var keyArguments = new FilterArguments(StringValue.Create(key));

        Assert.Equal(md5, (await MiscFilters.MD5(input, none, context)).ToStringValue(context));
        Assert.Equal(sha1, (await MiscFilters.Sha1(input, none, context)).ToStringValue(context));
        Assert.Equal(sha256, (await MiscFilters.Sha256(input, none, context)).ToStringValue(context));
        Assert.Equal(hmacSha1, (await MiscFilters.HmacSha1(input, keyArguments, context)).ToStringValue(context));
        Assert.Equal(hmacSha256, (await MiscFilters.HmacSha256(input, keyArguments, context)).ToStringValue(context));
    }

    public static class TestObjects
    {
        public class Node
        {
            public string Name { get; set; }
            public Node NodeRef { get; set; }
        }

        public class MultipleNode
        {
            public string Name { get; set; }

            public Node Node1 { get; set; }

            public Node Node2 { get; set; }
        }

        public static Node RecursiveReferenceObject
        {
            get
            {
                var parent = new Node
                {
                    Name = "Object1",
                };
                var child = new Node
                {
                    Name = "Child1",
                    NodeRef = parent
                };
                parent.NodeRef = child;
                return parent;
            }
        }

        public static object SiblingPropertiesHaveSameReferenceObject
        {
            get
            {
                var n = RecursiveReferenceObject;
                var m = new MultipleNode
                {
                    Name = "MultipleNode1",
                    Node1 = n,
                    Node2 = n
                };
                return m;
            }
        }
    }

    private class JsonAccessStrategy
    {
        public string Visible { get; set; } = "Visible";
        public string Null { get; set; }
        public string Hidden { get; set; } = "Hidden";
    }

    private class JsonWithStaticMember
    {
        public static int StaticMember { get; set; } = 1;
        public int Id { get; set; }
    }

    private class DictionaryWithoutIndexableTestObjects : ObjectValueBase
    {
        public override FluidValues Type => FluidValues.Dictionary;
        public DictionaryWithoutIndexableTestObjects(object value) : base(value)
        {

        }
    }

    [Theory]
    // Like Liquid, an empty or nil format returns the input unchanged.
    [InlineData("{{ '2024-01-15' | date: '' }}", "2024-01-15")]
    [InlineData("{{ 0 | date: '' }}", "0")]
    [InlineData("{{ '2024-01-15' | date: nil }}", "2024-01-15")]
    [InlineData("{{ 'March4' | date: missing }}", "March4")]
    [InlineData("{{ '2024-01-15' | date: '%Y' }}", "2024")]
    public async Task DateWithEmptyFormatReturnsInput(string source, string expected)
    {
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(new TemplateContext()));
    }

    [Theory]
    // Like Liquid, any truthy allow_false allows false.
    [InlineData("{{ false | default: 'D', allow_false: '' }}|{{ false | default: 'D', allow_false: 'x' }}|{{ false | default: 'D', allow_false: 1 }}|{{ false | default: 'D', allow_false: true }}", "false|false|false|false")]
    [InlineData("{{ false | default: 'D', allow_false: false }}|{{ false | default: 'D', allow_false: nil }}|{{ nil | default: 'D', allow_false: true }}", "D|D|D")]
    public async Task DefaultAllowFalseUsesTruthiness(string source, string expected)
    {
        Assert.Equal(expected, await new FluidParser().Parse(source).RenderAsync(new TemplateContext()));
    }
}
