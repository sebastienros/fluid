using System.IO;
using System.Threading.Tasks;
using Fluid.Ast;
using Fluid.Values;
using System.Text.Encodings.Web;
using Xunit;

namespace Fluid.Tests;

public class TableRowStatementTests
{
    private static readonly FluidParser _parser = new FluidParser();

    [Fact]
    public async Task ShouldRenderBasicTableRow()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new MemberExpression(new IdentifierSegment("items")),
            limit: null,
            offset: null,
            cols: null
        );

        var sw = new StringWriter();
        var context = new TemplateContext();
        context.SetValue("items", new[] { 1, 2, 3 });
        await e.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td><td class=\"col3\">3</td></tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderWithCols()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new MemberExpression(new IdentifierSegment("items")),
            limit: null,
            offset: null,
            cols: new LiteralExpression(NumberValue.Create(2))
        );

        var sw = new StringWriter();
        var context = new TemplateContext();
        context.SetValue("items", new[] { 1, 2, 3, 4 });
        await e.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderWithLimit()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new MemberExpression(new IdentifierSegment("items")),
            limit: new LiteralExpression(NumberValue.Create(2)),
            offset: null,
            cols: null
        );

        var sw = new StringWriter();
        var context = new TemplateContext();
        context.SetValue("items", new[] { 1, 2, 3, 4 });
        await e.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderWithOffset()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new MemberExpression(new IdentifierSegment("items")),
            limit: null,
            offset: new LiteralExpression(NumberValue.Create(2)),
            cols: null
        );

        var sw = new StringWriter();
        var context = new TemplateContext();
        context.SetValue("items", new[] { 1, 2, 3, 4 });
        await e.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderWithRange()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new RangeExpression(
                new LiteralExpression(NumberValue.Create(1)),
                new LiteralExpression(NumberValue.Create(4))
            ),
            limit: null,
            offset: null,
            cols: new LiteralExpression(NumberValue.Create(2))
        );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldProvideTableRowLoopVariables()
    {
        _parser.TryParse("{% tablerow i in (1..2) %}col:{{ tablerowloop.col }} col0:{{ tablerowloop.col0 }} row:{{ tablerowloop.row }} first:{{ tablerowloop.first }} last:{{ tablerowloop.last }} index:{{ tablerowloop.index }} index0:{{ tablerowloop.index0 }} rindex:{{ tablerowloop.rindex }} rindex0:{{ tablerowloop.rindex0 }} length:{{ tablerowloop.length }} col_first:{{ tablerowloop.col_first }} col_last:{{ tablerowloop.col_last }}{% endtablerow %}", out var template, out var error);

        var result = await template.RenderAsync();

        Assert.Contains("col:1", result);
        Assert.Contains("col0:0", result);
        Assert.Contains("row:1", result);
        Assert.Contains("first:true", result);
        Assert.Contains("length:2", result);
        Assert.Contains("col_first:true", result);
    }

    [Fact]
    public async Task ShouldHandleEmptyCollection()
    {
        var e = new TableRowStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new MemberExpression(new IdentifierSegment("items")),
            limit: null,
            offset: null,
            cols: null
        );

        var sw = new StringWriter();
        var context = new TemplateContext();
        context.SetValue("items", System.Array.Empty<int>());
        await e.WriteToAsync(sw, HtmlEncoder.Default, context);

        // Like Liquid, an empty collection still renders the first row.
        Assert.Equal("<tr class=\"row1\">\n</tr>\n", sw.ToString());
    }

    [Fact]
    public async Task ShouldHandleBreak()
    {
        _parser.TryParse("{% tablerow i in (1..5) cols:2 %}{{ i }}{% if i == 2 %}{% break %}{% endif %}{% endtablerow %}", out var template, out var error);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowTag()
    {
        _parser.TryParse("{% tablerow item in collection %}{{ item }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var context = new TemplateContext();
        context.SetValue("collection", new[] { "a", "b", "c" });
        var result = await template.RenderAsync(context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">a</td><td class=\"col2\">b</td><td class=\"col3\">c</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowWithColsParameter()
    {
        _parser.TryParse("{% tablerow item in collection cols:2 %}{{ item }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var context = new TemplateContext();
        context.SetValue("collection", new[] { "a", "b", "c", "d" });
        var result = await template.RenderAsync(context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">a</td><td class=\"col2\">b</td></tr>\n<tr class=\"row2\"><td class=\"col1\">c</td><td class=\"col2\">d</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowWithLimitParameter()
    {
        _parser.TryParse("{% tablerow item in collection limit:2 %}{{ item }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var context = new TemplateContext();
        context.SetValue("collection", new[] { "a", "b", "c", "d" });
        var result = await template.RenderAsync(context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">a</td><td class=\"col2\">b</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowWithOffsetParameter()
    {
        _parser.TryParse("{% tablerow item in collection offset:2 %}{{ item }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var context = new TemplateContext();
        context.SetValue("collection", new[] { "a", "b", "c", "d" });
        var result = await template.RenderAsync(context);

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">c</td><td class=\"col2\">d</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowWithRange()
    {
        _parser.TryParse("{% tablerow i in (1..4) cols:2 %}{{ i }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldParseTableRowWithAllParameters()
    {
        _parser.TryParse("{% tablerow i in (1..10) cols:2 limit:4 offset:2 %}{{ i }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n<tr class=\"row2\"><td class=\"col1\">5</td><td class=\"col2\">6</td></tr>\n", result);
    }

    [Fact]
    public async Task ColsShouldTruncateFloatToInt()
    {
        _parser.TryParse("{% tablerow i in (1..4) cols:2.6 %}{{ i }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var result = await template.RenderAsync();

        // 2.6 truncates to 2
        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n", result);
    }

    [Fact]
    public async Task ShouldHandleOddNumberOfItemsWithCols()
    {
        _parser.TryParse("{% tablerow i in (1..5) cols:2 %}{{ i }}{% endtablerow %}", out var template, out var error);

        Assert.Null(error);
        Assert.NotNull(template);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td><td class=\"col2\">4</td></tr>\n<tr class=\"row3\"><td class=\"col1\">5</td></tr>\n", result);
    }

    [Fact]
    public async Task TableRowLoopColLastShouldBeCorrect()
    {
        _parser.TryParse("{% tablerow i in (1..4) cols:2 %}{{ tablerowloop.col_last }}{% endtablerow %}", out var template, out var error);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">false</td><td class=\"col2\">true</td></tr>\n<tr class=\"row2\"><td class=\"col1\">false</td><td class=\"col2\">true</td></tr>\n", result);
    }

    [Fact]
    public async Task TableRowLoopColFirstShouldBeCorrect()
    {
        _parser.TryParse("{% tablerow i in (1..4) cols:2 %}{{ tablerowloop.col_first }}{% endtablerow %}", out var template, out var error);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">true</td><td class=\"col2\">false</td></tr>\n<tr class=\"row2\"><td class=\"col1\">true</td><td class=\"col2\">false</td></tr>\n", result);
    }

    [Fact]
    public async Task TableRowLoopRowShouldIncrement()
    {
        _parser.TryParse("{% tablerow i in (1..4) cols:2 %}{{ tablerowloop.row }}{% endtablerow %}", out var template, out var error);

        var result = await template.RenderAsync();

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">1</td></tr>\n<tr class=\"row2\"><td class=\"col1\">2</td><td class=\"col2\">2</td></tr>\n", result);
    }

    [Theory]
    // Like Liquid, nil is 0: no offset, no item, or no column limit.
    [InlineData("{% tablerow x in (1..3) cols: missing %}{{ x }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td><td class=\"col3\">3</td></tr>\n")]
    [InlineData("{% tablerow x in (1..3) offset: missing %}{{ x }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td><td class=\"col3\">3</td></tr>\n")]
    [InlineData("{% tablerow x in (1..3) offset: missing limit: 1 cols: missing %}{{ x }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">1</td></tr>\n")]
    public async Task NilArgumentsAreZero(string source, string expected)
    {
        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext()));
    }

    [Theory]
    // Like Liquid, string attributes are read like Ruby's to_i: their leading digits, or 0.
    [InlineData("{% tablerow t in (1..3) cols: '2abc' %}{{ t }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n<tr class=\"row2\"><td class=\"col1\">3</td></tr>\n")]
    [InlineData("{% tablerow t in (1..3) limit: 'x' %}{{ t }}{% endtablerow %}", "<tr class=\"row1\">\n</tr>\n")]
    [InlineData("{% tablerow t in (1..3) offset: 'x' limit: ' 1_0' %}{{ t }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td><td class=\"col3\">3</td></tr>\n")]
    [InlineData("{% tablerow t in (1..3) offset: '+2' cols: '2.9' %}{{ t }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">3</td></tr>\n")]
    [InlineData("{% tablerow t in (1..3) limit: '-1' %}{{ t }}{% endtablerow %}|{% tablerow t in (1..2) limit: '99999999999999' %}{{ t }}{% endtablerow %}", "<tr class=\"row1\">\n</tr>\n|<tr class=\"row1\">\n<td class=\"col1\">1</td><td class=\"col2\">2</td></tr>\n")]
    public async Task StringArgumentsAreReadLikeToI(string source, string expected)
    {
        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext()));
    }

    [Theory]
    // Like Liquid, a string is a single item, whatever the limit and offset.
    [InlineData("{% tablerow i in \"c\" limit: 0 %}[{{ i }}]{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">[c]</td></tr>\n")]
    [InlineData("{% tablerow i in \"c\" offset: 3 cols: 1 %}[{{ i }}]{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">[c]</td></tr>\n")]
    [InlineData("{% tablerow i in \"c\" limit: -1 offset: -3 %}[{{ i }}{{ tablerowloop.length }}]{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">[c1]</td></tr>\n")]
    [InlineData("{% tablerow i in \"\" limit: 1 %}[{{ i }}]{% endtablerow %}", "<tr class=\"row1\">\n</tr>\n")]
    public async Task StringsIgnoreLimitAndOffset(string source, string expected)
    {
        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext()));
    }

    [Fact]
    public async Task OtherArgumentsAreTemplateErrors()
    {
        var template = _parser.Parse("{% tablerow t in (1..3) cols: true %}{{ t }}{% endtablerow %}");

        await Assert.ThrowsAsync<LiquidException>(() => template.RenderAsync(new TemplateContext()).AsTask());
    }

    [Theory]
    // Like Liquid, nil, false, blank and empty are literals: nil and false render nothing, blank and empty are ''.
    [InlineData("{% assign nil = 'ab' %}[{% tablerow t in nil %}{{ t }}{% endtablerow %}]", "[]")]
    [InlineData("[{% tablerow t in false %}{{ t }}{% endtablerow %}]", "[]")]
    [InlineData("[{% tablerow t in blank %}{{ t }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow t in 'ab' %}{{ t }}{% endtablerow %}]", "[<tr class=\"row1\">\n<td class=\"col1\">ab</td></tr>\n]")]
    public async Task CollectionLiterals(string source, string expected)
    {
        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext()));
    }

    [Fact]
    public async Task LoopPropertiesCanBeIndexed()
    {
        var template = _parser.Parse("{% tablerow t in (1..2) %}{{ tablerowloop['col'] }}{% assign k = 'col_last' %}{{ tablerowloop[k] }}{% endtablerow %}");

        Assert.Equal("<tr class=\"row1\">\n<td class=\"col1\">1false</td><td class=\"col2\">2true</td></tr>\n", await template.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public async Task TablerowloopIsTruthy()
    {
        var template = _parser.Parse("{% if tablerowloop %}in{% else %}out{% endif %}{% tablerow t in (1..2) %}{% if tablerowloop %}in{% else %}out{% endif %}{% endtablerow %}");

        Assert.Equal("out<tr class=\"row1\">\n<td class=\"col1\">in</td><td class=\"col2\">in</td></tr>\n", await template.RenderAsync(new TemplateContext()));
    }

    [Theory]
    // Like Liquid, a collection without items renders an empty row, and nil renders nothing.
    [InlineData("[{% tablerow i in empty %}{{ i }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow i in empty_string %}{{ i }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow i in (5..3) %}{{ i }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow i in (1..3) limit: 0 %}{{ i }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow i in (1..3) offset: 5 cols: 2 %}{{ i }}{% endtablerow %}]", "[<tr class=\"row1\">\n</tr>\n]")]
    [InlineData("[{% tablerow i in missing %}{{ i }}{% endtablerow %}]", "[]")]
    public async Task EmptyCollectionsRenderAnEmptyRow(string source, string expected)
    {
        var context = new TemplateContext();
        context.SetValue("empty", System.Array.Empty<int>());
        context.SetValue("empty_string", "");

        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(context));
    }

    [Theory]
    // Like Liquid, with cols of zero or less no column is the last one, and all the items are in one row.
    [InlineData("{% tablerow i in (1..3) cols: 0 %}{{ tablerowloop.col_last }}{{ tablerowloop.col }}{{ tablerowloop.row }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">false11</td><td class=\"col2\">false21</td><td class=\"col3\">false31</td></tr>\n")]
    [InlineData("{% tablerow i in (1..2) cols: missing %}{{ tablerowloop.col_last }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">false</td><td class=\"col2\">false</td></tr>\n")]
    [InlineData("{% tablerow i in (1..2) %}{{ tablerowloop.col_last }}{% endtablerow %}", "<tr class=\"row1\">\n<td class=\"col1\">false</td><td class=\"col2\">true</td></tr>\n")]
    public async Task ColLastWithoutColumns(string source, string expected)
    {
        Assert.Equal(expected, await _parser.Parse(source).RenderAsync(new TemplateContext()));
    }
}
