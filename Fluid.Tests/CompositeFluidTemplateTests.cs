using System;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Fluid.Ast;
using Fluid.Parser;
using Fluid.Tests.Mocks;
using Fluid.Tests.Visitors;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

public class CompositeFluidTemplateTests
{
    private static readonly FluidParser Parser = CreateParser();

    private static FluidParser CreateParser()
    {
        var parser = new FluidParser();

        // These tags never complete synchronously, so that the statements after them run in the awaited continuation.
        parser.RegisterEmptyTag("suspend", static async (output, encoder, context) =>
        {
            await Task.Yield();
            return Completion.Normal;
        });

        parser.RegisterEmptyTag("suspend_break", static async (output, encoder, context) =>
        {
            await Task.Yield();
            return Completion.Break;
        });

        return parser;
    }

    private static CompositeFluidTemplate Compose(params string[] sources)
    {
        return new CompositeFluidTemplate(sources.Select(source => Parser.Parse(source)).ToArray());
    }

    [Theory]
    [InlineData("a{% break %}b", "a")]
    [InlineData("a{% continue %}b", "a")]
    [InlineData("{% if true %}a{% break %}{% endif %}b", "a")]
    [InlineData("{% if true %}a{% continue %}{% endif %}b", "a")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% break %}{% endfor %}b", "1b")]
    [InlineData("{% suspend %}a{% break %}b", "a")]
    [InlineData("a{% suspend %}b{% continue %}c", "ab")]
    [InlineData("a{% suspend_break %}b", "a")]
    [InlineData("a{% if true %}{% suspend %}b{% break %}{% endif %}c", "ab")]
    [InlineData("a{% break %}{% suspend %}b", "a")]
    [InlineData("a{% suspend %}b", "ab")]
    public async Task InterruptShouldEndASingleTemplateLikeFluidTemplate(string source, string expected)
    {
        var template = Parser.Parse(source);

        Assert.Equal(expected, await template.RenderAsync(new TemplateContext()));
        Assert.Equal(expected, await new CompositeFluidTemplate(template).RenderAsync(new TemplateContext()));
    }

    [Theory]
    [InlineData("a{% break %}b", "c", "d", "acd")]
    [InlineData("a{% continue %}b", "c", "d", "acd")]
    [InlineData("a", "b{% break %}c", "d", "abd")]
    [InlineData("a", "b", "c{% break %}d", "abc")]
    [InlineData("a{% break %}b", "c{% continue %}d", "e{% break %}f", "ace")]
    // The interrupt is the last, or the only, statement of its template.
    [InlineData("a{% break %}", "b{% if true %}{% break %}{% endif %}", "c", "abc")]
    [InlineData("{% break %}", "{% continue %}", "a", "a")]
    // A template without statements doesn't move the end of the others.
    [InlineData("", "a{% break %}b", "c", "ac")]
    [InlineData("a{% break %}b", "", "c", "ac")]
    // The interrupt comes from the statement that suspends.
    [InlineData("a{% suspend_break %}b", "c", "d", "acd")]
    [InlineData("a{% suspend_break %}", "b", "c", "abc")]
    [InlineData("a", "b", "c{% suspend_break %}d", "abc")]
    // The interrupt comes from a statement after the one that suspends, in the same template or another one.
    [InlineData("{% suspend %}a{% break %}b", "c", "d", "acd")]
    [InlineData("a{% suspend %}", "b{% break %}c", "d{% continue %}e", "abd")]
    [InlineData("a{% suspend %}b", "c{% suspend_break %}d", "e", "abce")]
    // The interrupt comes before the statement that suspends.
    [InlineData("a{% break %}{% suspend %}b", "c{% suspend %}d{% break %}e", "f", "acdf")]
    public async Task InterruptShouldOnlyEndTheTemplateItIsIn(string first, string second, string third, string expected)
    {
        Assert.Equal(expected, await Compose(first, second, third).RenderAsync(new TemplateContext()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{% suspend %}")]
    public async Task InterruptShouldOnlyEndTheTemplateItIsInWhenCompositesAreNested(string prefix)
    {
        var nested = Compose(prefix + "a{% break %}b", "c{% break %}d");
        var composite = new CompositeFluidTemplate(Parser.Parse("1{% break %}2"), nested, Parser.Parse("e{% break %}f"));

        Assert.Equal("1ace", await composite.RenderAsync(new TemplateContext()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{% suspend %}")]
    public async Task PendingInterruptsShouldNotApplyToTheNextTemplate(string prefix)
    {
        // An include over an array stacks an interrupt per item that reaches one, and only the last is its completion.
        var fileProvider = new MockFileProvider();
        fileProvider.Add("partial.liquid", "x{% break %}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var composite = Compose(
            prefix + "{% assign items = 'a,b,c' | split: ',' %}{% include 'partial' for items %}skipped",
            "|{% for i in (1..3) %}[{{ i }}]{% endfor %}");

        Assert.Equal("xxx|[1][2][3]", await composite.RenderAsync(new TemplateContext(options)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{% suspend %}")]
    public async Task InterruptShouldOnlyEndTheTemplateItIsInOnceRewritten(string prefix)
    {
        var composite = new CompositeFluidTemplate(
            Compose(prefix + "a{% break %}b", "{{ 2 }}{% break %}c"),
            Parser.Parse("{{ 2 }}{% break %}d"));

        var rewritten = new ReplaceTwosVisitor(NumberValue.Create(4)).VisitTemplate(composite);

        Assert.NotSame(composite, rewritten);
        Assert.Equal("a44", await rewritten.RenderAsync(new TemplateContext()));
        Assert.Equal("a22", await composite.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public void RewriterShouldReturnTheSameCompositeWhenNothingChanges()
    {
        var composite = Compose("a{% break %}b", "c");

        Assert.Same(composite, new ReplaceTwosVisitor(NumberValue.Create(4)).VisitTemplate(composite));
    }

    [Fact]
    public void StatementsShouldBeTheOnesOfTheTemplates()
    {
        var first = (FluidTemplate)Parser.Parse("a{% break %}b");
        var second = (FluidTemplate)Parser.Parse("c");

        var composite = new CompositeFluidTemplate(new CompositeFluidTemplate(first), second);

        Assert.Equal(first.Statements.Concat(second.Statements), composite.Statements);
    }

    // A template that only implements IFluidTemplate, like a compiled one.
    private sealed class CustomTemplate(Func<IFluidOutput, TextEncoder, TemplateContext, ValueTask> render) : IFluidTemplate
    {
        public ValueTask RenderAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context) => render(output, encoder, context);
    }

    private static CustomTemplate Custom(bool suspends) => new(async (output, encoder, context) =>
    {
        if (suspends)
        {
            await Task.Yield();
        }

        output.Write("[custom]");
    });

    // The rendering of a template, without its statements.
    private static CustomTemplate Hide(IFluidTemplate template) => new(template.RenderAsync);

    // Parses the sources, except for CUSTOM which is a custom template.
    private static CompositeFluidTemplate ComposeWithCustom(bool suspends, params string[] sources)
    {
        return new CompositeFluidTemplate(sources.Select(source => source == "CUSTOM" ? Custom(suspends) : Parser.Parse(source)).ToArray());
    }

    [Theory]
    [InlineData("CUSTOM", "a", "b", "[custom]ab")]
    [InlineData("a", "CUSTOM", "b", "a[custom]b")]
    [InlineData("a", "b", "CUSTOM", "ab[custom]")]
    [InlineData("CUSTOM", "CUSTOM", "CUSTOM", "[custom][custom][custom]")]
    [InlineData("", "CUSTOM", "", "[custom]")]
    // It runs after a statement that suspends.
    [InlineData("a{% suspend %}b", "CUSTOM", "c", "ab[custom]c")]
    [InlineData("a", "CUSTOM", "{% suspend %}b", "a[custom]b")]
    // The interrupts of the other templates don't skip it.
    [InlineData("a{% break %}b", "CUSTOM", "c{% break %}d", "a[custom]c")]
    [InlineData("a{% suspend_break %}b", "CUSTOM", "c", "a[custom]c")]
    [InlineData("a", "CUSTOM", "{% break %}b", "a[custom]")]
    public async Task TemplateWithoutStatementsShouldRenderInOrder(string first, string second, string third, string expected)
    {
        foreach (var suspends in new[] { false, true })
        {
            var composite = ComposeWithCustom(suspends, first, second, third);

            Assert.Equal(expected, await composite.RenderAsync(new TemplateContext()));
            Assert.Equal("1" + expected + "2", await new CompositeFluidTemplate(Parser.Parse("1"), composite, Parser.Parse("2")).RenderAsync(new TemplateContext()));
        }
    }

    [Fact]
    public void TemplateWithoutStatementsShouldBeASingleStatement()
    {
        var custom = Custom(suspends: false);
        var parsed = (FluidTemplate)Parser.Parse("a{{ b }}");

        var composite = new CompositeFluidTemplate(custom, parsed);

        var statement = Assert.IsType<TemplateStatement>(composite.Statements[0]);
        Assert.Same(custom, statement.Template);
        Assert.Equal(parsed.Statements, composite.Statements.Skip(1));
    }

    [Fact]
    public void NullTemplateShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new CompositeFluidTemplate(Parser.Parse("a"), null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{% suspend %}")]
    public async Task TemplateWithoutStatementsShouldShareTheScope(string prefix)
    {
        var composite = new CompositeFluidTemplate(
            Parser.Parse("{% assign x = 1 %}"),
            Hide(Parser.Parse(prefix + "{{ x }}{% assign y = 2 %}")),
            Parser.Parse("{{ y }}"));

        Assert.Equal("12", await composite.RenderAsync(new TemplateContext()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{% suspend %}")]
    public async Task PendingInterruptsOfATemplateWithoutStatementsShouldNotApplyToTheNextTemplate(string prefix)
    {
        // An include over an array stacks an interrupt per item that reaches one, and only the last is its completion.
        var fileProvider = new MockFileProvider();
        fileProvider.Add("partial.liquid", "x{% break %}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var composite = new CompositeFluidTemplate(
            Hide(Parser.Parse(prefix + "{% assign items = 'a,b,c' | split: ',' %}{% include 'partial' for items %}skipped")),
            Parser.Parse("|{% for i in (1..3) %}[{{ i }}]{% endfor %}"));

        Assert.Equal("xxx|[1][2][3]", await composite.RenderAsync(new TemplateContext(options)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemplateWithoutStatementsShouldRenderOnceRewritten(bool suspends)
    {
        var composite = ComposeWithCustom(suspends, "{{ 2 }}{% break %}a", "CUSTOM", "{{ 2 }}");

        var rewritten = new ReplaceTwosVisitor(NumberValue.Create(4)).VisitTemplate(composite);

        Assert.NotSame(composite, rewritten);
        Assert.Equal("4[custom]4", await rewritten.RenderAsync(new TemplateContext()));
        Assert.Equal("2[custom]2", await composite.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public void RewriterShouldReturnTheSameCompositeWithATemplateWithoutStatements()
    {
        var composite = ComposeWithCustom(suspends: false, "a", "CUSTOM");

        Assert.Same(composite, new ReplaceTwosVisitor(NumberValue.Create(4)).VisitTemplate(composite));
    }

    [Theory]
    [InlineData("{% include 'partial' %}", "a[custom]b")]
    [InlineData("{% render 'partial' %}", "a[custom]b")]
    [InlineData("{% for i in (1..2) %}{% include 'partial' %}{% endfor %}", "a[custom]ba[custom]b")]
    public async Task TemplateWithoutStatementsShouldRenderInAPartial(string source, string expected)
    {
        foreach (var suspends in new[] { false, true })
        {
            var options = CreatePartialOptions(ComposeWithCustom(suspends, "a", "CUSTOM", "b"));

            Assert.Equal(expected, await Parser.Parse(source).RenderAsync(new TemplateContext(options)));
        }
    }

    [Theory]
    [InlineData("{% render 'partial' for items %}")]
    [InlineData("{% for i in items %}{% include 'partial' %}{% endfor %}")]
    public async Task TemplateWithoutStatementsShouldReadTheForLoopOfItsCaller(string source)
    {
        // Nothing in the statements of the composite tells that the variable is used.
        var options = CreatePartialOptions(new CompositeFluidTemplate(
            Hide(Parser.Parse("{{ forloop.index }}/{{ forloop.length }}")),
            Parser.Parse(" ")));

        var context = new TemplateContext(options).SetValue("items", new[] { "a", "b" });

        Assert.Equal("1/2 2/2 ", await Parser.Parse(source).RenderAsync(context));
    }

    private static TemplateOptions CreatePartialOptions(IFluidTemplate partial)
    {
        return new TemplateOptionsBuilder()
            .WithFileProvider(new MockFileProvider().Add("partial.liquid", ""))
            .WithTemplateParsed((_, _) => partial)
            .Build();
    }
}
