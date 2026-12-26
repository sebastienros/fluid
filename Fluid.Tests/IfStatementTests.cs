using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Fluid.Ast;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

public class IfStatementTests
{
    private static List<Statement> TEXT(string text)
    {
        return new List<Statement> { new TextSpanStatement(text) };
    }

    private static Expression BooleanExpression(bool value, bool async)
    {
        var boolean = BooleanValue.Create(value);
        return async ? new AwaitedExpression(boolean) : new LiteralExpression(boolean);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfCanProcessWhenTrue(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(true, async),
            new List<Statement> { new TextSpanStatement("x") }
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("x", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfDoesntProcessWhenFalse(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            new List<Statement> { new TextSpanStatement("x") }
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfDoesntProcessElseWhenTrue(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(true, async),
            new List<Statement> {
                new TextSpanStatement("x")
            },
            new ElseStatement(new List<Statement> {
                    new TextSpanStatement("y")
                }));

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("x", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessElseWhenFalse(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            new List<Statement> {
                new TextSpanStatement("x")
            },
            new ElseStatement(new List<Statement> {
                    new TextSpanStatement("y")
                })
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("y", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessElseWhenNoOther(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            TEXT("a"),
            new ElseStatement(TEXT("b")),
            new List<ElseIfStatement> { new ElseIfStatement(BooleanExpression(false, async), TEXT("c")) }
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("b", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessElseIf(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            TEXT("a"),
            new ElseStatement(TEXT("b")),
            new List<ElseIfStatement> { new ElseIfStatement(BooleanExpression(true, async), TEXT("c")) }
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("c", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessMultipleElseIf(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            TEXT("a"),
            new ElseStatement(TEXT("b")),
            new List<ElseIfStatement> {
                new ElseIfStatement(BooleanExpression(false, async), TEXT("c")),
                new ElseIfStatement(BooleanExpression(true, async), TEXT("d"))}
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("d", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessFirstElseIf(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async),
            TEXT("a"),
            new ElseStatement(TEXT("b")),
            new List<ElseIfStatement> {
                new ElseIfStatement(BooleanExpression(true, async), TEXT("c")),
                new ElseIfStatement(BooleanExpression(true, async), TEXT("d"))}
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("c", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessNoMatchElseIf(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async: false),
            TEXT("a"),
            null,
            new List<ElseIfStatement> {
                new ElseIfStatement(BooleanExpression(false, async), TEXT("c")),
                new ElseIfStatement(BooleanExpression(false, async), TEXT("d"))}
            );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("", sw.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IfProcessAwaitedAndElse(bool async)
    {
        var e = new IfStatement(
            BooleanExpression(false, async: false),
            TEXT("a"),
            new ElseStatement(TEXT("c")),
            new List<ElseIfStatement>
            {
                new ElseIfStatement(BooleanExpression(false, async), TEXT("b"))
            }
        );

        var sw = new StringWriter();
        await e.WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("c", sw.ToString());
    }

    [Fact]
    public async Task AsyncConditionStripsTheWhitespaceOfABlankBlock()
    {
        var template = new FluidParser().Parse("[{% if m.yes %} {% assign x = 1 %} {% assign y = m.yes %} {% endif %}{{ x }}{{ y }}]");

        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register<object, bool>("yes", async (obj, name) => { await Task.Delay(1); return true; }))
            .Build();

        Assert.Equal("[1true]", await template.RenderAsync(new TemplateContext(options).SetValue("m", new object())));
    }

    // The expected results are the ones of the Liquid gem. `m.yes` and `m.no` complete asynchronously, `yes` and `no` don't.
    [Theory]
    [InlineData("{% if m.yes %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% if yes %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% if m.no %} {% else %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% if no %} {% else %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% if m.no %} {% elsif m.yes %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% if no %} {% elsif yes %} {% assign y = m.yes %} {% assign z = 1 %} {% endif %}", "[true]")]
    [InlineData("{% unless m.no %} {% assign y = m.yes %} {% assign z = 1 %} {% endunless %}", "[true]")]
    [InlineData("{% unless yes %} {% else %} {% assign y = m.yes %} {% assign z = 1 %} {% endunless %}", "[true]")]
    [InlineData("{% unless yes %} {% elsif yes %} {% assign y = m.yes %} {% assign z = 1 %} {% endunless %}", "[true]")]
    [InlineData("{% for i in (1..2) %} {% assign y = m.yes %} {% assign z = 1 %} {% endfor %}", "[true]")]
    [InlineData("{% for i in empty %} {% else %} {% assign y = m.yes %} {% assign z = 1 %} {% endfor %}", "[true]")]
    [InlineData("{% case m.yes %}{% when true %} {% assign y = m.yes %} {% assign z = 1 %} {% endcase %}", "[true]")]
    [InlineData("{% case m.no %}{% when true %} {% else %} {% assign y = m.yes %} {% assign z = 1 %} {% endcase %}", "[true]")]
    // Another branch is not blank, so the whitespace is kept
    [InlineData("{% if m.yes %} {% assign y = m.yes %} {% else %} x {% endif %}", "[  true]")]
    [InlineData("{% if no %} x {% else %} {% assign y = m.yes %} {% endif %}", "[  true]")]
    [InlineData("{% if no %} x {% elsif yes %} {% assign y = m.yes %} {% endif %}", "[  true]")]
    public async Task AsyncBlankBlockStripsItsWhitespace(string block, string expected)
    {
        var template = new FluidParser().Parse($"[{block}{{{{ y }}}}]");

        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy =>
            {
                strategy.Register<object, bool>("yes", async (obj, name) => { await Task.Delay(1); return true; });
                strategy.Register<object, bool>("no", async (obj, name) => { await Task.Delay(1); return false; });
            })
            .Build();

        var context = new TemplateContext(options).SetValue("m", new object()).SetValue("yes", true).SetValue("no", false);

        Assert.Equal(expected, await template.RenderAsync(context));
    }

    [Fact]
    public async Task IfExecutesAssignInElseBranchWhenWhitespaceOrCommentOnly()
    {
        var e = new IfStatement(
            BooleanExpression(false, async: false),
            TEXT("a"),
            new ElseStatement(new List<Statement>
            {
                new AssignStatement("x", new LiteralExpression(StringValue.Create("value")))
            })
        );

        var context = new TemplateContext();

        await e.WriteToAsync(new StringWriter(), HtmlEncoder.Default, context);

        Assert.Equal("value", context.GetValue("x").ToStringValue(context));
    }

    [Fact]
    public async Task IfExecutesAssignInElseIfBranchWhenWhitespaceOrCommentOnly()
    {
        var e = new IfStatement(
            BooleanExpression(false, async: false),
            TEXT("a"),
            null,
            new List<ElseIfStatement>
            {
                new ElseIfStatement(BooleanExpression(true, async: false), new List<Statement>
                {
                    new AssignStatement("x", new LiteralExpression(StringValue.Create("value")))
                })
            }
        );

        var context = new TemplateContext();

        await e.WriteToAsync(new StringWriter(), HtmlEncoder.Default, context);

        Assert.Equal("value", context.GetValue("x").ToStringValue(context));
    }

    [Theory]
    [InlineData("break", "1")]
    [InlineData("continue", "123")]
    public async Task AsyncConditionFlowsTheCompletionOfElse(string tag, string expected)
    {
        var template = new FluidParser().Parse($"{{% for i in (1..3) %}}{{{{ i }}}}{{% if m.no %}}{{% else %}}{{% {tag} %}}{{% endif %}}x{{% endfor %}}");

        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register<object, bool>("no", async (obj, name) => { await Task.Delay(1); return false; }))
            .Build();

        Assert.Equal(expected, await template.RenderAsync(new TemplateContext(options).SetValue("m", new object())));
    }

    // The branch itself is asynchronous: it is suspended before it reaches the break or continue.
    [Theory]
    [InlineData("{% if false %}{% else %}{{ m.no }}{% break %}{% endif %}", "1false")]
    [InlineData("{% if false %}{% else %}{{ m.no }}{% continue %}{% endif %}", "1false2false")]
    [InlineData("{% unless true %}{% else %}{{ m.no }}{% break %}{% endunless %}", "1false")]
    [InlineData("{% unless true %}{% else %}{{ m.no }}{% continue %}{% endunless %}", "1false2false")]
    [InlineData("{% for j in empty %}{% else %}{{ m.no }}{% break %}{% endfor %}", "1false")]
    [InlineData("{% for j in empty %}{% else %}{{ m.no }}{% continue %}{% endfor %}", "1false2false")]
    public async Task AsyncElseFlowsItsCompletion(string block, string expected)
    {
        var template = new FluidParser().Parse($"{{% for i in (1..2) %}}{{{{ i }}}}{block}x{{% endfor %}}");

        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register<object, bool>("no", async (obj, name) => { await Task.Delay(1); return false; }))
            .Build();

        Assert.Equal(expected, await template.RenderAsync(new TemplateContext(options).SetValue("m", new object())));
    }
}

sealed class AwaitedExpression : Expression
{
    private readonly FluidValue _result;

    public AwaitedExpression(FluidValue result)
    {
        _result = result;
    }

    protected override Expression Accept(AstVisitor visitor) => this;

    public override async ValueTask<FluidValue> EvaluateAsync(TemplateContext context)
    {
        await Task.Delay(10);
        return _result;
    }
}
