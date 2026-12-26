using System.Linq;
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
}
