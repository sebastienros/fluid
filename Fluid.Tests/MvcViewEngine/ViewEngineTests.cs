using Fluid.Tests.Mocks;
using Fluid.ViewEngine;
using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests.MvcViewEngine;

public class ViewEngineTests
{
    FluidViewEngineOptions _options = new();
    FluidViewRenderer _rendererInstance;
    MockFileProvider _mockFileProvider = new();

    public ViewEngineTests()
    {
        _options.PartialsFileProvider = new FileProviderMapper(_mockFileProvider, "Partials");
        _options.ViewsFileProvider = new FileProviderMapper(_mockFileProvider, "Views");

        _options.ViewsLocationFormats.Clear();
        _options.ViewsLocationFormats.Add("/{0}" + Constants.ViewExtension);

        _options.PartialsLocationFormats.Clear();
        _options.PartialsLocationFormats.Add("{0}" + Constants.ViewExtension);
        _options.PartialsLocationFormats.Add("/Partials/{0}" + Constants.ViewExtension);

        _options.LayoutsLocationFormats.Clear();
        _options.LayoutsLocationFormats.Add("/Shared/{0}" + Constants.ViewExtension);
    }

    // Created on first use because the template options are immutable once the renderer is created.
    FluidViewRenderer Renderer => _rendererInstance ??= new FluidViewRenderer(_options);

    [Fact]
    public void TemplateOptionsShouldUseThePartialsFileProviderAndBeBuiltOnce()
    {
        _options.TemplateOptionsBuilder.WithMaxSteps(7);

        var templateOptions = _options.TemplateOptions;

        Assert.Same(_options.PartialsFileProvider, templateOptions.FileProvider);
        Assert.Equal(7, templateOptions.MaxSteps);
        Assert.Same(templateOptions, _options.TemplateOptions);

        // Changes made after the options were built are ignored.
        _options.TemplateOptionsBuilder.WithMaxSteps(8);
        Assert.Equal(7, _options.TemplateOptions.MaxSteps);
    }

    [Fact]
    public async Task ShouldRenderView()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello World");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("Hello World", sw.ToString());
    }

    [Theory]
    [InlineData("Views/Index.liquid")]
    [InlineData("Views/_Layout.liquid")]
    [InlineData("Views/_ViewStart.liquid")]
    public async Task ShouldPreserveParseMetadataWhenLoadingTemplates(string invalidPath)
    {
        const string source = "hello\n{% assing a = 1 %}";
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", "{% renderbody %}");
        _mockFileProvider.Add(invalidPath, source);
        var writer = new StringWriter();

        var exception = await Assert.ThrowsAsync<ParseException>(
            () => Renderer.RenderViewAsync(writer, "Index.liquid", new TemplateContext()));

        Assert.Equal(source, exception.TemplateSource);
        Assert.Equal(15, exception.Position.Value.Offset);
        Assert.Equal(2, exception.Position.Value.Line);
        Assert.Equal(10, exception.Position.Value.Column);
        Assert.Equal("Unknown tag 'assing' at (2:10)", exception.Message);
    }

    [Fact]
    public async Task ShouldImportViewStart()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello World");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "ViewStart");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("ViewStartHello World", sw.ToString());
    }

    [Theory]
    [InlineData("Home/Index.liquid")]
    [InlineData("Home\\Index.liquid")]
    public async Task ShouldImportViewStartRecursively(string path)
    {
        _mockFileProvider.Add("Views/Home/Index.liquid", "Hello World");
        _mockFileProvider.Add("Views/Home/_ViewStart.liquid", "ViewStart1");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "ViewStart2");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, path, new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("ViewStart2ViewStart1Hello World", sw.ToString());
    }

    [Theory]
    [InlineData("break")]
    [InlineData("continue")]
    public async Task InterruptInViewStartShouldNotSkipTheView(string tag)
    {
        _mockFileProvider.Add("Views/Home/Index.liquid", "[View]");
        _mockFileProvider.Add("Views/Home/_ViewStart.liquid", "[ViewStart1]{% " + tag + " %}skipped");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart2]{% if true %}{% " + tag + " %}{% endif %}skipped");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Home/Index.liquid", new TemplateContext());

        Assert.Equal("[ViewStart2][ViewStart1][View]", sw.ToString());
    }

    [Fact]
    public async Task InterruptInViewStartShouldNotSkipTheViewWhenTemplatesAreRewritten()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{{ 1 | plus: 2 }}");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart]{% break %}skipped");

        // Use a visitor to replace 2 with 4
        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
        {
            var visitor = new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4));
            return visitor.VisitTemplate(template);
        });

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("[ViewStart]5", sw.ToString());
    }

    // A template that only implements IFluidTemplate, like a compiled one.
    private sealed class CustomTemplate(Func<IFluidOutput, TextEncoder, TemplateContext, ValueTask> render) : IFluidTemplate
    {
        public ValueTask RenderAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context) => render(output, encoder, context);
    }

    private static CustomTemplate CreateCustomTemplate(string text, bool suspends, string layout = null) => new(async (output, encoder, context) =>
    {
        if (suspends)
        {
            await Task.Yield();
        }

        if (layout != null)
        {
            context.AmbientValues[Constants.LayoutIndex] = layout;
        }

        output.Write(text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShouldRenderViewStartsReplacedByCustomTemplates(bool suspends)
    {
        _mockFileProvider.Add("Views/Home/Index.liquid", "[View]");
        _mockFileProvider.Add("Views/Home/_ViewStart.liquid", "[ViewStart1]");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart2]");

        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
            path == "Home/_ViewStart.liquid" ? CreateCustomTemplate("[custom]", suspends) : template);

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Home/Index.liquid", new TemplateContext());

        Assert.Equal("[ViewStart2][custom][View]", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderViewStartsReplacedByCustomTemplatesWhenTheViewIsRewritten()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{{ 1 | plus: 2 }}");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart]");

        // The view is composed with the custom template before the callback receives it.
        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
            path == "_ViewStart.liquid"
                ? CreateCustomTemplate("[custom]", suspends: false)
                : new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4)).VisitTemplate(template));

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("[custom]5", sw.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShouldApplyTheLayoutSetByACustomViewStart(bool suspends)
    {
        _mockFileProvider.Add("Views/Index.liquid", "[View]");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "");
        _mockFileProvider.Add("Views/_Layout.liquid", "[Layout]{% renderbody %}[Footer]");

        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
            path == "_ViewStart.liquid" ? CreateCustomTemplate("[custom]", suspends, layout: "_Layout") : template);

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("[Layout][custom][View][Footer]", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyLayoutsWhenTemplatesAreWrappedInCustomTemplates()
    {
        _mockFileProvider.Add("Views/Index.liquid", "[View{{ title }}]");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "{% layout '_Layout' %}{% assign title = '!' %}[ViewStart]");
        _mockFileProvider.Add("Views/_Layout.liquid", "{% layout '_Outer' %}[Layout]{% renderbody %}");
        _mockFileProvider.Add("Views/_Outer.liquid", "[Outer]{% renderbody %}[Footer]");

        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) => new CustomTemplate(template.RenderAsync));

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("[Outer][Layout][ViewStart][View!][Footer]", sw.ToString());
    }

    [Theory]
    [InlineData("break")]
    [InlineData("continue")]
    public async Task InterruptInViewShouldEndTheViewAndKeepItsLayout(string tag)
    {
        _mockFileProvider.Add("Views/Index.liquid", "[View]{% " + tag + " %}skipped");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "{% layout '_Layout' %}{% " + tag + " %}skipped");
        _mockFileProvider.Add("Views/_Layout.liquid", "[Layout]{% renderbody %}[Footer]{% " + tag + " %}skipped");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("[Layout][View][Footer]", sw.ToString());
    }

    [Theory]
    [InlineData("break")]
    [InlineData("continue")]
    public async Task InterruptInPartialShouldOnlyEndThePartial(string tag)
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% for i in (1..2) %}{{ i }}{% partial 'Item' %}|{% endfor %}");
        _mockFileProvider.Add("Partials/Item.liquid", "[Partial]{% " + tag + " %}skipped");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("1[Partial]|2[Partial]|", sw.ToString());
    }

    [Theory]
    [InlineData("break")]
    [InlineData("continue")]
    public async Task PendingInterruptsOfAPartialShouldNotReachTheView(string tag)
    {
        // An include over an array stacks an interrupt per item that reaches one, and only the last is its completion.
        _mockFileProvider.Add("Partials/Interrupt.liquid", "x{% " + tag + " %}");
        _mockFileProvider.Add("Partials/Item.liquid", "{% assign items = 'a,b,c' | split: ',' %}{% include 'Interrupt' for items %}skipped");
        _mockFileProvider.Add("Views/Index.liquid", "{% partial 'Item' %}|{% for i in (1..3) %}[{{ i }}]{% endfor %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext(_options.TemplateOptions));

        Assert.Equal("xxx|[1][2][3]", sw.ToString());
    }

    // The expected results are the ones of the render tag in the Liquid gem.
    [Theory]
    [InlineData("{% for j in (1..4) %}{% partial 'Loop' %}{% include 'Interrupt' for items %}{% endfor %}|", "<123>xxx<123><123><123>xxx")]
    [InlineData("{% for j in (1..4) %}{% partial 'Loop' %}{% for i in (1..1) %}{% include 'Interrupt' for items %}{% endfor %}{% endfor %}|", "<123>xxx<123><123>xxx<123>|")]
    public async Task PendingInterruptsOfTheViewShouldNotReachThePartial(string source, string expected)
    {
        // The iterations that start with a pending interrupt still render their first tag, which is the partial.
        _mockFileProvider.Add("Partials/Interrupt.liquid", "x{% continue %}");
        _mockFileProvider.Add("Partials/Loop.liquid", "<{% for i in (1..3) %}{{ i }}{% endfor %}>");
        _mockFileProvider.Add("Views/Index.liquid", "{% assign items = 'a,b,c' | split: ',' %}" + source);

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext(_options.TemplateOptions));

        Assert.Equal(expected, sw.ToString());
    }

    [Fact]
    public async Task ShouldIncludePartialsUsingSpecifiFileProvider()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello {% partial 'world' %}");
        _mockFileProvider.Add("Partials/World.liquid", "World");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("Hello World", sw.ToString());
    }

    [Fact]
    public async Task ShouldIncludePartialsWithArguments()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello {% partial 'world', x: 1 %}");
        _mockFileProvider.Add("Partials/World.liquid", "World {{ x }}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("Hello World 1", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyLayout()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", "A {% renderbody %} B");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("A Hi B", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderSection()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% section s %}S1{% endsection %}A {% rendersection s %} B");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("A S1 B", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderSectionInLayout()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi{% section s %}S1{% endsection %}");
        _mockFileProvider.Add("Views/_Layout.liquid", "A {% rendersection s %} {% renderbody %} B");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("A S1 Hi B", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyNestedLayouts()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Inner' %}Hi");
        _mockFileProvider.Add("Views/_Inner.liquid", "{% layout '_Middle' %}INNER [{% renderbody %}]");
        _mockFileProvider.Add("Views/_Middle.liquid", "{% layout '_Outer' %}MIDDLE [{% renderbody %}]");
        _mockFileProvider.Add("Views/_Outer.liquid", "OUTER [{% renderbody %}]");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("OUTER [MIDDLE [INNER [Hi]]]", sw.ToString());
    }

    [Fact]
    public async Task ShouldRenderSectionsInNestedLayouts()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Inner' %}Hi{% section view %}V{% endsection %}");
        _mockFileProvider.Add("Views/_Inner.liquid", "{% layout '_Outer' %}{% section inner %}I{% endsection %}<{% rendersection view %}{% renderbody %}>");
        _mockFileProvider.Add("Views/_Outer.liquid", "{% rendersection view %}{% rendersection inner %}{% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("VI<VHi>", sw.ToString());
    }

    [Fact]
    public async Task ShouldResolveNestedLayoutFromTheLayoutLocation()
    {
        // '_Outer' is looked up from the folder of '_Inner', not from the folder of the view.
        _mockFileProvider.Add("Views/Home/Index.liquid", "{% layout 'Layouts/_Inner' %}Hi");
        _mockFileProvider.Add("Views/Home/_Outer.liquid", "WRONG [{% renderbody %}]");
        _mockFileProvider.Add("Views/Layouts/_Inner.liquid", "{% layout '_Outer' %}INNER [{% renderbody %}]");
        _mockFileProvider.Add("Views/Layouts/_Outer.liquid", "OUTER [{% renderbody %}]");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Home/Index.liquid", new TemplateContext());

        Assert.Equal("OUTER [INNER [Hi]]", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyConditionalNestedLayout()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Inner' %}Hi");
        _mockFileProvider.Add("Views/_Inner.liquid", "{% if nested %}{% layout '_Outer' %}{% endif %}INNER [{% renderbody %}]");
        _mockFileProvider.Add("Views/_Outer.liquid", "OUTER [{% renderbody %}]");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        Assert.Equal("INNER [Hi]", sw.ToString());

        var context = new TemplateContext();
        context.SetValue("nested", true);
        sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", context);
        Assert.Equal("OUTER [INNER [Hi]]", sw.ToString());
    }

    [Fact]
    public async Task ShouldShareVariablesAcrossNestedLayouts()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Inner' %}{% assign title = 'T' %}Hi");
        _mockFileProvider.Add("Views/_Inner.liquid", "{% layout '_Outer' %}{% assign subtitle = 'S' %}{{ title }}[{% renderbody %}]");
        _mockFileProvider.Add("Views/_Outer.liquid", "{{ title }}{{ subtitle }}[{% renderbody %}]");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());

        Assert.Equal("TS[T[Hi]]", sw.ToString());
    }

    [Theory]
    [InlineData("{% layout '_Layout' %}")]
    [InlineData("{% layout '_Other' %}")]
    public async Task ShouldThrowOnCircularLayouts(string layoutTag)
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", layoutTag + "[{% renderbody %}]");
        _mockFileProvider.Add("Views/_Other.liquid", "{% layout '_Layout' %}({% renderbody %})");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Renderer.RenderViewAsync(new StringWriter(), "Index.liquid", new TemplateContext()));

        Assert.Contains("_Layout.liquid", exception.Message);
    }

    [Fact]
    public async Task ShouldNotReuseLayoutOfPreviousViewWithSameContext()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/Other.liquid", "Other");
        _mockFileProvider.Add("Views/_Layout.liquid", "A {% renderbody %} B");

        var context = new TemplateContext();
        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", context);
        Assert.Equal("A Hi B", sw.ToString());

        sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Other.liquid", context);
        Assert.Equal("Other", sw.ToString());
    }

    [Fact]
    public async Task ShouldFindLayoutWithoutExtensionInSharedFolder()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/Shared/_Layout.liquid", "SHARED {% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("SHARED Hi", sw.ToString());
    }

    [Fact]
    public async Task ShouldFindLayoutWithoutExtensionInViewsFolder()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", "LOCAL {% renderbody %}");
        _mockFileProvider.Add("Views/Shared/_Layout.liquid", "SHARED {% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("LOCAL Hi", sw.ToString());
    }

    [Fact]
    public async Task ShouldFindLayoutWithExtensionInViewsFolder()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout.liquid' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", "LOCAL {% renderbody %}");
        _mockFileProvider.Add("Views/Shared/_Layout.liquid", "SHARED {% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("LOCAL Hi", sw.ToString());
    }

    [Fact]
    public async Task ShouldNotFindLayoutWithExtensionInSharedFolder()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout.liquid' %}Hi");
        _mockFileProvider.Add("Views/Shared/_Layout.liquid", "SHARED {% renderbody %}");

        // A layout with an extension is only looked up relative to the view.
        var exception = await Assert.ThrowsAsync<FileNotFoundException>(
            () => Renderer.RenderViewAsync(new StringWriter(), "Index.liquid", new TemplateContext()));

        Assert.Equal("_Layout.liquid", exception.FileName);
    }

    [Fact]
    public async Task ShouldFindLayoutWithoutExtensionInParentFolder()
    {
        _mockFileProvider.Add("Views/Folder/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/_Layout.liquid", "PARENT {% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Folder/Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("PARENT Hi", sw.ToString());
    }

    [Fact]
    public async Task ShouldFindLayoutWithoutExtensionInLocalFolder()
    {
        _mockFileProvider.Add("Views/Folder/Index.liquid", "{% layout '_Layout' %}Hi");
        _mockFileProvider.Add("Views/Folder/_Layout.liquid", "PARENT {% renderbody %}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Folder/Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("PARENT Hi", sw.ToString());
    }

    [Fact]
    public async Task ShouldNotIncludeViewStartInLayout()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}[View]");
        _mockFileProvider.Add("Views/_Layout.liquid", "[Layout]{% renderbody %}");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart]");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();
        Assert.Equal("[Layout][ViewStart][View]", sw.ToString());
    }

    [Fact]
    public async Task ShouldInvokeRenderingViewAsync()
    {
        _options.RenderingViewAsync = (view, context) => { context.SetValue("custom", "hello"); return default; };

        _mockFileProvider.Add("Views/Index.liquid", "{{ custom }}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        _options.RenderingViewAsync = null;

        Assert.Equal("hello", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyViewStartLayoutsRecursively()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello World");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "Viewstart 1 {% layout '_layout1.liquid' %}");
        _mockFileProvider.Add("Views/_Layout1.liquid", "Layout 1: {% renderbody %}");

        _mockFileProvider.Add("Views/Home/Index.liquid", "Home Hello World");
        _mockFileProvider.Add("Views/Home/_ViewStart.liquid", "ViewStart 2 {% layout '_layout2.liquid' %}");
        _mockFileProvider.Add("Views/Home/_Layout2.liquid", "Layout 2: {% renderbody %}");


        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Home/Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("Layout 2: Viewstart 1 ViewStart 2 Home Hello World", sw.ToString());
    }

    [Fact]
    public async Task LayoutShouldBeAbleToIncludeVarsFromViewStart()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}[View]{%- assign subtitle = '[SUBTITLE]' -%}");
        _mockFileProvider.Add("Views/_Layout.liquid", "{{title}}{{subtitle}}{% renderbody %}");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "[ViewStart]{%- assign title = '[TITLE]' -%}");

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("[TITLE][SUBTITLE][ViewStart][View]", sw.ToString());
    }

    [Fact]
    public async Task RenderViewOnlyAsyncStream_LargePropertyValue_Nested_SmallBuffer_BiggerThan128LengthString()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}{% section bigboy %}{{BigString}}{% endsection %} ");
        _mockFileProvider.Add("Views/_Layout.liquid", "{% rendersection bigboy %}");

        await using var sw = new StreamWriter(new NoSyncStream(), bufferSize: 10);
        var template = new TemplateContext(new { BigString = new string(Enumerable.Range(0, 129).Select(x => 'b').ToArray()) });
        await Renderer.RenderViewAsync(sw, "Index.liquid", template);
#if NET8_0_OR_GREATER
        await sw.FlushAsync(TestContext.Current.CancellationToken);
#else
        await sw.FlushAsync();
#endif
    }

    [Fact]
    public async Task RenderViewOnlyAsyncStream_LargePropertyValue_Nested()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% layout '_Layout' %}{% section bigboy %}{{BigString}}{% endsection %} ");
        _mockFileProvider.Add("Views/_Layout.liquid", "{% rendersection bigboy %}");

        await using var sw = new StreamWriter(new NoSyncStream());
        var template = new TemplateContext(new { BigString = new string(Enumerable.Range(0, 1500).Select(_ => 'b').ToArray()) });
        await Renderer.RenderViewAsync(sw, "Index.liquid", template);
#if NET8_0_OR_GREATER
        await sw.FlushAsync(TestContext.Current.CancellationToken);
#else
        await sw.FlushAsync();
#endif
    }

    [Fact]
    public async Task RenderViewOnlyAsyncStream_LargePropertyValue_SmallOutputBuffer()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{{ BigString }}");

        var options = new TemplateOptionsBuilder().WithOutputBufferSize(16).Build();

        await using var sw = new StreamWriter(new NoSyncStream(), bufferSize: 10);
        var template = new TemplateContext(new { BigString = new string('b', 4096) }, options);
        await Renderer.RenderViewAsync(sw, "Index.liquid", template);
#if NET8_0_OR_GREATER
        await sw.FlushAsync(TestContext.Current.CancellationToken);
#else
        await sw.FlushAsync();
#endif
    }

    [Fact]
    public async Task ShouldApplyTemplateParsedCallback()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{{ 1 | plus: 2 }}");

        // Use a visitor to replace 2 with 4
        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
        {
            var visitor = new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4));
            return visitor.VisitTemplate(template);
        });

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("5", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyTemplateParsedCallbackToNestedTemplates()
    {
        _mockFileProvider.Add("Views/Index.liquid", "{% partial 'world' %}");
        _mockFileProvider.Add("Partials/World.liquid", "{{ 1 | plus: 2 }}");

        // Use a visitor to replace 2 with 4
        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
        {
            var visitor = new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4));
            return visitor.VisitTemplate(template);
        });

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("5", sw.ToString());
    }

    [Fact]
    public async Task ShouldApplyTemplateParsedCallbackToViewStarts()
    {
        _mockFileProvider.Add("Views/Index.liquid", "Hello");
        _mockFileProvider.Add("Views/_ViewStart.liquid", "{{ 1 | plus: 2 }} ");

        // Use a visitor to replace 2 with 4
        _options.TemplateOptionsBuilder.WithTemplateParsed((path, template) =>
        {
            var visitor = new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4));
            return visitor.VisitTemplate(template);
        });

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        await sw.FlushAsync();

        Assert.Equal("5 Hello", sw.ToString());
    }

    [Fact]
    public async Task ShouldLoadViewsPartialsViewStartsAndLayoutsAsynchronously()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("Home/Index.liquid", "{% layout '_Layout' %}View {% partial 'Part' %}")
            .Add("_ViewStart.liquid", "Root ")
            .Add("Home/_ViewStart.liquid", "Home ")
            .Add("Home/_Layout.liquid", "Layout [{% renderbody %}]")
            .Add("Part.liquid", "Partial");
        var options = CreateAsyncOptions(sourceLoader);
        var renderer = new FluidViewRenderer(options);
        var writer = new StringWriter();

        await renderer.RenderViewAsync(writer, "Home/Index.liquid", new TemplateContext());

        Assert.Equal("Layout [Root Home View Partial]", writer.ToString());
        Assert.Equal(1, sourceLoader.GetReadCount("Home/Index.liquid"));
        Assert.Equal(1, sourceLoader.GetReadCount("_ViewStart.liquid"));
        Assert.Equal(1, sourceLoader.GetReadCount("Home/_ViewStart.liquid"));
        Assert.Equal(1, sourceLoader.GetReadCount("Home/_Layout.liquid"));
        Assert.Equal(1, sourceLoader.GetReadCount("Part.liquid"));
    }

    [Fact]
    public async Task ShouldReuseAndInvalidateAsynchronouslyLoadedViews()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("Index.liquid", "first");
        var renderer = new FluidViewRenderer(CreateAsyncOptions(sourceLoader));

        var first = new StringWriter();
        await renderer.RenderViewAsync(first, "Index.liquid", new TemplateContext());

        var cached = new StringWriter();
        await renderer.RenderViewAsync(cached, "Index.liquid", new TemplateContext());

        sourceLoader.Add("Index.liquid", "second");

        var updated = new StringWriter();
        await renderer.RenderViewAsync(updated, "Index.liquid", new TemplateContext());

        Assert.Equal("first", first.ToString());
        Assert.Equal("first", cached.ToString());
        Assert.Equal("second", updated.ToString());
        Assert.Equal(2, sourceLoader.GetReadCount("Index.liquid"));
    }

    [Fact]
    public async Task ViewsFileProvider_ShouldNotReplacePartialsFileProvider()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("Index.liquid", "View {% partial 'Part' %}");
        var partialsFileProvider = new MockFileProvider()
            .Add("Part.liquid", "Partial");
        var options = new FluidViewEngineOptions
        {
            ViewsFileProvider = sourceLoader,
            PartialsFileProvider = partialsFileProvider
        };
        var renderer = new FluidViewRenderer(options);
        var writer = new StringWriter();

        await renderer.RenderViewAsync(writer, "Index.liquid", new TemplateContext());

        Assert.Equal("View Partial", writer.ToString());
    }

    [Fact]
    public async Task PartialsFileProvider_ShouldFallBackToViewsFileProvider()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("Index.liquid", "View {% include 'Part' %}")
            .Add("Part.liquid", "Partial");
        var options = new FluidViewEngineOptions
        {
            ViewsFileProvider = sourceLoader
        };
        var renderer = new FluidViewRenderer(options);
        var writer = new StringWriter();

        await renderer.RenderViewAsync(
            writer,
            "Index.liquid",
            new TemplateContext(options.TemplateOptions));

        Assert.Equal("View Partial", writer.ToString());
    }

    [Fact]
    public async Task DisabledChangeTracking_ShouldStillIsolateViewStartCacheKeys()
    {
        var lastModified = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sourceLoader = new DelegateTemplateFileProvider(async (path, context, cancellationToken) =>
        {
            await Task.Yield();
            path = path.Replace('\\', '/').TrimStart('/');

            if (path == "Home/Index.liquid")
            {
                return new TemplateSourceInfo(
                    lastModified,
                    _ => new ValueTask<Stream>(
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes("View"))),
                    cacheKey: "shared-view");
            }

            if (path == "Home/_ViewStart.liquid")
            {
                var tenant = context.GetValue("tenant").ToStringValue(context);
                return new TemplateSourceInfo(
                    lastModified,
                    _ => new ValueTask<Stream>(
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes(tenant + " "))),
                    cacheKey: tenant + ":view-start");
            }

            return null;
        });
        var options = new FluidViewEngineOptions
        {
            ViewsFileProvider = sourceLoader,
            TrackFileChanges = false
        };
        var renderer = new FluidViewRenderer(options);

        var tenantAWriter = new StringWriter();
        var tenantAContext = new TemplateContext(options.TemplateOptions).SetValue("tenant", "A");
        await renderer.RenderViewAsync(tenantAWriter, "Home/Index.liquid", tenantAContext);

        var tenantBWriter = new StringWriter();
        var tenantBContext = new TemplateContext(options.TemplateOptions).SetValue("tenant", "B");
        await renderer.RenderViewAsync(tenantBWriter, "Home/Index.liquid", tenantBContext);

        Assert.Equal("A View", tenantAWriter.ToString());
        Assert.Equal("B View", tenantBWriter.ToString());
    }

    [Fact]
    public async Task ShouldReevaluateAsyncLayoutLocations()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("Home/Index.liquid", "{% layout '_Layout' %}View")
            .Add("Shared/_Layout.liquid", "Shared [{% renderbody %}]");
        var options = CreateAsyncOptions(sourceLoader);
        var renderer = new FluidViewRenderer(options);
        var first = new StringWriter();

        await renderer.RenderViewAsync(first, "Home/Index.liquid", new TemplateContext());

        sourceLoader.Add("Home/_Layout.liquid", "Local [{% renderbody %}]");

        var second = new StringWriter();
        await renderer.RenderViewAsync(second, "Home/Index.liquid", new TemplateContext());

        Assert.Equal("Shared [View]", first.ToString());
        Assert.Equal("Local [View]", second.ToString());
    }

    private static FluidViewEngineOptions CreateAsyncOptions(AsyncTemplateFileProvider sourceLoader)
    {
        var options = new FluidViewEngineOptions
        {
            ViewsFileProvider = sourceLoader,
            PartialsFileProvider = sourceLoader
        };
        options.LayoutsLocationFormats.Add("/Shared/{0}" + Constants.ViewExtension);
        return options;
    }

    [Fact]
    public async Task CompositeFluidTemplateShouldRenderUsingStatementsNotTemplates()
    {
        // This test verifies that CompositeFluidTemplate renders using its Statements property
        // rather than iterating through the Templates property, which is important for
        // consistency with FluidTemplate and for ensuring altered statements are rendered.

        // Create a simple composite template
        var parser = new FluidParser();
        var template1 = parser.Parse("{{ 1 | plus: 2 }}");
        var template2 = parser.Parse(" World");

        var composite = new Parser.CompositeFluidTemplate(template1, template2);

        // Render it normally - should output "3 World"
        var sw = new StringWriter();
        await composite.RenderAsync(sw, System.Text.Encodings.Web.HtmlEncoder.Default, new TemplateContext());
        Assert.Equal("3 World", sw.ToString());

        // Now apply a visitor that alters the statements
        var visitor = new Visitors.ReplaceTwosVisitor(Values.NumberValue.Create(4));
        var altered = visitor.VisitTemplate(composite);

        // The visitor should return a new template with altered statements
        var sw2 = new StringWriter();
        await altered.RenderAsync(sw2, System.Text.Encodings.Web.HtmlEncoder.Default, new TemplateContext());

        // Should output "5 World" - the '2' has been replaced with '4', so 1+4=5
        Assert.Equal("5 World", sw2.ToString());
    }

    [Theory]
    [InlineData("Missing.liquid", "The view 'Missing.liquid' was not found.", "Missing.liquid")]
    [InlineData("WithLayout.liquid", "The layout '_Missing' was not found.", "_Missing")]
    [InlineData("WithPartial.liquid", "The partial 'Missing.liquid' was not found.", "Missing.liquid")]
    public async Task MissingTemplatesShouldThrowByDefault(string view, string message, string path)
    {
        _mockFileProvider.Add("Views/WithLayout.liquid", "{% layout '_Missing' %}Body");
        _mockFileProvider.Add("Views/WithPartial.liquid", "A{% partial 'Missing' %}B");

        var exception = await Assert.ThrowsAsync<FileNotFoundException>(
            () => Renderer.RenderViewAsync(new StringWriter(), view, new TemplateContext()));

        Assert.Equal(message, exception.Message);
        Assert.Equal(path, exception.FileName);
    }

    [Fact]
    public async Task TemplateNotFoundShouldRenderInPlaceOfMissingTemplates()
    {
        _mockFileProvider.Add("Views/WithPartial.liquid", "A{% partial 'Missing' %}B");
        _mockFileProvider.Add("Views/WithLayout.liquid", "{% layout '_Missing' %}Body");

        _options.TemplateNotFound = (path, kind, output, context) =>
        {
            output.Write($"[{kind} {path}]");

            if (kind == ViewTemplateKind.Layout)
            {
                output.Write(context.AmbientValues[Constants.BodyIndex] as string);
            }

            return default;
        };

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Missing.liquid", new TemplateContext());
        Assert.Equal("[View Missing.liquid]", sw.ToString());

        sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "WithPartial.liquid", new TemplateContext());
        Assert.Equal("A[Partial Missing.liquid]B", sw.ToString());

        sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "WithLayout.liquid", new TemplateContext());
        Assert.Equal("[Layout _Missing]Body", sw.ToString());
    }

    [Fact]
    public async Task TemplateNotFoundShouldNotBeCached()
    {
        _options.TemplateNotFound = (path, kind, output, context) =>
        {
            output.Write("missing");
            return default;
        };

        var sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        Assert.Equal("missing", sw.ToString());

        _mockFileProvider.Add("Views/Index.liquid", "Hello World");

        sw = new StringWriter();
        await Renderer.RenderViewAsync(sw, "Index.liquid", new TemplateContext());
        Assert.Equal("Hello World", sw.ToString());
    }
}
