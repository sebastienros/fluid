using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Fluid.Ast;
using Fluid.Parser;
using Fluid.SourceGeneration;
using Fluid.Tests.Mocks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Fluid.Tests;

public class SourceGenerationTests
{
    [Theory]
    [InlineData("Hello", "Hello")]
    [InlineData("{{ 1 }}", "1")]
    [InlineData("{{ '' }}{{ 'a' }}{{ 'hello' }}", "ahello")]
    [InlineData("{{ ' Hello \n\t World!  ' | squish }}", "Hello World!")]
    [InlineData("{% assign x = 1 %}{{ x }}", "1")]
    [InlineData("{% if true %}a{% else %}b{% endif %}", "a")]
    [InlineData("{% comment %}{% comment %}{% endcomment %}{% raw %}{% endcomment %}{% endraw %}{% endcomment %}after", "after")]
    [InlineData("{% unless false %}a{% endunless %}", "a")]
    [InlineData("{% unless true %}a{% elsif true %}b{% else %}c{% endunless %}", "b")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% endfor %}", "123")]
    [InlineData("{% for i in (1..3) %}{% if i == 2 %}{% break %}{% endif %}{{ i }}{% endfor %}", "1")]
    // Like Liquid, a nil limit or offset is ignored.
    [InlineData("{% for i in (1..3) limit: missing %}{{ i }}{% endfor %}", "123")]
    [InlineData("{% for i in (1..3) offset: missing limit: 2 %}{{ i }}{% endfor %}", "12")]
    [InlineData("{% capture x %}hi{% endcapture %}{{ x }}", "hi")]
    [InlineData("{% cycle 'a','b' %}{% cycle 'a','b' %}{% cycle 'a','b' %}", "aba")]
    [InlineData("{% increment x %}{% increment x %}{% decrement x %}", "011")]
    [InlineData("{% increment x %}{{ x }}", "01")]
    [InlineData("{% case 2 %}{% when 1 %}a{% when 2 %}b{% else %}c{% endcase %}", "b")]
    [InlineData("{% assign s = 'hello' %}{{ s.first }}{{ s.last }}[{{ s['first'] }}]", "ho[]")]
    [InlineData("{% assign n = 5 %}[{{ n[0] }}{{ n['x'] }}]", "[]")]
    [InlineData("{% if 2 > 1 and 2 >= 2 and 1 < 2 and 2 <= 2 %}yes{% endif %}", "yes")]
    [InlineData("{% if 99999999999999999999999999999 > 1 and 1 <= 99999999999999999999999999999.0 %}{{ 99999999999999999999999999999 }}|{{ 99999999999999999999999999999.0 }}{% endif %}", "99999999999999999999999999999|1.0e+29")]
    [InlineData("{% if true or 1 < 'a' %}y{% endif %}{% if false and 1 < 'a' %}n{% endif %}", "y")]
    // Like Liquid, strings are compared in code point order: an emoji is after U+FF5A.
    [InlineData("{% if '\U0001F600' > '\uFF5A' and '\uFF5A' < '\U0001F600' and '_' < 'a' %}yes{% endif %}", "yes")]
    [InlineData("{% if nil >= nil or nil <= missing or 1 > (2..3) or 'a' < (1..2) %}yes{% else %}no{% endif %}", "no")]
    [InlineData("{% if '' == empty and '' == blank %}yes{% endif %}", "yes")]
    [InlineData("{% assign a = empty %}{% assign b = blank %}{% if a == b %}1{% endif %}{% if b == nil %}2{% endif %}{% case a %}{% when blank %}3{% endcase %}{{ b.size }}", "130")]
    [InlineData("{% assign x = 1 %}{{ self.x }}|{{ self['x'] }}|{% assign k = 'x' %}{{ self[k] }}|{{ self }}|{% if self == self %}eq{% endif %}|{% assign self = 'v' %}{{ self }}", "1|1|1|Liquid::SelfDrop|eq|v")]
    [InlineData("{% assign x = 1 %}{% assign k = 'self' %}{{ [k] }}|{{ [k].x }}|{{ ['self']['x'] }}|{{ self.self.x }}|{% assign self = 'v' %}{{ [k] }}", "Liquid::SelfDrop|1|1|1|v")]
    [InlineData("{% if 'x' contains nil %}yes{% else %}no{% endif %}", "no")]
    [InlineData("{{ 'a' == 'b' }}|{{ 'b' != 'a' }}|{{ 'abc' contains 'b' }}|{{ 'abc' startswith 'a' }}|{{ 'abc' endswith 'c' }}", "a|b|abc|abc|abc")]
    [InlineData("{% capture x %}&{% endcapture %}{{ x }}", "&")]
    [InlineData("{% capture x %}{% increment a %}{% endcapture %}[{{ x }}]{% increment a %}", "[0]1")]
    [InlineData("{% capture x %}{% cycle 'a', 'b' %}{% endcapture %}[{{ x }}]", "[a]")]
    [InlineData("{% capture x %}{% assign y = 2 %}{% endcapture %}[{{ x }}{{ y }}]", "[2]")]
    [InlineData("{% capture x %}  {% endcapture %}[{{ x }}]", "[  ]")]
    [InlineData("{% capture x %}{% endcapture %}[{{ x }}]", "[]")]
    [InlineData("{% for i in (1..3) %}{% capture x %}{% break %}{% endcapture %}{{ i }}{% endfor %}", "")]
    // Like Liquid, a break or continue outside of a loop ends the template.
    [InlineData("a{% break %}b", "a")]
    [InlineData("a{% continue %}b", "a")]
    [InlineData("a{% if true %}{% break %}{% endif %}b{{ 'c' }}", "a")]
    // An else branch flows a break or continue to the outer loop, a loop's too since it has no iteration to stop.
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{% break %}{% endfor %}x{% endfor %}y", "1y")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% for j in empty %}{% else %}{% continue %}{% endfor %}x{% endfor %}y", "123y")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% unless true %}{% else %}{% break %}{% endunless %}x{% endfor %}y", "1y")]
    [InlineData("{% for i in (1..3) %}{{ i }}{% unless i == 2 %}{% else %}{% continue %}{% endunless %}x{% endfor %}y", "1x23xy")]
    [InlineData("{% if true %} {% increment a %} {% endif %}", " 0 ")]
    // Like Liquid, a loop whose body and else branch only contain whitespace, comments or assignments is blank.
    [InlineData("[{% for i in (1..3) %}\n  {% assign x = i %}\n{% endfor %}]", "[]")]
    [InlineData("[{% for i in (1..3) %} {% capture y %}{{ i }}{% endcapture %} {% endfor %}{{ y }}]", "[3]")]
    [InlineData("[{% for i in (1..3) %} {%# note %} {% if i %}{% endif %} {% endfor %}]", "[]")]
    [InlineData("[{% for i in (1..2) %}\n{% else %}.{% endfor %}]", "[\n\n]")]
    [InlineData("[{% for i in (1..2) %} {% raw %}{% endraw %} {% endfor %}]", "[]")]
    // Like Liquid, break and continue aren't blank.
    [InlineData("[{% for i in (1..3) %} {% if i == 2 %}{% break %}{% endif %} {% endfor %}]", "[   ]")]
    [InlineData("[{% for i in (1..3) %} {% continue %} {% endfor %}]", "[   ]")]
    // Like Liquid, text before the first when makes the case tag non-blank.
    [InlineData("[{% case 1 %}={% when 1 %} {% endcase %}]", "[ ]")]
    [InlineData("[{% case 1 %} {% when 1 %} {% endcase %}]", "[]")]
    // Like Liquid, whitespace is only removed when every branch of the tag is blank.
    [InlineData("{% if false %}x{% else %} {% endif %}|", " |")]
    [InlineData("{% if false %}x{% elsif true %} {% endif %}|", " |")]
    [InlineData("{% unless true %}x{% else %}\t{% endunless %}|", "\t|")]
    [InlineData("{% unless true %}x{% elsif true %} {% endunless %}|", " |")]
    [InlineData("{% for i in (1..0) %}x{% else %} {% endfor %}|", " |")]
    [InlineData("{% if false %} {% else %} {% endif %}|", "|")]
    [InlineData("{% if false %}{% assign y = 1 %}{% elsif true %} {% endif %}|", "|")]
    [InlineData("{% for i in (1..0) %}{% assign y = 1 %}{% else %} {% endfor %}|", "|")]
    [InlineData("{{ 'a' | json }}", "&quot;a&quot;")]
    [InlineData("{% macro hello() %}hi{% endmacro %}{{ hello() }}", "hi")]
    [InlineData("{% assign (a.b)[0]-c = 'x' %}{% capture (d)(e) %}y{% endcapture %}{{ ['(a.b)[0]-c'] }}{{ ['(d)(e)'] }}", "xy")]
    [InlineData("{% for i in (1..3) %}a{% endfor %}", "aaa")]
    [InlineData("{% if true %}a{% endif %}{% unless false %}b{% endunless %}{% if false %}{% else %}c{% endif %}", "abc")]
    [InlineData("{% case 1 %}{% when 1 %}a{% else %}b{% endcase %}{% case 2 %}{% when 1 %}a{% else %}b{% endcase %}", "ab")]
    [InlineData("{{ 'a,b' | split: ',' | join: '-' }}", "a-b")]
    [InlineData("{% assign x = 'b' %}{{ 'a' | append: x }}", "ab")]
    [InlineData("{{ false | default: 'x', allow_false: true }}|{{ nil | default: 'x', allow_false: true }}", "false|x")]
    [InlineData("{{ 'a' | missing_filter: 1 }}", "a")]
    [InlineData("{{ 1.50 }}|{{ 2 | times: 1.50 }}|{{ 'a' | append: nil }}{{ 'b' | append: true }}", "1.5|3.0|abtrue")]
    public async Task GeneratedTemplate_MatchesRuntime(string liquid, string expected)
    {
        var parser = new FluidParser(new FluidParserOptions { AllowFunctions = true });
        var template = parser.Parse(liquid);

        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);

        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);

        var runtimeWriter = new StringWriter();
        await template.RenderAsync(runtimeWriter, HtmlEncoder.Default, new TemplateContext());

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal(expected, runtimeWriter.ToString());
        Assert.Equal(expected, generatedWriter.ToString());
    }

    [Theory]
    [MemberData(nameof(StringFilterEncodingTests.CombinedTemplates), MemberType = typeof(StringFilterEncodingTests))]
    [InlineData("{% assign v = name | escape %}{{ v | append: '<br>' }}|{{ v | append: ': ' | append: x }}", "A &lt;i&gt; Z&lt;br&gt;|A &lt;i&gt; Z: &lt;b&gt;&quot;x&quot;&lt;/b&gt;")]
    public async Task GeneratedTemplate_EncodesFilterArguments(string liquid, string expected)
    {
        var parser = new FluidParser(new FluidParserOptions { AllowFunctions = true });
        var instance = CompileTemplate(liquid, new MockFileProvider(), parser);

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, StringFilterEncodingTests.CreateContext());

        Assert.Equal(expected, writer.ToString());
    }

    [Fact]
    public async Task GeneratedTemplate_ResolvesMembersOfAlternatingTypes()
    {
        var template = new FluidParser().Parse("{{ item.Name }}{{ item.Name | upcase }}");

        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);

        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy =>
            {
                strategy.Register<NamedA, string>("Name", m => m.Name);
                strategy.Register<NamedB, string>("Name", m => m.Name);
            })
            .Build();

        // The call sites cache the accessors they resolve, and stop caching when the type keeps changing.
        for (var i = 0; i < 10; i++)
        {
            object item = i % 2 == 0 ? new NamedA() : new NamedB();
            var context = new TemplateContext(options).SetValue("item", item);

            var writer = new StringWriter();
            await instance.RenderAsync(writer, HtmlEncoder.Default, context);

            Assert.Equal(i % 2 == 0 ? "aA" : "bB", writer.ToString());
        }
    }

    private sealed class NamedA
    {
        public string Name => "a";
    }

    private sealed class NamedB
    {
        public string Name => "b";
    }

    [Fact]
    public async Task GeneratedTemplate_StrictFilters_ThrowsOnMissingFilter()
    {
        var template = new FluidParser().Parse("{{ 'a' | missing_filter: 1 }}");

        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
        var context = new TemplateContext(new TemplateOptionsBuilder().WithStrictFilters(true).Build());

        var ex = await Assert.ThrowsAsync<FluidException>(() => instance.RenderAsync(new StringWriter(), HtmlEncoder.Default, context).AsTask());

        Assert.Contains("missing_filter", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeneratedTemplate_StrictVariables_ThrowsOnMissingVariable()
    {
        var parser = new FluidParser();
        var template = parser.Parse("{{ missing }}");

        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
        var context = new TemplateContext(new TemplateOptionsBuilder().WithStrictVariables(true).Build());

        var ex = await Assert.ThrowsAsync<FluidException>(() => instance.RenderAsync(new StringWriter(), HtmlEncoder.Default, context).AsTask());

        Assert.Contains("missing", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeneratedTemplate_FlushesOutput()
    {
        var parser = new FluidParser();
        var template = parser.Parse("Hello");
        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
        var output = new FlushTrackingOutput();

        await instance.RenderAsync(output, HtmlEncoder.Default, new TemplateContext());

        Assert.True(output.Flushed);
    }

    [Fact]
    public async Task GeneratedTemplate_EnforcesMaxOutputSize()
    {
        var parser = new FluidParser();
        var template = parser.Parse("12345");
        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
        var context = new TemplateContext { MaxOutputSize = 4 };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => instance.RenderAsync(new FlushTrackingOutput(), HtmlEncoder.Default, context).AsTask());
    }

    [Fact]
    public async Task GeneratedTemplate_AppliesTrimming()
    {
        var parser = new FluidParser();
        var template = parser.Parse("Hello {{ 'name' }} !");
        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N")
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
        var context = new TemplateContext(new TemplateOptionsBuilder().WithTrimming(TrimmingFlags.OutputLeft).Build());

        var output = new StringWriter();
        await instance.RenderAsync(output, HtmlEncoder.Default, context);

        Assert.Equal("Helloname !", output.ToString());
    }

    [Fact]
    public void Compile_Fails_WhenStatementNotSourceable()
    {
        var template = new FluidTemplate(new CustomStatement());

        var ex = Assert.Throws<SourceGenerationException>(() => template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "Incompatible"
        }));

        Assert.Contains(nameof(CustomStatement), ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a{% assign x = 1 %}", "a[1]")]
    // Like in the interpreter, a break only ends the template it is in.
    [InlineData("a{% break %}b", "a[]")]
    public async Task CompiledTemplate_RendersInCompositeTemplate(string liquid, string expected)
    {
        var compiled = CompileTemplate(liquid, new MockFileProvider());
        var composite = new CompositeFluidTemplate(compiled, new FluidParser().Parse("[{{ x }}]"));

        Assert.Equal(expected, await composite.RenderAsync(new TemplateContext()));
    }

    [Fact]
    public void Compile_Fails_WhenCompositeContainsCompiledTemplate()
    {
        // The compiled template can't be compiled again, and its output would be lost.
        var compiled = CompileTemplate("a", new MockFileProvider());
        var composite = new CompositeFluidTemplate(compiled, new FluidParser().Parse("b"));

        var ex = Assert.Throws<SourceGenerationException>(() => composite.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "Incompatible"
        }));

        Assert.Contains(nameof(TemplateStatement), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_Compiles_Subtemplate_FromFileProvider()
    {
        var provider = new MockFileProvider()
            .Add("partial", "hi");

        var parser = new FluidParser();
        var template = parser.Parse("{% render 'partial' %}");

        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N"),
            FileProvider = provider
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);

        var runtimeContext = new TemplateContext(new TemplateOptionsBuilder().WithFileProvider(provider).Build());

        var runtimeWriter = new StringWriter();
        await template.RenderAsync(runtimeWriter, HtmlEncoder.Default, runtimeContext);

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal("hi", runtimeWriter.ToString());
        Assert.Equal("hi", generatedWriter.ToString());
    }

    [Fact]
    public async Task GeneratedRender_UsesContextRootWithoutCallerLocals()
    {
        var provider = new MockFileProvider()
            .Add("partial", "{{ input }}|{{ outer }}|{{ global }}");

        var parser = new FluidParser();
        var template = parser.Parse("{% assign outer = 'hidden' %}{% render 'partial' %}");
        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N"),
            FileProvider = provider
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        var instance = (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(provider)
            .WithGlobalValue("global", Values.StringValue.Create("global"))
            .Build();

        var runtimeContext = new TemplateContext(options).SetValue("input", "root");
        var runtimeWriter = new StringWriter();
        using (runtimeContext.EnterScope())
        {
            await template.RenderAsync(runtimeWriter, HtmlEncoder.Default, runtimeContext);
        }

        var generatedContext = new TemplateContext(options).SetValue("input", "root");
        var generatedWriter = new StringWriter();
        using (generatedContext.EnterScope())
        {
            await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, generatedContext);
        }

        Assert.Equal("root||global", runtimeWriter.ToString());
        Assert.Equal(runtimeWriter.ToString(), generatedWriter.ToString());
    }

    [Theory]
    // Like Liquid, blank and empty compare specially in conditions, and a range only equals a range.
    [InlineData("{% if '' contains blank %}a{% endif %}{% if a contains empty %}b{% endif %}{% if blank == blank %}c{% endif %}{% if empty != empty %}d{% endif %}{% case blank %}{% when '' %}e{% endcase %}", "ade")]
    [InlineData("{% if blank contains blank %}a{% endif %}{% if empty contains blank %}b{% endif %}{% assign x = empty %}{% if x contains blank %}c{% endif %}", "c")]
    [InlineData("{% if (1..-3) == (5..3) %}a{% endif %}{% if (1..2) == (1..2) %}b{% endif %}{% assign s = (1..2) | sort %}{% if s == (1..2) %}c{% endif %}", "b")]
    public async Task GeneratedComparisons_MatchLiquid(string liquid, string expected)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());

        var runtimeWriter = new StringWriter();
        await new FluidParser().Parse(liquid).RenderAsync(runtimeWriter, HtmlEncoder.Default, new TemplateContext().SetValue("a", new[] { 1 }));

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext().SetValue("a", new[] { 1 }));

        Assert.Equal(expected, runtimeWriter.ToString());
        Assert.Equal(expected, generatedWriter.ToString());
    }

    [Theory]
    // Like Liquid, render ... for only loops over a collection, any other value is rendered once.
    [InlineData("{% render 'ctx' for s as v %}|{% render 'ctx' for 5 as v %}|{% render 'ctx' for nil as v %}|{% render 'ctx' for (1..2) as v %}", "Hello-|5-|-|1-12-2")]
    [InlineData("{% render 'ctx' for s as v, x: 1 %}", "Hello-")]
    public async Task GeneratedRenderFor_RendersNonCollectionsOnce(string liquid, string expected)
    {
        var provider = new MockFileProvider().Add("ctx", "{{ v }}-{{ forloop.index }}").Add("ctx.liquid", "{{ v }}-{{ forloop.index }}");
        var instance = CompileTemplate(liquid, provider);
        var options = new TemplateOptionsBuilder().WithFileProvider(provider).Build();

        var runtimeWriter = new StringWriter();
        await new FluidParser().Parse(liquid).RenderAsync(runtimeWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("s", "Hello"));

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("s", "Hello"));

        Assert.Equal(expected, runtimeWriter.ToString());
        Assert.Equal(expected, generatedWriter.ToString());
    }

    [Theory]
    // Like Liquid, each item of render ... for is rendered in its own context: counters and variables start over.
    [InlineData("{% render 'counter' for (1..3) %}|{% render 'counter' with 1 %}{% render 'counter' with 1 %}", "0x0x0x|0x0x")]
    [InlineData("{% render 'counter' for (1..2) as v, y: 'Y' %}", "0Y0Y")]
    // A variable of the template hides a counter even when it is nil.
    [InlineData("{% increment i %}{% assign i = nil %}[{{ i }}]{% assign n = 'i' %}[{{ [n] }}]", "0[][]")]
    public async Task GeneratedCounters_MatchLiquidScopes(string liquid, string expected)
    {
        const string counter = "{% increment c %}{{ y | default: 'x' }}{% assign y = 'leaked' %}";
        var provider = new MockFileProvider().Add("counter", counter).Add("counter.liquid", counter);
        var instance = CompileTemplate(liquid, provider);
        var options = new TemplateOptionsBuilder().WithFileProvider(provider).Build();

        var runtimeWriter = new StringWriter();
        await new FluidParser().Parse(liquid).RenderAsync(runtimeWriter, HtmlEncoder.Default, new TemplateContext(options));

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext(options));

        Assert.Equal(expected, runtimeWriter.ToString());
        Assert.Equal(expected, generatedWriter.ToString());
    }

    [Theory]
    [InlineData("{% for i in items offset: 2 limit: 2 %}{{ i }},{% endfor %}", "2,3,", 2)]
    [InlineData("{% for i in items reversed limit: 2 %}{{ i }},{% endfor %}", "1,0,", 2)]
    [InlineData("{% render 'item' for items %}", "0,1,2,3,4,", 5)]
    public async Task GeneratedLoops_ReadIndexedArraysByIndex(string liquid, string expected, int conversions)
    {
        var provider = new MockFileProvider().Add("item", "{{ item }},").Add("item.liquid", "{{ item }},");
        var instance = CompileTemplate(liquid, provider);
        var options = new TemplateOptionsBuilder().WithFileProvider(provider).Build();

        var items = new FluidArrayTests.CountingArrayValue(5);
        var indexedWriter = new StringWriter();
        await instance.RenderAsync(indexedWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("items", items));

        var enumerableWriter = new StringWriter();
        await instance.RenderAsync(enumerableWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("items", new FluidArrayTests.EnumerableOnlyArrayValue(5)));

        Assert.Equal(expected, indexedWriter.ToString());
        Assert.Equal(conversions, items.Conversions);
        Assert.Equal(0, items.Enumerations);
        Assert.Equal(expected, enumerableWriter.ToString());
    }

    [Theory]
    [InlineData("{% for i in items offset: -1 %}{{ i }},{% endfor %}", "0,1,2,3,4,")]
    [InlineData("{% for i in items offset: -1 limit: 2 %}{{ i }},{% endfor %}", "0,")]
    [InlineData("{% for i in items offset: -3 limit: 2 %}{{ i }},{% else %}none{% endfor %}", "none")]
    [InlineData("{% for i in items offset: -1 limit: 2 %}{{ i }},{% endfor %}|{% for i in items offset: continue %}{{ i }},{% endfor %}", "0,|0,1,2,3,4,")]
    // A limit or an offset out of an int's range means all or none.
    [InlineData("{% for i in items limit: 9999999999 %}{{ i }},{% endfor %}|{% for i in items offset: 9999999999 %}{{ i }},{% else %}none{% endfor %}", "0,1,2,3,4,|none")]
    [InlineData("{% assign n = '9999999999' %}{% for i in items limit: n %}{{ i }},{% endfor %}|{% for i in items offset: n %}{{ i }},{% else %}none{% endfor %}", "0,1,2,3,4,|none")]
    public async Task GeneratedLoops_StartANegativeOffsetAtTheFirstItem(string liquid, string expected)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, new TemplateContext().SetValue("items", new[] { 0, 1, 2, 3, 4 }));

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData("{% for i in items limit: 1 %}{{ i }}{% endfor %}|{% for i in items offset: 7 %}{{ i }}{% else %}E{% endfor %}|{% for i in items offset: continue %}{{ i }}{% endfor %}", "0|E|")]
    [InlineData("{% for i in items limit: 1 %}{{ i }}{% endfor %}|{% for i in items offset: 3 limit: 0 %}{{ i }}{% else %}E{% endfor %}|{% for i in items offset: continue %}{{ i }}{% endfor %}", "0|E|34")]
    // Like Liquid, a string is a single item, or none when it is empty, whatever the limit and offset.
    [InlineData("{% for i in 'c' limit: 0 %}[{{ i }}]{% else %}E{% endfor %}|{% for i in 'c' reversed offset: 1 %}[{{ i }}{{ forloop.length }}]{% endfor %}|{% for i in '' limit: 1 %}[{{ i }}]{% else %}E{% endfor %}", "[c]|[c1]|E")]
    [InlineData("{% assign s = 'abc' %}{% for i in s offset: 2 %}{% endfor %}{% assign s = items %}{% for i in s offset: continue %}{{ i }}{% endfor %}", "34")]
    public async Task GeneratedLoops_EmptySliceUpdatesContinueCursor(string liquid, string expected)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, new TemplateContext().SetValue("items", new[] { 0, 1, 2, 3, 4 }));

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData("{% include 'icon' with 'star', class: 'big' %}", "[star big]")]
    [InlineData("{% include 'icon' for items as icon, class: 'big' %}", "[a big][b big]")]
    public async Task GeneratedInclude_WithOrFor_And_NamedArguments(string liquid, string expected)
    {
        var provider = new MockFileProvider().Add("icon", "[{{ icon }} {{ class }}]").Add("icon.liquid", "[{{ icon }} {{ class }}]");
        var instance = CompileTemplate(liquid, provider);
        var options = new TemplateOptionsBuilder().WithFileProvider(provider).Build();

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, new TemplateContext(options).SetValue("items", new[] { "a", "b" }));

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    // Like Liquid, include iterates only arrays, defines no forloop, and doesn't consume break and continue.
    [InlineData("{% include 'pn' with items %}|{% include 'pn' for items %}|{% include 'pn' for 5 %}|{% include 'pn' for (1..2) %}|{% include 'pn' with items as x %}", "[a|][b|]|[a|][b|]|[5|]|[1..2|]|[|][|]")]
    [InlineData("{% for i in (1..2) %}{% include 'fl' for items %}{% endfor %}", "1122")]
    [InlineData("{% for y in (1..2) %}{{ y }}{% include 'brk' for (1..3) %}after{% endfor %}end|{% include 'brk' with items %}after", "1<end|<<")]
    // Each render starts with its own cycle positions, the named arguments are set before the value, unless it is nil.
    [InlineData("{% cycle 'a', 'b', 'c' %}{% render 'cyc' %}{% cycle 'a', 'b', 'c' %}{% render 'cyc' for (1..2) %}{% cycle 'a', 'b', 'c' %}", "aabaac")]
    [InlineData("{% assign item = 0 %}[{% render 'child' for missing as item, item: item %}]|[{% render 'child' with 5 as item, item: item %}]|[{% render 'child' for items as item, item: item %}]", "[0]|[5]|[ab]")]
    // Like Liquid, once an item of include reaches a break or continue, the next ones render up to their first tag or output,
    // and stack theirs, which apply to the loops around the include: one per iteration, which renders up to its first tag or output.
    [InlineData("{% for o in (1..1) %}{% include 'pb' for items %}{% endfor %}|{% for o in (1..2) %}{{ o }}{% for y in (1..2) %}{% include 'brk' for items %}after{% endfor %}|{% endfor %}end", "a-ab|1<<end")]
    [InlineData("{% for y in (1..3) %}[{{ y }}{% include 'cont' for items %}after]{% endfor %}end", "[1<<[2[3<<")]
    [InlineData("{% for o in (1..1) %}{% include 'lp' for items %}{% endfor %}|{% for o in (1..1) %}{% include 'rp' for items %}{% endfor %}|{% assign pn2 = items %}{% include 'pn2' %}", "123451|123123|[a][b]")]
    public async Task GeneratedPartials_MatchLiquid(string liquid, string expected)
    {
        var provider = new MockFileProvider();
        foreach (var (name, content) in new[]
        {
            ("pn", "[{{ pn }}|{{ forloop.index }}]"), ("fl", "{{ forloop.index }}"), ("brk", "<{% break %}x>"), ("cyc", "{% cycle 'a', 'b', 'c' %}"), ("child", "{{ item }}"),
            ("pb", "{{ pb }}-{{ pb }}{% break %}"), ("cont", "<{% continue %}y>"), ("lp", "{% for z in (1..5) %}{{ z }}{% endfor %}{% break %}"),
            ("rp", "{% render 'loop3' %}{% break %}"), ("loop3", "{% for z in (1..3) %}{{ z }}{% endfor %}"), ("pn2", "[{{ pn2 }}]"),
        })
        {
            provider.Add(name, content).Add(name + ".liquid", content);
        }

        var instance = CompileTemplate(liquid, provider);
        var options = new TemplateOptionsBuilder().WithFileProvider(provider).Build();

        var runtimeWriter = new StringWriter();
        await new FluidParser().Parse(liquid).RenderAsync(runtimeWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("items", new[] { "a", "b" }));

        var generatedWriter = new StringWriter();
        await instance.RenderAsync(generatedWriter, HtmlEncoder.Default, new TemplateContext(options).SetValue("items", new[] { "a", "b" }));

        Assert.Equal(expected, runtimeWriter.ToString());
        Assert.Equal(expected, generatedWriter.ToString());
    }

    [Fact]
    public async Task GeneratedRender_DoesNotAllowInclude()
    {
        var provider = new MockFileProvider().Add("incl", "<{% include 'p' %}>").Add("incl.liquid", "<{% include 'p' %}>").Add("p", "[p]").Add("p.liquid", "[p]");
        var instance = CompileTemplate("{% include 'incl' %}{% render 'incl' %}", provider);

        var exception = await Assert.ThrowsAsync<LiquidException>(() => instance.RenderAsync(new StringWriter(), HtmlEncoder.Default, new TemplateContext()).AsTask());

        Assert.Equal("include usage is not allowed in this context", exception.Message);
    }

    [Theory]
    [InlineData("{% for i in (1..99999999999999999999) %}{% endfor %}", "The range bound 99999999999999999999 is out of range.")]
    [InlineData("{% assign r = (-99999999999..1) %}", "The range (-99999999999..1) has too many items.")]
    [InlineData("{% for i in (-2000000000..2000000000) %}{% endfor %}", "The range (-2000000000..2000000000) has too many items.")]
    public async Task GeneratedRanges_ThrowALiquidExceptionWhenTooLarge(string liquid, string message)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());

        var exception = await Assert.ThrowsAsync<LiquidException>(
            () => instance.RenderAsync(new StringWriter(), HtmlEncoder.Default, new TemplateContext()).AsTask());

        Assert.Equal(message, exception.Message);
    }

    [Theory]
    [InlineData("{{ (x..5) | join }}", "Invalid integer '2.3' in range expression.")]
    [InlineData("{% for i in (1..x) %}{{ i }}{% endfor %}", "Invalid integer '2.3' in range expression.")]
    [InlineData("{{ (b..5) | join }}", "Invalid integer 'true' in range expression.")]
    public async Task GeneratedRanges_ThrowALiquidExceptionForNonIntegerBounds(string liquid, string message)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());
        var context = new TemplateContext().SetValue("x", 2.3m).SetValue("b", true);

        var exception = await Assert.ThrowsAsync<LiquidException>(
            () => instance.RenderAsync(new StringWriter(), HtmlEncoder.Default, context).AsTask());

        Assert.Equal(message, exception.Message);
    }

    [Theory]
    [InlineData("{% for i in (1..3) %}{{ i }}{% endfor %}", "123")]
    [InlineData("{% for i in (0..5) offset: 1 limit: -1 %}{{ i }}{% endfor %}[{% for i in (0..5) offset: -2 limit: 3 %}{{ i }}{% endfor %}]", "[0]")]
    [InlineData("{{ (1..5) }}|{{ (1..5) | slice: 1, 3 }}|{% for i in (2.7..4) %}{{ i }}{% endfor %}|{{ (2.7..4) | join }}", "1..5|..5|234|2 3 4")]
    [InlineData("{% for i in (first..last) %}{{ i }}{% endfor %}", "234")]
    [InlineData("{% assign r = (3..1) %}[{{ r | size }}]", "[0]")]
    [InlineData("{% assign s = ' 2.7' %}{{ (s..4) | join }}|{% assign t = 'foo' %}{{ (t..1) | join }}|{{ (nothing..1) | join }}", "2 3 4|0 1|0 1")]
    [InlineData("{% assign r = (5..1) %}{{ r.first }}{{ r.last }}{{ r | first }}{{ r | last }}{{ r[0] }}|{% assign r = (1..5) %}{% if r contains 3.5 %}y{% endif %}", "5151|y")]
    public async Task GeneratedRanges_RenderLikeTheInterpreter(string liquid, string expected)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());
        var context = new TemplateContext().SetValue("first", 2).SetValue("last", 4);

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, context);

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData("{% for i in (1..2) %}{{ forloop.name }} {% endfor %}", "i-(1..2) i-(1..2) ")]
    // Like Liquid, the name is the range as written.
    [InlineData("{% for i in (first..last) %}{{ forloop.name }} {% endfor %}", "i-(first..last) i-(first..last) ")]
    [InlineData("{% for i in (1..last) limit: 1 %}{{ forloop.name }} {% endfor %}", "i-(1..last) ")]
    [InlineData("{% for i in (-1..0) %}{{ forloop.name }} {% endfor %}", "i-(-1..0) i-(-1..0) ")]
    [InlineData("{% assign b = 2147483648 %}{% for i in (b..2147483649) %}{{ i }}{{ forloop.name }} {% endfor %}", "2147483648i-(b..2147483649) 2147483649i-(b..2147483649) ")]
    [InlineData("{% for i in (1.5..2) %}{{ forloop.name }} {% endfor %}{% for i in (0..0.0) %}{{ forloop.name }} {% endfor %}", "i-(1.5..2) i-(1.5..2) i-(0..0.0) ")]
    [InlineData("{% for i in (1..3) %}{{ forloop['index'] }}{{ forloop[\"last\"] }} {% endfor %}", "1false 2false 3true ")]
    [InlineData("{% for i in (1..4) limit: 2 %}{{ i }}{% endfor %}|{% for i in (1..4) offset: continue %}{{ i }}{% endfor %}", "12|34")]
    [InlineData("{% for i in (1..6) limit: 2 %}{% for i in (1..6) offset: continue limit: 1 %}[{{ i }}]{% endfor %}{% endfor %}|{% for i in (1..6) offset: continue %}{{ i }}{% endfor %}", "[3][4]|56")]
    [InlineData("{% for i in (01..3) %}{{ forloop.name }}{% break %}{% endfor %}|{% for i in (1..6) limit: 2 %}{{ i }}{% endfor %}|{% for i in (01..6) offset: continue %}{{ i }}{% endfor %}", "i-(01..3)|12|123456")]
    // Like Liquid, any collection is named as written.
    [InlineData("{% for i in \"c\" %}{{ forloop.name }}{% endfor %}|{% for i in 'c' %}{{ forloop.name }}{% endfor %}|{% assign a = 'x,y' | split: ',' %}{% for i in a[ 0 ] %}{{ forloop.name }}{% endfor %}", "i-&quot;c&quot;|i-&#x27;c&#x27;|i-a[0]")]
    public async Task GeneratedRangeLoops_NameTheirSource(string liquid, string expected)
    {
        var instance = CompileTemplate(liquid, new MockFileProvider());
        var context = new TemplateContext().SetValue("first", 2).SetValue("last", 3);

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, context);

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData("{{ m(c = 3) }}", "[|B|3]")]
    [InlineData("{{ m(b = 2) }}", "[|2|C]")]
    [InlineData("{{ m(1, c = 3) }}", "[1|B|3]")]
    [InlineData("{{ m(c = 3, a = 1) }}", "[1|B|3]")]
    [InlineData("{{ m(1, 2) }}", "[1|2|C]")]
    // An argument without a name after a named one has no position to fill.
    [InlineData("{{ m(b = 2, 9) }}", "[|2|C]")]
    public async Task GeneratedMacros_BindNamedArgumentsByName(string call, string expected)
    {
        const string macro = "{% macro m(a, b='B', c='C') %}[{{ a }}|{{ b }}|{{ c }}]{% endmacro %}";
        var parser = new FluidParser(new FluidParserOptions { AllowFunctions = true });
        var instance = CompileTemplate(macro + call, new MockFileProvider(), parser);

        var writer = new StringWriter();
        await instance.RenderAsync(writer, HtmlEncoder.Default, new TemplateContext());

        Assert.Equal(expected, writer.ToString());
    }

    private static IFluidTemplate CompileTemplate(string liquid, MockFileProvider provider, FluidParser parser = null)
    {
        var template = (parser ?? new FluidParser()).Parse(liquid);
        var source = template.Compile(new SourceGenerationOptions
        {
            Namespace = "Fluid.Tests.Generated",
            ClassName = "T" + Guid.NewGuid().ToString("N"),
            FileProvider = provider
        });

        var generated = CompileToAssembly(source.SourceCode);
        var type = generated.GetType(source.FullTypeName, throwOnError: true);
        return (IFluidTemplate)Activator.CreateInstance(type, nonPublic: true);
    }

    private static Assembly CompileToAssembly(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));

        var references = new List<MetadataReference>();

        // Use TPA (trusted platform assemblies) for framework references.
        var tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        foreach (var path in tpa.Split(Path.PathSeparator))
        {
            references.Add(MetadataReference.CreateFromFile(path));
        }

        // Add Fluid assembly explicitly.
        references.Add(MetadataReference.CreateFromFile(typeof(FluidParser).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            assemblyName: "Fluid.Generated." + Guid.NewGuid().ToString("N"),
            syntaxTrees: new[] { syntaxTree },
            references: references.DistinctBy(r => ((PortableExecutableReference)r).FilePath),
            // Warnings are errors, as generated code is compiled in projects that treat them so.
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, generalDiagnosticOption: ReportDiagnostic.Error));

        using var peStream = new MemoryStream();
        var emit = compilation.Emit(peStream);

        if (!emit.Success)
        {
            var diagnostics = string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString()));
            throw new InvalidOperationException(diagnostics + Environment.NewLine + source);
        }

        peStream.Position = 0;
        return AssemblyLoadContext.Default.LoadFromStream(peStream);
    }

    private sealed class CustomStatement : Statement
    {
        public override ValueTask<Completion> WriteToAsync(IFluidOutput writer, TextEncoder encoder, TemplateContext context)
        {
            return Normal();
        }
    }

    private sealed class FlushTrackingOutput : IFluidOutput
    {
        private char[] _buffer = new char[256];
        private int _index;

        public bool Flushed { get; private set; }

        public void Advance(int count) => _index += count;

        public Memory<char> GetMemory(int sizeHint = 0) => _buffer.AsMemory(_index);

        public Span<char> GetSpan(int sizeHint = 0) => _buffer.AsSpan(_index);

        public void Write(string value)
        {
            value.CopyTo(0, _buffer, _index, value.Length);
            _index += value.Length;
        }

        public void Write(char[] buffer, int index, int count)
        {
            buffer.AsSpan(index, count).CopyTo(_buffer.AsSpan(_index));
            _index += count;
        }

        public ValueTask FlushAsync()
        {
            Flushed = true;
            return default;
        }
    }
}
