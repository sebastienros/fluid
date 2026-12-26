using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Fluid.Ast;
using Fluid.Parser;
using Fluid.Tests.Mocks;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

/// <summary>
/// Verifies parse-time forloop usage analysis and sync/async execution paths in interpreted templates.
/// </summary>
public class ForLoopUsageInterpreterTests
{
    private static readonly FluidParser Parser = new(new FluidParserOptions { AllowFunctions = true, AllowLiquidTag = true, AllowParentheses = true });

    private sealed class Probe
    {
        public string Id { get; init; }
    }

    private static (TemplateOptions Options, Probe[] Probes) CreateProbeSetup(params (string Path, string Content)[] partials)
    {
        var fileProvider = new MockFileProvider();
        foreach (var (path, content) in partials)
        {
            fileProvider.Add(path + ".liquid", content);
        }

        var builder = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .AddFilter("loop_index", (input, arguments, context) => context.GetValue("forloop") is ForLoopValue loop ? NumberValue.Create(loop.Index) : NilValue.Instance)
            .AddFilter("async_echo", async (input, arguments, context) =>
            {
                await Task.Yield();
                return input;
            })
            .ConfigureMemberAccess(strategy =>
            {
                strategy.Register<Probe, string>("id", static (p, _) => p.Id);
                strategy.Register<Probe>("async_id", new Fluid.Accessors.AsyncDelegateAccessor<Probe, string>(static async (p, _, _) =>
                {
                    await Task.Yield();
                    return p.Id;
                }));
                // Checks whether the current loop created a forloop variable in its own scope.
                strategy.Register<Probe, string>("state", static (p, ctx) =>
                {
                    foreach (var name in ctx.LocalScope.Properties)
                    {
                        if (name == "forloop")
                        {
                            return "has";
                        }
                    }

                    return "none";
                });
            });

        return (builder.Build(), [new Probe { Id = "a" }, new Probe { Id = "b" }]);
    }

    private static async Task<string> RenderWithProbesAsync(string template, params (string Path, string Content)[] partials)
    {
        var (options, probes) = CreateProbeSetup(partials);
        var context = new TemplateContext(options);
        context.SetValue("probes", probes);
        context.SetValue("single", new[] { probes[0] });
        context.SetValue("other", "ok");

        var parsed = Parser.Parse(template);
        return await parsed.RenderAsync(context);
    }

    [Theory]
    // Simple loops that never read forloop skip allocating and setting ForLoopValue.
    [InlineData("{% for p in probes %}{{ p.state }}{% endfor %}", "nonenone")]
    [InlineData("{% for p in probes %}{{ p.state }}:{{ p.id | upcase }},{% endfor %}", "none:A,none:B,")]
    [InlineData("{% for p in probes %}{% doc %}forloop.index{% enddoc %}{{ p.state }}{% endfor %}", "nonenone")]
    // Reading forloop keeps ForLoopValue.
    [InlineData("{% for p in probes %}{{ p.state }}{{ forloop.index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{{ p.state }}{{ ForLoop.index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{{ p.state }}{{ forloop['index'] }}{% endfor %}", "has1has2")]
    // Nested loops are decided independently.
    [InlineData("{% for o in single %}{{ o.state }}[{% for i in probes %}{{ i.state }}{{ forloop.index }}{% endfor %}]{% endfor %}", "none[has1has2]")]
    [InlineData("{% for o in single %}{{ o.state }}[{% for i in probes %}{{ i.state }}{% endfor %}]{{ forloop.index }}{% endfor %}", "has[nonenone]1")]
    [InlineData("{% for o in single %}{{ o.state }}[{% for i in probes %}{{ i.state }}{{ parentloop.index }}{% endfor %}]{% endfor %}", "has[has1has1]")]
    [InlineData("{% for o in single %}{{ o.state }}[{% for i in probes %}{{ i.state }}{{ forloop.parentloop.index }}{% endfor %}]{% endfor %}", "has[has1has1]")]
    // Sibling loops are decided independently.
    [InlineData("{% for p in single %}{{ p.state }}{{ forloop.index }}{% endfor %}|{% for p in single %}{{ p.state }}{% endfor %}", "has1|none")]
    // An item named forloop hides the loop: parentloop is then the parent of that loop.
    [InlineData("{% for p in probes %}{% for forloop in single %}{% for i in (1..2) %}{{ parentloop.index }}{% endfor %}{% endfor %}{% endfor %}", "1122")]
    [InlineData("{% for p in probes %}{% for q in single %}{% tablerow forloop in single %}{% for i in (1..2) %}{{ parentloop.index }}{% endfor %}{% endtablerow %}{% endfor %}{% endfor %}", "<tr class=\"row1\">\n<td class=\"col1\">11</td></tr>\n<tr class=\"row1\">\n<td class=\"col1\">22</td></tr>\n")]
    // Self accesses.
    [InlineData("{% for p in probes %}{{ p.state }}{{ self.forloop.index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{{ p.state }}{{ self.self.forloop.index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{{ p.state }}{% assign s = self %}{{ s.forloop.index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{% assign k = 'forloop' %}{{ p.state }}{{ self[k].index }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in probes %}{{ p.state }}:{{ self.other }},{% endfor %}", "none:ok,none:ok,")]
    // Custom filter keeps forloop.
    [InlineData("{% for p in probes %}{{ p.state }}{{ p.id | loop_index }}{% endfor %}", "has1has2")]
    // Calls (before or after loop): the function isn't known until the template renders.
    [InlineData("{% macro m() %}x{% endmacro %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}", "hasxhasx")]
    [InlineData("{% macro n() %}{{ forloop.index }}{% endmacro %}{% macro m() %}x{% endmacro %}{% assign m = n %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}", "has1has2")]
    [InlineData("{% macro m() %}{{ forloop.index }}{% endmacro %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}", "has1has2")]
    [InlineData("{% for p in single %}{{ p.state }}{{ m() }}{% endfor %}{% macro m() %}{{ forloop.index }}{% endmacro %}", "has")]
    public async Task ParseTimeAnalysis_SkipsOrKeepsForLoopAccurately(string template, string expected)
    {
        var actual = await RenderWithProbesAsync(template);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ParseTimeAnalysis_IncludeKeepsEnclosingForLoop()
    {
        var actual = await RenderWithProbesAsync(
            "{% for p in probes %}{{ p.state }}:{% include 'uses' %}{% endfor %}",
            ("uses", "{{ forloop.index }}"));

        Assert.Equal("has:1has:2", actual);
    }

    [Fact]
    public async Task ParseTimeAnalysis_RenderIsolatesEnclosingLoopUnlessSelfPassed()
    {
        var isolated = await RenderWithProbesAsync(
            "{% for p in probes %}{{ p.state }}:{% render 'card', p: p %}{% endfor %}",
            ("card", "{{ p.id }}"));

        Assert.Equal("none:anone:b", isolated);

        var withSelf = await RenderWithProbesAsync(
            "{% for p in probes %}{{ p.state }}:{% render 'card', s: self %}{% endfor %}",
            ("card", "{{ s.forloop.index }}"));

        Assert.Equal("has:1has:2", withSelf);
    }

    [Fact]
    public async Task ParseTimeAnalysis_RenderForSkipsOrKeepsForLoopBasedOnPartial()
    {
        var skipped = await RenderWithProbesAsync(
            "{% render 'card' for probes %}",
            ("card", "{{ card.state }}:{{ card.id }},"));

        Assert.Equal("none:a,none:b,", skipped);

        var kept = await RenderWithProbesAsync(
            "{% render 'card' for probes %}",
            ("card", "{{ card.state }}:{{ forloop.index }},"));

        Assert.Equal("has:1,has:2,", kept);

        var keptBySelf = await RenderWithProbesAsync(
            "{% render 'card' for probes %}",
            ("card", "{{ card.state }}:{{ self.forloop.index }},"));

        Assert.Equal("has:1,has:2,", keptBySelf);
    }

    [Fact]
    public async Task ParseTimeAnalysis_FromImportKeepsForLoopEvenWhenShadowingLocalMacro()
    {
        var imported = await RenderWithProbesAsync(
            "{% from 'macros' import m %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}",
            ("macros", "{% macro m() %}{{ forloop.index }}{% endmacro %}"));

        Assert.Equal("has1has2", imported);

        var shadowed = await RenderWithProbesAsync(
            "{% macro m() %}local{% endmacro %}{% from 'macros' import m %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}",
            ("macros", "{% macro m() %}{{ forloop.index }}{% endmacro %}"));

        Assert.Equal("has1has2", shadowed);

        var wildcardShadowed = await RenderWithProbesAsync(
            "{% macro m() %}local{% endmacro %}{% from 'macros' %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}",
            ("macros", "{% macro m() %}{{ forloop.index }}{% endmacro %}"));

        Assert.Equal("has1has2", wildcardShadowed);
    }

    [Theory]
    // The self object can be kept in a variable before the loop starts, in this template or in another one.
    [InlineData("{% assign s = self %}{% for p in probes %}{{ s.forloop.index }}{% endfor %}")]
    [InlineData("{% assign s = self %}{% assign k = 'forloop' %}{% for p in probes %}{{ s[k].index }}{% endfor %}")]
    [InlineData("{% assign k = 'self' %}{% assign s = [k] %}{% for p in probes %}{{ s.forloop.index }}{% endfor %}")]
    [InlineData("{% assign s = self.self %}{% include 'reads' %}")]
    public async Task SelfInAVariableKeepsForLoop(string template)
    {
        Assert.Equal("12", await RenderWithProbesAsync(template, ("reads", "{% for p in probes %}{{ s.forloop.index }}{% endfor %}")));
    }

    [Theory]
    [InlineData("{% for i in (1..2) %}{{ i | upcase }}{% endfor %}")]
    [InlineData("{% render 'item' for (1..2) %}")]
    public async Task ReplacedBuiltInFilterKeepsForLoop(string template)
    {
        var options = new TemplateOptionsBuilder()
            .WithFileProvider(new MockFileProvider().Add("item.liquid", "{{ item | upcase }}"))
            .AddFilter("upcase", (input, arguments, context) => context.GetValue("forloop") is ForLoopValue loop ? NumberValue.Create(loop.Index * 10) : input)
            .Build();

        Assert.Equal("1020", await Parser.Parse(template).RenderAsync(new TemplateContext(options)));
    }

    [Fact]
    public async Task OptInFiltersAreBuiltIn()
    {
        var (options, probes) = CreateProbeSetup();
        var builtIn = options.ToBuilder().WithColorFilters().WithMoneyFilters().Build();
        var custom = options.ToBuilder().AddFilter("money", (input, arguments, context) => input).Build();
        var template = Parser.Parse("{% for p in probes %}{{ p.state }}{% endfor %}");

        Assert.Equal("nonenone", await template.RenderAsync(new TemplateContext(builtIn).SetValue("probes", probes)));
        Assert.Equal("hashas", await template.RenderAsync(new TemplateContext(custom).SetValue("probes", probes)));
    }

    [Fact]
    public async Task ParseTimeAnalysis_IncludeCanRedefineAMacro()
    {
        var actual = await RenderWithProbesAsync(
            "{% macro m() %}local{% endmacro %}{% include 'macros' %}{% for p in probes %}{{ p.state }}{{ m() }}{% endfor %}",
            ("macros", "{% macro m() %}{{ forloop.index }}{% endmacro %}"));

        Assert.Equal("has1has2", actual);
    }

    [Fact]
    public void ParseTimeAnalysis_DoesNotFollowMacrosCallingMacros()
    {
        // Each macro calls the previous one twice: following the calls would visit the first one 2^60 times.
        var source = new StringBuilder("{% macro m0() %}x{% endmacro %}");
        for (var i = 1; i <= 60; i++)
        {
            source.Append($"{{% macro m{i}() %}}{{{{ m{i - 1}() }}}}{{{{ m{i - 1}() }}}}{{% endmacro %}}");
        }

        source.Append("{% for i in (1..2) %}{{ m60() }}{% endfor %}");

        Assert.True(Parser.TryParse(source.ToString(), out _, out var error), error);
    }

    [Fact]
    public async Task ParseTimeAnalysis_KeepsForLoopAroundWhatIsNestedTooDeeplyToFollow()
    {
        var parser = new FluidParser(new FluidParserOptions { MaxRecursionDepth = 0 });
        var deep = "{% if false %}{{ 'x'" + string.Concat(Enumerable.Repeat(" | downcase", 20_000)) + " }}{% endif %}";
        var source = "{% for p in probes %}{{ p.state }}" + deep + "{% endfor %}|{% for p in probes %}{{ p.state }}{% endfor %}";

        IFluidTemplate template = null;
        var thread = new Thread(() => template = parser.Parse(source), 1024 * 1024);
        thread.Start();
        thread.Join();

        var (options, probes) = CreateProbeSetup();
        var context = new TemplateContext(options);
        context.SetValue("probes", probes);

        // The other loop is still analyzed.
        Assert.Equal("hashas|nonenone", await template.RenderAsync(context));
    }

    [Theory]
    // The else branch of a loop flows its completion to the outer loop, whether or not it is suspended before.
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{% break %}{% endfor %}x{% endfor %}", "1")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{% continue %}{% endfor %}x{% endfor %}", "123")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{{ '-' | async_echo }}{% break %}{% endfor %}x{% endfor %}", "1-")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{{ '-' | async_echo }}{% continue %}{% endfor %}x{% endfor %}", "1-2-3-")]
    public async Task ForStatement_ElseFlowsItsCompletion(string template, string expected)
    {
        Assert.Equal(expected, await RenderWithProbesAsync(template));
    }

    [Fact]
    public async Task ParseTimeAnalysis_CustomTagsAndCallbacksKeepForLoop()
    {
        var customParser = new FluidParser();
        customParser.RegisterEmptyTag("show_index", (output, encoder, context) =>
        {
            if (context.GetValue("forloop") is ForLoopValue loop)
            {
                output.Write(loop.Index.ToString());
            }
            return Statement.NormalCompletion;
        });
        customParser.RegisterEmptyBlock("wrap", async (statements, output, encoder, context) =>
        {
            if (context.GetValue("forloop") is ForLoopValue loop)
            {
                output.Write($"[{loop.Index}:");
            }
            var completion = await statements.RenderStatementsAsync(output, encoder, context);
            output.Write("]");
            return completion;
        });

        var t1 = customParser.Parse("{% for i in (1..3) %}{% show_index %}{% endfor %}");
        Assert.Equal("123", await t1.RenderAsync(new TemplateContext()));

        var t2 = customParser.Parse("{% for i in (1..3) %}{% wrap %}{{ i }}{% endwrap %}{% endfor %}");
        Assert.Equal("[1:1][2:2][3:3]", await t2.RenderAsync(new TemplateContext()));

        // CallbackStatement inside a FluidTemplate must also keep forloop.
        var callbackLoop = new ForStatement(
            [
                new CallbackStatement((output, _, context) =>
                {
                    if (context.GetValue("forloop") is ForLoopValue loop)
                    {
                        output.Write(loop.Index.ToString());
                    }
                    return Statement.NormalCompletion;
                })
            ],
            "i",
            new RangeExpression(new LiteralExpression(NumberValue.Create(1)), new LiteralExpression(NumberValue.Create(3))),
            limit: null,
            offset: null,
            reversed: false);

        var t3 = new FluidTemplate(callbackLoop);
        Assert.Equal("123", await t3.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public async Task ParseTimeAnalysis_CompositeTemplateHandlesMacroShadowing()
    {
        var defineShadow = Parser.Parse("{% macro m() %}{{ forloop.index }}{% endmacro %}");
        var useMacro = Parser.Parse("{% for i in (1..3) %}{{ m() }}{% endfor %}{% macro m() %}x{% endmacro %}");
        var composite = new CompositeFluidTemplate(defineShadow, useMacro);

        Assert.Equal("123", await composite.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public async Task ParseTimeAnalysis_AstRewriterReanalyzesRewrittenTemplate()
    {
        var original = Parser.Parse("{% for p in probes %}{{ p.state }}{{ p.id }}{% endfor %}");
        var (options, probes) = CreateProbeSetup();

        var ctx1 = new TemplateContext(options);
        ctx1.SetValue("probes", probes);
        Assert.Equal("noneanoneb", await original.RenderAsync(ctx1));

        // Rewrite p.id -> forloop.index
        var rewriter = new ReplaceIdWithForLoopIndexRewriter();
        var rewritten = rewriter.VisitTemplate(original);

        var ctx2 = new TemplateContext(options);
        ctx2.SetValue("probes", probes);
        Assert.Equal("has1has2", await rewritten.RenderAsync(ctx2));
    }

    private sealed class ReplaceIdWithForLoopIndexRewriter : AstRewriter
    {
        protected override Expression VisitMemberExpression(MemberExpression memberExpression)
        {
            if (memberExpression.Segments.Count == 2 &&
                memberExpression.Segments[0] is IdentifierSegment { Identifier: "p" } &&
                memberExpression.Segments[1] is IdentifierSegment { Identifier: "id" })
            {
                return new MemberExpression([new IdentifierSegment("forloop"), new IdentifierSegment("index")]);
            }

            return base.VisitMemberExpression(memberExpression);
        }
    }

    [Fact]
    public async Task ForStatement_AsyncSuspensionPathsWorkWithAndWithoutForLoop()
    {
        var (options, probes) = CreateProbeSetup();

        // Async member accessor inside OutputStatement (AwaitedLoopOutput) without forloop
        var t0 = Parser.Parse("{% for p in probes %}{{ p.state }}:{{ p.async_id }},{% endfor %}");
        var ctx0 = new TemplateContext(options);
        ctx0.SetValue("probes", probes);
        Assert.Equal("none:a,none:b,", await t0.RenderAsync(ctx0));

        // Async custom filter inside OutputStatement (keeps forloop)
        var t1 = Parser.Parse("{% for p in probes %}{{ p.state }}:{{ p.id | async_echo }},{% endfor %}");
        var ctx1 = new TemplateContext(options);
        ctx1.SetValue("probes", probes);
        Assert.Equal("has:a,has:b,", await t1.RenderAsync(ctx1));

        // Async filter inside OutputStatement with explicit forloop
        var t2 = Parser.Parse("{% for p in probes %}{{ p.state }}{{ forloop.index }}:{{ p.id | async_echo }},{% endfor %}");
        var ctx2 = new TemplateContext(options);
        ctx2.SetValue("probes", probes);
        Assert.Equal("has1:a,has2:b,", await t2.RenderAsync(ctx2));

        // Async output followed by break and continue
        var t3 = Parser.Parse("{% for i in (1..4) %}{{ i | async_echo }}{% if i == 2 %}{% continue %}{% endif %}{% if i == 3 %}{% break %}{% endif %}-{% endfor %}");
        var ctx3 = new TemplateContext(options);
        Assert.Equal("1-23", await t3.RenderAsync(ctx3));

        // Async else branch
        var tElse = Parser.Parse("{% for i in empty %}{{ i }}{% else %}{{ 'empty' | async_echo }}{% endfor %}");
        var ctxElse = new TemplateContext(options);
        ctxElse.SetValue("empty", Array.Empty<int>());
        Assert.Equal("empty", await tElse.RenderAsync(ctxElse));

        // Async range bounds, offset, limit, and else
        var t4 = Parser.Parse("{% assign from = 1 %}{% assign to = 5 %}{% for i in (from..to) limit: 2 offset: 1 %}{{ i | async_echo }}{% endfor %}");
        var ctx4 = new TemplateContext(options);
        Assert.Equal("23", await t4.RenderAsync(ctx4));

        // Async enumerable FluidValue (exercises WriteToAsyncAwaitedArray)
        var t5 = Parser.Parse("{% for x in items %}{{ x }},{% endfor %}");
        var ctx5 = new TemplateContext(options);
        ctx5.SetValue("items", new AsyncItemsFluidValue(10, 20));
        Assert.Equal("10,20,", await t5.RenderAsync(ctx5));

        // Async range bounds, offset, and limit expressions (exercises WriteToAsyncAwaitedFrom/To/Offset/Limit)
        var asyncRangeLoop = new ForStatement(
            [new OutputStatement(new MemberExpression(new IdentifierSegment("i")))],
            "i",
            new RangeExpression(new AsyncLiteralExpression(NumberValue.Create(1)), new AsyncLiteralExpression(NumberValue.Create(5))),
            limit: new AsyncLiteralExpression(NumberValue.Create(2)),
            offset: new AsyncLiteralExpression(NumberValue.Create(1)),
            reversed: false);
        Assert.Equal("23", await new FluidTemplate(asyncRangeLoop).RenderAsync(new TemplateContext(options)));

        // Async statement throwing inside loop properly restores scope
        var throwingLoop = new ForStatement(
            [new AsyncThrowingStatement()],
            "i",
            new RangeExpression(new LiteralExpression(NumberValue.Create(1)), new LiteralExpression(NumberValue.Create(2))),
            limit: null,
            offset: null,
            reversed: false);

        var ctx6 = new TemplateContext(options);
        var scopeBefore = ctx6.LocalScope;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await new FluidTemplate(throwingLoop).RenderAsync(ctx6);
        });
        Assert.Same(scopeBefore, ctx6.LocalScope);
    }

    private sealed class AsyncItemsFluidValue : FluidValue
    {
        private readonly int[] _items;

        public AsyncItemsFluidValue(params int[] items) => _items = items;

        public override FluidValues Type => FluidValues.Array;
        public override bool Equals(FluidValue other) => ReferenceEquals(this, other);
        public override bool ToBooleanValue(TemplateContext context) => true;
        public override decimal ToNumberValue(TemplateContext context) => _items.Length;
        public override object ToObjectValue(TemplateContext context) => _items;
        public override string ToStringValue(TemplateContext context) => string.Empty;
        public override ValueTask WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context) => default;

        public override async IAsyncEnumerable<FluidValue> EnumerateAsync(TemplateContext context)
        {
            foreach (var item in _items)
            {
                await Task.Yield();
                yield return NumberValue.Create(item);
            }
        }
    }

    private sealed class AsyncLiteralExpression : Expression
    {
        private readonly FluidValue _value;

        public AsyncLiteralExpression(FluidValue value) => _value = value;

        public override async ValueTask<FluidValue> EvaluateAsync(TemplateContext context)
        {
            await Task.Yield();
            return _value;
        }
    }

    private sealed class AsyncThrowingStatement : Statement
    {
        public override async ValueTask<Completion> WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
        {
            await Task.Yield();
            throw new InvalidOperationException("boom");
        }
    }
}
