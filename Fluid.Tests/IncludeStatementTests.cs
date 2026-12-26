using Fluid.Ast;
using Fluid.Parser;
using Fluid.Tests.Mocks;
using Fluid.Values;
using Microsoft.Extensions.FileProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests;

public class IncludeStatementTests
{
    private static FluidParser _parser = new FluidParser();

    [Fact]
    public async Task IncludeStatement_ShouldThrowFileNotFoundException_IfTheFileProviderIsNotPresent()
    {
        var expression = new LiteralExpression(StringValue.Create("_Partial.liquid"));
        var sw = new StringWriter();

        try
        {
            await new IncludeStatement(_parser, expression).WriteToAsync(sw, HtmlEncoder.Default, new TemplateContext());
            Assert.True(false);
        }
        catch (FileNotFoundException)
        {
            return;
        }

        Assert.True(false);
    }

    [Fact]
    public async Task IncludeStatement_ShouldReportResolvedPath_WhenIncludedTemplateCannotBeParsed()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("invalid.liquid", "{% if true %}");

        var context = new TemplateContext(new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build());
        var template = _parser.Parse("{% include 'invalid' %}");

        var exception = await Assert.ThrowsAsync<ParseException>(
            () => template.RenderAsync(context).AsTask());

        Assert.Contains("invalid.liquid", exception.Message);
        Assert.Contains("'{% endif %}' was expected", exception.Message);
        Assert.Contains("Source:\n{% if true %}", exception.Message);
        Assert.Equal("{% if true %}", exception.TemplateSource);
        Assert.Equal(13, exception.Position.Value.Offset);
        var inner = Assert.IsType<ParseException>(exception.InnerException);
        Assert.Equal(exception.TemplateSource, inner.TemplateSource);
        Assert.Equal(exception.Position, inner.Position);
    }

    [Fact]
    public async Task IncludeStatement_ShouldNotReportRootedTemplatePath_WhenIncludedTemplateCannotBeParsed()
    {
        const string templatePath = "/Users/alice/templates/invalid";
        var fileProvider = new MockFileProvider();
        fileProvider.Add($"{templatePath}.liquid", "{% if true %}");

        var context = new TemplateContext(new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build());
        var template = _parser.Parse($"{{% include '{templatePath}' %}}");

        var exception = await Assert.ThrowsAsync<ParseException>(
            () => template.RenderAsync(context).AsTask());

        Assert.Contains("template 'invalid.liquid'", exception.Message);
        Assert.DoesNotContain("/Users/alice/templates", exception.Message);
    }

    [Theory]
    [InlineData("include")]
    [InlineData("render")]
    public async Task LoadedTemplateParseExceptionPreservesUnknownTagMetadata(string tag)
    {
        const string source = "hello\n{% assing a = 1 %}";
        var fileProvider = new MockFileProvider();
        fileProvider.Add("invalid.liquid", source);
        var context = new TemplateContext(new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build());
        var template = _parser.Parse($"{{% {tag} 'invalid' %}}");

        var exception = await Assert.ThrowsAsync<ParseException>(
            () => template.RenderAsync(context).AsTask());

        Assert.Contains("template 'invalid.liquid'", exception.Message);
        Assert.Equal(source, exception.TemplateSource);
        Assert.Equal(15, exception.Position.Value.Offset);
        Assert.Equal(2, exception.Position.Value.Line);
        Assert.Equal(10, exception.Position.Value.Column);
        var inner = Assert.IsType<ParseException>(exception.InnerException);
        Assert.Equal(exception.Position, inner.Position);
        Assert.Equal(source, inner.TemplateSource);
    }

    [Fact]
    public async Task IncludeStatement_ShouldLoadPartial_IfThePartialsFolderExist()
    {

        var expression = new LiteralExpression(StringValue.Create("_Partial.liquid"));
        var sw = new StringWriter();

        var fileProvider = new MockFileProvider();
        fileProvider.Add("_Partial.liquid", @"{{ 'Partial Content' }}
Partials: '{{ Partials }}'
color: '{{ color }}'
shape: '{{ shape }}'");

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        var context = new TemplateContext(options);
        var expectedResult = @"Partial Content
Partials: ''
color: ''
shape: ''";

        await new IncludeStatement(_parser, expression).WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal(expectedResult, sw.ToString());
    }

    [Fact]
    public async Task IncludeStatement_ShouldLoadCorrectTemplate_IfTheMemberExpressionValueChanges()
    {
        var expression = new MemberExpression(new IdentifierSegment("Firstname"));
        var sw = new StringWriter();

        var fileProvider = new MockFileProvider();
        fileProvider.Add("_First.liquid", @"{{ 'Partial Content One' }}
Partials_One: '{{ Partials }}'
color_One: '{{ color }}'
shape_One: '{{ shape }}'");

        fileProvider.Add("_Second.liquid", @"{{ 'Partial Content Two' }}
Partials_Two: '{{ Partials }}'
color_Two: '{{ color }}'
shape_Two: '{{ shape }}'");

        var model = new Domain.Person { Firstname = "_First.liquid" };

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        var context = new TemplateContext(model, options);
        var expectedResultFirstCall = @"Partial Content One
Partials_One: ''
color_One: ''
shape_One: ''";

        var expectedResultSecondCall = @"Partial Content Two
Partials_Two: ''
color_Two: ''
shape_Two: ''";

        var include = new IncludeStatement(_parser, expression);

        await include.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal(expectedResultFirstCall, sw.ToString());

        model.Firstname = "_Second.liquid";
        sw = new StringWriter();

        await include.WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal(expectedResultSecondCall, sw.ToString());
    }

    [Fact]
    public async Task IncludeStatement_WithInlinevariableAssignment_ShouldBeEvaluated()
    {
        var expression = new LiteralExpression(StringValue.Create("_Partial.liquid"));
        var assignStatements = new List<AssignStatement>
        {
            new AssignStatement("color", new LiteralExpression(StringValue.Create("blue"))),
            new AssignStatement("shape", new LiteralExpression(StringValue.Create("circle")))
        };
        var sw = new StringWriter();

        var fileProvider = new MockFileProvider();
        fileProvider.Add("_Partial.liquid", @"{{ 'Partial Content' }}
Partials: '{{ Partials }}'
color: '{{ color }}'
shape: '{{ shape }}'");

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        var context = new TemplateContext(options);
        var expectedResult = @"Partial Content
Partials: ''
color: 'blue'
shape: 'circle'";

        await new IncludeStatement(_parser, expression, assignStatements: assignStatements).WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal(expectedResult, sw.ToString());
    }

    [Fact]
    public async Task IncludeStatement_WithTagParams_ShouldBeEvaluated()
    {
        var pathExpression = new LiteralExpression(StringValue.Create("color"));
        var withExpression = new LiteralExpression(StringValue.Create("blue"));
        var sw = new StringWriter();

        var fileProvider = new MockFileProvider();
        fileProvider.Add("color.liquid", @"{{ 'Partial Content' }}
Partials: '{{ Partials }}'
color: '{{ color }}'
shape: '{{ shape }}'");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        var expectedResult = @"Partial Content
Partials: ''
color: 'blue'
shape: ''";

        await new IncludeStatement(_parser, pathExpression, with: withExpression).WriteToAsync(sw, HtmlEncoder.Default, context);

        Assert.Equal(expectedResult, sw.ToString());
    }

    [Fact]
    public async Task IncludeStatement_ShouldLimitRecursion()
    {
        var expression = new LiteralExpression(StringValue.Create("_Partial.liquid"));
        var sw = new StringWriter();

        var fileProvider = new MockFileProvider();
        fileProvider.Add("_Partial.liquid", @"{{ 'Partial Content' }} {% include '_Partial' %}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new IncludeStatement(_parser, expression).WriteToAsync(sw, HtmlEncoder.Default, context).AsTask());
    }

    [Fact]
    public void IncludeTag_With()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });
        _parser.TryParse("{% include 'product' with products[0] %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm ", result);
    }

    [Fact]
    public void IncludeTag_With_Alias()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product_alias.liquid", "Product: {{ product.title }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });
        _parser.TryParse("{% include 'product_alias' with products[0] as product %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm ", result);
    }

    [Fact]
    public void RenderTag_With_Alias()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product_alias.liquid", "Product: {{ product.title }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });
        _parser.TryParse("{% render 'product_alias' with products[0] as product %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm ", result);
    }

    [Fact]
    public void IncludeTag_With_Default_Name()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft 151cm" });
        _parser.TryParse("{% include 'product' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm ", result);
    }

    [Fact]
    public void RenderTag_With_Default_Name()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft 151cm" });
        _parser.TryParse("{% render 'product' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm ", result);
    }

    [Fact]
    public void Increment_Is_Isolated_Between_Renders()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("incr.liquid", "{% increment %}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% increment %}{% increment %}{% render 'incr' %}", out var template, out var error);
        Assert.Null(error);
        var result = template.Render(context);

        Assert.Equal("010", result);
    }

    [Fact]
    public void RenderTagCantUseDynamicName()
    {
        var fileProvider = new MockFileProvider();
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        var result = _parser.TryParse("{% assign name = 'snippet' %}{% render name %}", out var template, out var error);
        Assert.False(result);
        Assert.Contains(ErrorMessages.ExpectedStringRender, error);
    }

    [Fact]
    public void IncludeTag_For_Loop_Has_No_ForLoop()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }} {% if forloop.first %}first{% endif %} {% if forloop.last %}last{% endif %} index:{{ forloop.index }} rindex:{{ forloop.rindex }} rindex0:{{ forloop.rindex0 }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });
        _parser.TryParse("{% include 'product' for products %}", out var template);

        var result = template.Render(context);

        // Like Liquid, include ... for renders the partial for each item but defines no forloop variable.
        Assert.Equal("Product: Draft 151cm   index: rindex: rindex0: Product: Element 155cm   index: rindex: rindex0: ", result);
    }

    [Fact]
    public void RenderTag_For_Loop()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }} {% if forloop.first %}first{% endif %} {% if forloop.last %}last{% endif %} index:{{ forloop.index }} rindex:{{ forloop.rindex }} rindex0:{{ forloop.rindex0 }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });
        _parser.TryParse("{% render 'product' for products %}", out var template);

        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm first  index:1 rindex:2 rindex0:1 Product: Element 155cm  last index:2 rindex:1 rindex0:0 ", result);
    }

    [Fact]
    public void RenderTag_Does_Not_Inherit_Parent_Scope_Variables()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "{{ outer_variable }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft 151cm" });
        _parser.TryParse("{% assign outer_variable = 'should not be visible' %}{% render 'snippet' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("", result);
    }

    [Theory]
    [InlineData("string")]
    [InlineData("textwriter")]
    [InlineData("writer-encoder-context")]
    [InlineData("utf8")]
    [InlineData("output")]
    public async Task RenderTag_Does_Not_Inherit_Parent_Scope_Variables_Without_Isolation(string api)
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "[{{ outer_variable }}{{ counter }}{{ product.title }}]");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft" });
        _parser.TryParse("{% assign outer_variable = 'hidden' %}{% decrement counter %}{% render 'snippet' %}", out var template);

        string result;
        switch (api)
        {
            case "string":
                result = await template.RenderAsync(context, NullEncoder.Default, isolateContext: false);
                break;
            case "textwriter":
                var sw = new StringWriter();
                await template.RenderAsync(sw, context, NullEncoder.Default, isolateContext: false);
                result = sw.ToString();
                break;
            case "writer-encoder-context":
                var sw2 = new StringWriter();
                await template.RenderAsync(sw2, NullEncoder.Default, context);
                result = sw2.ToString();
                break;
            case "utf8":
                var buffer = new System.Buffers.ArrayBufferWriter<byte>();
                await template.RenderAsync(buffer, NullEncoder.Default, context);
                result = System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
                break;
            default:
                var sw3 = new StringWriter();
                await using (var output = new Fluid.Utils.TextWriterFluidOutput(sw3, 256, leaveOpen: true))
                {
                    await template.RenderAsync(output, NullEncoder.Default, context);
                }
                result = sw3.ToString();
                break;
        }

        Assert.Equal("-1[Draft]", result);

        // Without isolation, the assigned variables are still kept in the context for later renders.
        Assert.Equal("hidden", context.GetValue("outer_variable").ToStringValue(context));
    }

    [Fact]
    public async Task Assigned_Variables_Are_Shared_By_Non_Isolated_Renders()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "[{{ outer_variable }}]");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        var view = _parser.Parse("{% assign outer_variable = 'view' %}");
        var layout = _parser.Parse("{{ outer_variable }}{% render 'snippet' %}");

        await view.RenderAsync(context, NullEncoder.Default, isolateContext: false);
        var result = await layout.RenderAsync(context, NullEncoder.Default, isolateContext: false);

        Assert.Equal("view[]", result);
    }

    [Fact]
    public void IncludeTag_Does_Inherit_Parent_Scope_Variables()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "{{ outer_variable }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft 151cm" });
        _parser.TryParse("{% assign outer_variable = 'should be visible' %}{% include 'snippet' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("should be visible", result);
    }

    [Fact]
    public void RenderTag_Inherits_Global_Scope_Variables()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "{{ global_variable }}");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithGlobalValue("global_variable", StringValue.Create("global value"))
            .Build();
        var context = new TemplateContext(options);
        context.SetValue("product", new { title = "Draft 151cm" });
        _parser.TryParse("{% render 'snippet' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("global value", result);
    }

    [Fact]
    public async Task IncludeTag_Cache_Is_ThreadSafe()
    {
        var templates = "abcdefg".Select(x => new string(x, 10)).ToArray();

        var fileProvider = new MockFileProvider();

        foreach (var t in templates)
        {
            fileProvider.Add($"{t[0]}.liquid", t);
        }

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        _parser.TryParse("{%- include file -%}", out var template);

        var stopped = false;

        var tasks = templates.Select(x => Task.Run(() =>
        {
            while (!stopped)
            {
                var context = new TemplateContext(options);
                context.SetValue("file", x[0]);
                var result = template.Render(context);

                Assert.Equal(x, result);
            }
        })).ToArray();

        await Task.Delay(1000, TestContext.Current.CancellationToken);

        stopped = true;
        Task.WaitAll(tasks, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IncludeTag_Caches_Template(bool useExtension)
    {
        // Ensure the cache works even when the file extension is not set
        var fileProvider = new MockFileProvider();
        fileProvider.Add("a.liquid", "AAAA");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        IFluidTemplate template = null;

        if (useExtension)
        {
            _parser.TryParse("""
            {%- include 'a.liquid' -%}
            """, out template);
        }
        else
        {
            _parser.TryParse("""
            {%- include 'a' -%}
            """, out template);
        }

        var result = template.Render(context);

        Assert.Equal("AAAA", result);

        // Update the content of the file
        fileProvider.Add("a.liquid", "BBBB");
        result = template.Render(context);

        // The previously cached template should be used
        Assert.Equal("AAAA", result);
    }

    [Fact]
    public void IncludeTag_Caches_ParsedTemplate()
    {
        var templates = new Dictionary<string, string>
        {
            ["a.liquid"] = "content1",
            ["folder/a.liquid"] = "content2",
            ["folder/b.liquid"] = "content3",
            ["folder/c.liquid"] = "content4",
            ["folder/other/d.liquid"] = "content5",
            ["b.liquid"] = "content6",
            ["c.liquid"] = "content7",
            ["d.liquid"] = "content8",
        };

        var tempPath = Path.Combine(Path.GetTempPath(), "FluidTests", Path.GetRandomFileName());
        Directory.CreateDirectory(tempPath);

        var fileProvider = new PhysicalFileProvider(tempPath);

        WriteFilesContent(templates, tempPath);

        var fileInfos = templates.ToDictionary(t => t.Key, t => fileProvider.GetFileInfo(t.Key));

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        _parser.TryParse("{%- include file -%}", out var template);

        // The first time a template is included it will be read from the file provider
        foreach (var t in templates)
        {
            var f = fileProvider.GetFileInfo(t.Key);

            var context = new TemplateContext(options);
            context.SetValue("file", t.Key);
            var result = template.Render(context);

            Assert.Equal(t.Value, result);

            Assert.True(options.TemplateCache.TryGetTemplate(t.Key, f.LastModified, out var cachedTemplate));
        }

        // The next time a template is included it should not be accessed from the file provider but cached instead
        foreach (var t in templates)
        {
            var f = fileProvider.GetFileInfo(t.Key);

            options.TemplateCache.SetTemplate(t.Key, f.LastModified, new MockFluidTemplate(t.Key));

            var context = new TemplateContext(options);
            context.SetValue("file", t.Key);
            var result = template.Render(context);

            Assert.Equal(t.Key, result);
        }

        var now = DateTimeOffset.UtcNow;

        Thread.Sleep(500);

        // Update the files so they are accessed again
        WriteFilesContent(templates, tempPath);

        Thread.Sleep(1000); // Wait for the file provider to update the last modified date

        // Assert that all files have their last modified date updated
        foreach (var t in templates)
        {
            var f = fileProvider.GetFileInfo(t.Key);

            Assert.True(f.Exists);
            Assert.True(f.LastModified > now, $"File {t.Key} was not updated.");
        }

        // If the attributes have changed then the template should be reloaded
        foreach (var t in templates)
        {
            var f = fileProvider.GetFileInfo(t.Key);

            var context = new TemplateContext(options);
            context.SetValue("file", t.Key);
            var result = template.Render(context);

            Assert.Equal(t.Value, result);
        }

        static void WriteFilesContent(Dictionary<string, string> templates, string tempPath)
        {
            foreach (var t in templates)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(tempPath, t.Key)));
                File.WriteAllText(Path.Combine(tempPath, t.Key), t.Value);
            }
        }
    }

    [Fact]
    public void IncludeTag_Caches_DifferentFolders()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), "FluidTests", Path.GetRandomFileName());
        Directory.CreateDirectory(tempPath);

        Directory.CreateDirectory(tempPath + "/this-folder");
        Directory.CreateDirectory(tempPath + "/this-folder/that-folder");

        var fileProvider = new PhysicalFileProvider(tempPath);

        File.WriteAllText(tempPath + "/this-folder/this_file.liquid", "content1");
        File.WriteAllText(tempPath + "/this-folder/that-folder/this_file.liquid", "content2");

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        _parser.TryParse("{%- include file -%}", out var template);

        var context = new TemplateContext(options);
        context.SetValue("file", "this-folder/this_file.liquid");

        Assert.Equal("content1", template.Render(context));

        context.SetValue("file", "this-folder/that-folder/this_file.liquid");

        Assert.Equal("content2", template.Render(context));

        try
        {
            Directory.Delete(tempPath, true);
        }
        catch
        {
            // Ignore any exceptions
        }
    }

    [Fact]
    public void IncludeTag_Caches_HandleFileSystemCasing()
    {
        // We can't rely on the OS to detect if the FS is case sensitive or not. c.f. MacOS
        string file = Path.GetTempPath() + Guid.NewGuid().ToString().ToLower();
        File.CreateText(file).Close();
        bool isCaseInsensitiveFilesystem = File.Exists(file.ToUpper());
        File.Delete(file);

        var tempPath = Path.Combine(Path.GetTempPath(), "FluidTests", Path.GetRandomFileName());
        Directory.CreateDirectory(tempPath);

        var fileProvider = new PhysicalFileProvider(tempPath);

        File.WriteAllText(tempPath + "/this_file.liquid", "content1");
        File.WriteAllText(tempPath + "/This_file.liquid", "content2");

        var options = new TemplateOptionsBuilder().WithFileProvider(new FileProviderTemplateFileProvider(fileProvider)).Build();
        _parser.TryParse("{%- include file -%}", out var template);

        var context = new TemplateContext(options);

        if (isCaseInsensitiveFilesystem)
        {
            // Windows is case insensitive, there should be only one file
            context.SetValue("file", "this_file.liquid");
            Assert.Equal("content2", template.Render(context));
            context.SetValue("file", "THIS_FILE.liquid");
            Assert.Equal("content2", template.Render(context));
        }
        else
        {
            // Linux is case sensitive, this should be a new cache entry
            context.SetValue("file", "this_file.liquid");
            Assert.Equal("content1", template.Render(context));
            context.SetValue("file", "This_file.liquid");
            Assert.Equal("content2", template.Render(context));
        }

        try
        {
            Directory.Delete(tempPath, true);
        }
        catch
        {
            // Ignore any exceptions
        }
    }

    [Theory]
    [InlineData("{% include 'icon' with 'star', class: 'big' %}", "[star big]")]
    [InlineData("{% include 'icon' with 'star' as icon, class: 'big' %}", "[star big]")]
    [InlineData("{% include 'icon' for items, class: 'big' %}", "[a big][b big]")]
    [InlineData("{% include 'icon' for items as icon, class: 'big', x: 1 %}", "[a big][b big]")]
    public void IncludeTag_WithOrFor_And_NamedArguments(string source, string expected)
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("icon.liquid", "[{{ icon }} {{ class }}]");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options).SetValue("items", new[] { "a", "b" });
        Assert.True(_parser.TryParse(source, out var template, out var error), error);

        Assert.Equal(expected, template.Render(context));
    }

    private static readonly (string Path, string Content)[] LiquidPartials =
    [
        ("pn", "[{{ pn }}|{{ forloop.index }}]"),
        ("child", "{{ item }}"),
        ("cyc", "{% cycle 'a', 'b', 'c' %}"),
        ("cycg", "{% cycle 'g': 'a', 'b' %}"),
        ("chg", "{% ifchanged %}{{ v }}{% endifchanged %}"),
        ("brk", "<{% break %}x>"),
        ("cont", "<{% continue %}y>"),
        ("fl2", "{{ forloop.index }}{{ forloop.parentloop.index }}"),
        ("p", "[{{ v }}]"),
        ("incl", "<{% include 'p' %}>"),
        ("incl2", "<{% render 'incl' %}>"),
        ("rendered", "<{% render 'p', v: 1 %}>"),
        ("pb", "{{ pb }}-{{ pb }}{% break %}"),
        ("bc", "{% if bc == 1 %}{% continue %}{% endif %}{% break %}"),
        ("lp", "{% for z in (1..5) %}{{ z }}{% endfor %}{% break %}"),
        ("rp", "{% render 'loop3' %}{% break %}"),
        ("loop3", "{% for z in (1..3) %}{{ z }}{% endfor %}"),
        ("pn2", "[{{ pn2 }}]"),
        ("snippets/pn2", "[{{ pn2 }}]"),
    ];

    private string RenderWithLiquidPartials(string source)
    {
        var fileProvider = new MockFileProvider();
        foreach (var (path, content) in LiquidPartials)
        {
            fileProvider.Add(path + ".liquid", content);
        }

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options)
            .SetValue("a", new[] { 1, 2, 3 })
            .SetValue("empty_a", Array.Empty<int>())
            .SetValue("nested", new[] { new[] { 1, 2 }, new[] { 3 } })
            .SetValue("h", new Dictionary<string, object> { ["k"] = "v" });
        Assert.True(_parser.TryParse(source, out var template, out var error), error);

        return template.Render(context);
    }

    [Theory]
    // Like Liquid, include iterates an array with both with and for, renders any other value once, and defines no forloop.
    [InlineData("{% include 'pn' with a %}|{% include 'pn' for a %}|{% include 'pn' for 5 %}|{% include 'pn' for missing %}|{% include 'pn' with a as x %}", "[1|][2|][3|]|[1|][2|][3|]|[5|]|[|]|[|][|][|]")]
    [InlineData("{% include 'pn' for (1..2) %}|{% assign r = (1..3) %}{% include 'pn' with r %}|{% include 'pn' for r %}", "[1..2|]|[1..3|]|[1..3|]")]
    [InlineData("{% include 'pn' with empty_a %}|{% include 'pn' for empty_a %}|{% include 'pn' with 'str' %}|{% include 'pn' for nested %}", "||[str|]|[12|][3|]")]
    [InlineData("{% include 'pn' for h %}", "[{\"k\"=>\"v\"}|]")]
    // The partial sees the forloop of the enclosing loop.
    [InlineData("{% for i in (1..2) %}{% include 'fl2' for a %}{% endfor %}", "111222")]
    // The value replaces a keyword argument of the same name, even when it is nil.
    [InlineData("{% assign item = 0 %}[{% include 'child' with 5 as item, item: 7 %}]|[{% include 'child' with missing as item, item: 7 %}]|[{% include 'child' for a as item, item: 7 %}]", "[5]|[]|[123]")]
    public void IncludeTag_Iterates_Only_Arrays(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Theory]
    // Like Liquid, a break or continue in a partial isn't consumed by include: it applies to the enclosing loop.
    [InlineData("{% for y in (1..2) %}{{ y }}{% include 'brk' for (1..3) %}after{% endfor %}end", "1<end")]
    [InlineData("{% include 'cont' for (1..3) %}after", "<")]
    [InlineData("{% for y in (1..2) %}{{ y }}{% include 'cont' for (1..2) %}after{% endfor %}end", "1<2<end")]
    [InlineData("{% for x in (1..3) %}{{ x }}{% include 'brk' %}{{ x }}{% endfor %}", "1<")]
    // Every item of an array is rendered, then the interrupt applies.
    [InlineData("{% include 'brk' with a %}after", "<<<")]
    [InlineData("{% for y in (1..2) %}{{ y }}{% include 'brk' for a %}after{% endfor %}end", "1<<<")]
    // render consumes them.
    [InlineData("{% render 'brk' for (1..3) %}|{% render 'brk' %}after", "<<<|<after")]
    public void IncludeTag_Propagates_Break_And_Continue(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Theory]
    // Like Liquid, once an item reaches a break, the next ones render up to their first tag or output.
    [InlineData("{% include 'pb' for a %}", "1-123")]
    [InlineData("{% for y in (1..2) %}{{ y }}{% include 'bc' for a %}!{% endfor %}", "12")]
    // Each break or continue they reach is stacked: those the enclosing loop doesn't consume apply to the loops around it.
    [InlineData("{% for o in (1..3) %}{{ o }}{% for y in (1..2) %}{% include 'brk' for a %}after{% endfor %}|{% endfor %}end", "1<<<")]
    [InlineData("{% for o in (1..2) %}{% if true %}{% include 'brk' for a %}{% endif %}{{ o }}{% endfor %}end", "<<<")]
    [InlineData("{% tablerow o in (1..2) %}{% include 'brk' for a %}{% endtablerow %}end", "<tr class=\"row1\">\n<td class=\"col1\"><<<</td></tr>\n")]
    // A loop consumes one per iteration, which renders up to its first tag or output.
    [InlineData("{% for o in (1..2) %}{{ o }}{% for y in (1..3) %}[{{ y }}{% include 'cont' for a %}after]{% endfor %}|{% endfor %}end", "1[1<<<[2[3|2[1<<<[2[3|end")]
    [InlineData("{% for o in (1..1) %}{% include 'lp' for a %}{% endfor %}end", "1234511end")]
    // render doesn't see them.
    [InlineData("{% for o in (1..1) %}{% include 'rp' for a %}{% endfor %}end", "123123123end")]
    public void IncludeTag_Stacks_One_Interrupt_Per_Item(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Fact]
    public void IncludeTag_Interrupts_Do_Not_Reach_A_Later_Render()
    {
        var fileProvider = new MockFileProvider().Add("brk.liquid", "<{% break %}x>");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options).SetValue("a", new[] { 1, 2, 3 });

        Assert.Equal("<<<", _parser.Parse("{% include 'brk' for a %}after").Render(context));
        Assert.Equal("12", _parser.Parse("{% for i in (1..2) %}{{ i }}{% endfor %}").Render(context));
    }

    [Theory]
    // Like Liquid, without with or for, the partial is rendered with the variable named like it, once for each item of an array.
    [InlineData("{% assign pn2 = '1,2,3' | split: ',' %}{% include 'pn2' %}", "[1][2][3]")]
    [InlineData("{% assign pn2 = a %}{% include 'pn2.liquid' %}|{% include 'pn2', x: 1 %}", "[1][2][3]|[1][2][3]")]
    [InlineData("{% assign pn2 = 'x' %}{% include 'pn2' %}|{% assign pn2 = (1..2) %}{% include 'pn2' %}", "[x]|[1..2]")]
    [InlineData("{% include 'pn2' %}|{% assign pn2 = empty_a %}{% include 'pn2' %}|", "[]||")]
    // The variable replaces a keyword argument of the same name, even when there is none.
    [InlineData("{% include 'pn2', pn2: 'y' %}|{% assign pn2 = 'x' %}{% include 'pn2', pn2: 'y' %}", "[]|[x]")]
    // In a folder, the variable named like the template, snippets/pn2, doesn't exist: pn2 is nil in the partial.
    [InlineData("{% assign pn2 = 'x' %}{% include 'snippets/pn2' %}|{{ pn2 }}", "[]|x")]
    // The items break like with for.
    [InlineData("{% assign pb = a %}{% include 'pb' %}", "1-123")]
    public void IncludeTag_Iterates_The_Variable_Named_Like_The_Partial(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Fact]
    public void IncludeTag_Variable_Named_Like_The_Partial_Is_Not_Undefined()
    {
        // Like Liquid, which doesn't raise when the variable doesn't exist.
        var fileProvider = new MockFileProvider().Add("loop3.liquid", "{% for z in (1..3) %}{{ z }}{% endfor %}");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).WithStrictVariables().Build();
        var context = new TemplateContext(options);

        Assert.Equal("123", _parser.Parse("{% include 'loop3' %}").Render(context));
    }

    [Theory]
    [InlineData("{% include 'loop3' %}")]
    [InlineData("{% include 'loop3.liquid' %}")]
    [InlineData("{% include 'snippets/loop3' %}")]
    [InlineData("{% include 'loop3.html' %}")]
    public void IncludeTag_Variable_Named_Like_The_Partial_Is_Not_Undefined_In_The_Model(string source)
    {
        // Nor when the model doesn't have it.
        var fileProvider = new MockFileProvider()
            .Add("loop3.liquid", "{% for z in (1..3) %}{{ z }}{% endfor %}")
            .Add("snippets/loop3.liquid", "{% for z in (1..3) %}{{ z }}{% endfor %}")
            .Add("loop3.html", "{% for z in (1..3) %}{{ z }}{% endfor %}");
        var strict = new TemplateOptionsBuilder().WithFileProvider(fileProvider).WithStrictVariables().Build();

        Assert.Equal("123", _parser.Parse(source).Render(new TemplateContext(new { Title = "Home" }, strict)));

        var undefined = new List<string>();
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(new { Title = "Home" }, options)
        {
            Undefined = (name, type) =>
            {
                undefined.Add(name);
                return new ValueTask<FluidValue>(NilValue.Instance);
            }
        };

        Assert.Equal("123", _parser.Parse(source).Render(context));
        Assert.Empty(undefined);
    }

    public static TheoryData<string> ModelsWithoutTheMember() => ["object", "dictionary", "enumerable", "custom", "overriding"];

    [Theory]
    [MemberData(nameof(ModelsWithoutTheMember))]
    public void IncludeTag_Variable_Named_Like_The_Partial_Is_Not_Undefined_In_Any_Model(string kind)
    {
        object model = kind switch
        {
            "object" => new { Title = "Home" },
            "dictionary" => new Dictionary<string, object> { ["title"] = "Home" },
            "enumerable" => Enumerable.Range(1, 2).Select(x => x),
            "custom" => new CustomModelValue(new { Title = "Home" }),
            "overriding" => new OverridingModelValue(new { Title = "Home" }),
            _ => throw new ArgumentException(kind)
        };

        var fileProvider = new MockFileProvider().Add("loop3.liquid", "{% for z in (1..3) %}{{ z }}{% endfor %}");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).WithStrictVariables().Build();

        Assert.Equal("123", _parser.Parse("{% include 'loop3' %}").Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void IncludeTag_Members_Missing_In_The_Partial_Are_Still_Undefined()
    {
        var fileProvider = new MockFileProvider().Add("missing.liquid", "{{ nope }}");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).WithStrictVariables().Build();
        var context = new TemplateContext(new { Title = "Home" }, options);

        var exception = Assert.Throws<FluidException>(() => _parser.Parse("{% include 'missing' %}").Render(context));

        Assert.Equal("Undefined variable 'nope'", exception.Message);
    }

    private sealed class CustomModelValue : ObjectValueBase
    {
        public CustomModelValue(object value) : base(value)
        {
        }
    }

    private sealed class OverridingModelValue : ObjectValueBase
    {
        public OverridingModelValue(object value) : base(value)
        {
        }

        public override ValueTask<FluidValue> GetValueAsync(string name, TemplateContext context)
            => name == "computed" ? StringValue.Create("computed") : base.GetValueAsync(name, context);
    }

    [Fact]
    public void IncludeTag_Reads_The_Variable_Named_Like_The_Partial_From_The_Model_With_StrictVariables()
    {
        var fileProvider = new MockFileProvider().Add("pn2.liquid", "[{{ pn2 }}]");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).WithStrictVariables().Build();
        var context = new TemplateContext(new { Pn2 = new[] { 1, 2 } }, options);

        Assert.Equal("[1][2]", _parser.Parse("{% include 'pn2' %}").Render(context));
    }

    [Fact]
    public void IncludeTag_Reads_The_Variable_Named_Like_The_Partial_From_The_Model()
    {
        var fileProvider = new MockFileProvider().Add("pn2.liquid", "[{{ pn2 }}]");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(new Dictionary<string, object> { ["pn2"] = new[] { 1, 2 } }, options);

        Assert.Equal("[1][2]", _parser.Parse("{% include 'pn2' %}").Render(context));
    }

    [Theory]
    // Like Liquid, each render, and each item of render ... for, starts with its own cycle and ifchanged state.
    [InlineData("{% cycle 'a', 'b', 'c' %}{% render 'cyc' %}{% cycle 'a', 'b', 'c' %}{% render 'cyc' %}{% render 'cyc' %}", "aabaa")]
    [InlineData("{% render 'cyc' for (1..3) %}|{% render 'cycg' for (1..3) %}", "aaa|aaa")]
    [InlineData("{% cycle 'g': 'a', 'b' %}{% render 'cycg' %}{% cycle 'g': 'a', 'b' %}", "aab")]
    [InlineData("{% for i in (1..3) %}{% render 'cyc' %}{% cycle 'a', 'b', 'c' %}{% endfor %}", "aaabac")]
    [InlineData("{% ifchanged %}x{% endifchanged %}{% render 'chg', v: 'x' %}{% ifchanged %}x{% endifchanged %}{% render 'chg' for (1..3), v: 'x' %}", "xxxxx")]
    // include shares them.
    [InlineData("{% cycle 'a', 'b', 'c' %}{% include 'cyc' %}{% include 'cyc' %}{% cycle 'a', 'b', 'c' %}", "abca")]
    [InlineData("{% ifchanged %}x{% endifchanged %}{% include 'chg', v: 'x' %}{% include 'chg', v: 'y' %}", "xy")]
    public void RenderTag_Isolates_Cycle_And_IfChanged(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Theory]
    // Like Liquid, the named arguments are set before the value, which only replaces one of the same name when it isn't nil.
    [InlineData("{% assign item = 0 %}[{% render 'child' for missing as item, item: item %}]|[{% render 'child' with missing as item, item: item %}]|[{% render 'child' for a as item, item: item %}]", "[0]|[0]|[123]")]
    [InlineData("{% assign item = 0 %}[{% render 'child' with 5 as item, item: item %}]|[{% render 'child' for 5 as item, item: item %}]|[{% render 'child' for empty_a as item, item: item %}]", "[5]|[5]|[]")]
    public void RenderTag_Arguments_Are_Set_Before_The_Value(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Theory]
    // Like Liquid, a partial rendered with render can't use include.
    [InlineData("a{% render 'incl' %}b")]
    [InlineData("{% render 'incl2' %}")]
    [InlineData("{% render 'incl' for (1..2) %}")]
    [InlineData("{% render 'incl' with 1 %}")]
    public void RenderTag_Does_Not_Allow_Include(string source)
    {
        var exception = Assert.Throws<LiquidException>(() => RenderWithLiquidPartials(source));
        Assert.Equal("include usage is not allowed in this context", exception.Message);
    }

    [Theory]
    [InlineData("{% include 'incl' %}|{% render 'rendered' %}|{% include 'rendered' %}", "<[]>|<[1]>|<[1]>")]
    public void RenderTag_Allows_Include_Outside_Of_It(string source, string expected)
    {
        Assert.Equal(expected, RenderWithLiquidPartials(source));
    }

    [Fact]
    public void RenderTag_Allows_Include_After_A_Failed_Render()
    {
        // The context state is restored when the partial throws.
        var fileProvider = new MockFileProvider().Add("incl.liquid", "<{% include 'p' %}>").Add("p.liquid", "[{{ v }}]");
        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);

        Assert.Throws<LiquidException>(() => _parser.Parse("{% render 'incl' %}").Render(context));
        Assert.Equal("<[]>", _parser.Parse("{% include 'incl' %}").Render(context));
    }

    [Fact]
    public void RenderTag_With_And_NamedArguments()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("icon.liquid", "Icon: {{ icon }}, Class: {{ class }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'icon' with 'rating-star', class: 'rating__star' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Icon: rating-star, Class: rating__star", result);
    }

    [Fact]
    public void RenderTag_With_As_And_NamedArguments()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ p.title }}, Price: {{ price }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("my_product", new { title = "Draft 151cm" });
        _parser.TryParse("{% render 'product' with my_product as p, price: '$99' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm, Price: $99", result);
    }

    [Fact]
    public void RenderTag_With_MultipleNamedArguments()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("button.liquid", "Text: {{ button }}, Size: {{ size }}, Color: {{ color }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'button' with 'Click Me', size: 'large', color: 'blue' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Text: Click Me, Size: large, Color: blue", result);
    }

    [Fact]
    public void RenderTag_NamedArguments_AreEvaluatedBeforeAssignment()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("file.liquid", "{{ value }} {{ key }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("value", new { f1 = "Hello", f2 = "World" });
        _parser.TryParse("{% render 'file', value: value.f1, key: value.f2 %}", out var template);

        var result = template.Render(context);

        Assert.Equal("Hello World", result);
    }

    [Fact]
    public async Task RenderTag_For_And_NamedArguments()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("product.liquid", "Product: {{ product.title }}, Tag: {{ tag }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("products", new[] { new { title = "Draft 151cm" }, new { title = "Element 155cm" } });

        var parseResult = _parser.TryParse("{% render 'product' for products, tag: 'sale' %}", out var template, out var error);
        Assert.True(parseResult, $"Parse failed: {error}");

        // Check the parsed statement
        var statements = (template as FluidTemplate).Statements;
        var renderStmt = statements.FirstOrDefault() as RenderStatement;
        Assert.NotNull(renderStmt);
        Assert.NotNull(renderStmt.For);
        Assert.Single(renderStmt.AssignStatements);
        Assert.Equal("tag", renderStmt.AssignStatements[0].Identifier);

        // Check that the For expression evaluates correctly
        Assert.IsType<MemberExpression>(renderStmt.For);
        var forValue = await renderStmt.For.EvaluateAsync(context);
        var items = await forValue.EnumerateAsync(context).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, items.Count);  // Should have 2 items

        // Also check that For is really the "products" variable
        var memberExpr = renderStmt.For as MemberExpression;
        Assert.Single(memberExpr.Segments);
        Assert.IsType<IdentifierSegment>(memberExpr.Segments[0]);
        Assert.Equal("products", ((IdentifierSegment)memberExpr.Segments[0]).Identifier);

        var result = template.Render(context);

        Assert.Equal("Product: Draft 151cm, Tag: sale Product: Element 155cm, Tag: sale ", result);
    }

    [Fact]
    public void RenderTag_For_As_And_NamedArguments()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("item.liquid", "Item: {{ i.name }}, Status: {{ status }} ");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        context.SetValue("items", new[] { new { name = "First" }, new { name = "Second" } });
        _parser.TryParse("{% render 'item' for items as i, status: 'active' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Item: First, Status: active Item: Second, Status: active ", result);
    }

    [Fact]
    public void RenderTag_NamedArguments_DoNotLeakToParentScope()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("snippet.liquid", "{{ class }}");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'snippet', class: 'test' %}{{ class }}", out var template);
        var result = template.Render(context);

        Assert.Equal("test", result);
    }

    [Fact]
    public void IncludeTag_CustomExtension_Html()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.html", "<div>{{ content }}</div>");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(".html")
            .Build();
        var context = new TemplateContext(options);
        context.SetValue("content", "Hello World");
        _parser.TryParse("{% include 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("<div>Hello World</div>", result);
    }

    [Fact]
    public void RenderTag_CustomExtension_Html()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.html", "<div>{{ content }}</div>");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(".html")
            .Build();
        var context = new TemplateContext(options);
        context.SetValue("content", "Hello World");
        _parser.TryParse("{% render 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("<div>Hello World</div>", result);
    }

    [Fact]
    public void IncludeTag_CustomExtension_Css()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("styles.css", ".class { color: {{ color }}; }");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(".css")
            .Build();
        var context = new TemplateContext(options);
        context.SetValue("color", "red");
        _parser.TryParse("{% include 'styles' %}", out var template);
        var result = template.Render(context);

        Assert.Equal(".class { color: red; }", result);
    }

    [Fact]
    public void IncludeTag_ExplicitExtension_TakesPrecedence()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.html", "HTML content");
        fileProvider.Add("template.liquid", "Liquid content");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(".liquid")
            .Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'template.html' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("HTML content", result);
    }

    [Fact]
    public void RenderTag_ExplicitExtension_TakesPrecedence()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.html", "HTML content");
        fileProvider.Add("template.liquid", "Liquid content");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(".liquid")
            .Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'template.html' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("HTML content", result);
    }

    [Fact]
    public void IncludeTag_NoExtension_WhenDefaultIsNull()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template", "No extension content");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(null)
            .Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("No extension content", result);
    }

    [Fact]
    public void RenderTag_NoExtension_WhenDefaultIsNull()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template", "No extension content");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension(null)
            .Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("No extension content", result);
    }

    [Fact]
    public void IncludeTag_NoExtension_WhenDefaultIsEmpty()
    {
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template", "No extension content");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithDefaultFileExtension("")
            .Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("No extension content", result);
    }

    [Fact]
    public void IncludeTag_DefaultExtension_BackwardCompatibility()
    {
        // Test that default behavior (using .liquid) still works
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.liquid", "Default behavior");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Default behavior", result);
    }

    [Fact]
    public void RenderTag_DefaultExtension_BackwardCompatibility()
    {
        // Test that default behavior (using .liquid) still works
        var fileProvider = new MockFileProvider();
        fileProvider.Add("template.liquid", "Default behavior");

        var options = new TemplateOptionsBuilder().WithFileProvider(fileProvider).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'template' %}", out var template);
        var result = template.Render(context);

        Assert.Equal("Default behavior", result);
    }

    [Fact]
    public async Task RenderStatement_ShouldInvokeTemplateParsedCallback()
    {
        // This test verifies that the TemplateParsed callback is invoked for templates loaded by render statements
        var fileProvider = new MockFileProvider();
        fileProvider.Add("inner.liquid", "{{ 2 | plus: 2 }}");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithTemplateParsed((path, template) =>
            {
                var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
                return visitor.VisitTemplate(template);
            })
            .Build();

        var context = new TemplateContext(options);

        // Parse the outer template manually and apply visitor to it too
        _parser.TryParse("{{ 1 | plus: 2 }}\n{% render 'inner' %}", out var outerTemplate);
        var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
        outerTemplate = visitor.VisitTemplate(outerTemplate);

        var result = await outerTemplate.RenderAsync(context);

        // Both the outer template and the inner template should have 2 replaced with 4
        // Outer: 1 + 4 = 5
        // Inner: 4 + 4 = 8
        Assert.Equal("5\n8", result);
    }

    [Fact]
    public async Task IncludeStatement_ShouldInvokeTemplateParsedCallback()
    {
        // This test verifies that the TemplateParsed callback is invoked for templates loaded by include statements
        var fileProvider = new MockFileProvider();
        fileProvider.Add("inner.liquid", "{{ 2 | plus: 2 }}");

        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithTemplateParsed((path, template) =>
            {
                var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
                return visitor.VisitTemplate(template);
            })
            .Build();

        var context = new TemplateContext(options);

        // Parse the outer template manually and apply visitor to it too
        _parser.TryParse("{{ 1 | plus: 2 }}\n{% include 'inner' %}", out var outerTemplate);
        var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
        outerTemplate = visitor.VisitTemplate(outerTemplate);

        var result = await outerTemplate.RenderAsync(context);

        // Both the outer template and the inner template should have 2 replaced with 4
        // Outer: 1 + 4 = 5
        // Inner: 4 + 4 = 8
        Assert.Equal("5\n8", result);
    }

    [Fact]
    public async Task RenderStatement_ShouldCacheModifiedTemplate()
    {
        // This test verifies that the modified template is cached after TemplateParsed callback
        var fileProvider = new MockFileProvider();
        fileProvider.Add("inner.liquid", "{{ 2 | plus: 2 }}");

        var callbackCount = 0;

        // Use a visitor to replace 2 with 4
        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithTemplateParsed((path, template) =>
            {
                callbackCount++;
                var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
                return visitor.VisitTemplate(template);
            })
            .Build();

        var context = new TemplateContext(options);
        _parser.TryParse("{% render 'inner' %}", out var template);

        // First render - template is parsed and cached
        var result1 = await template.RenderAsync(context);
        Assert.Equal("8", result1);
        Assert.Equal(1, callbackCount);

        // Second render - template is retrieved from cache, callback should NOT be invoked
        var result2 = await template.RenderAsync(context);
        Assert.Equal("8", result2);
        Assert.Equal(1, callbackCount); // Callback count should still be 1
    }

    [Fact]
    public async Task IncludeStatement_ShouldCacheModifiedTemplate()
    {
        // This test verifies that the modified template is cached after TemplateParsed callback
        var fileProvider = new MockFileProvider();
        fileProvider.Add("inner.liquid", "{{ 2 | plus: 2 }}");

        var callbackCount = 0;

        // Use a visitor to replace 2 with 4
        var options = new TemplateOptionsBuilder()
            .WithFileProvider(fileProvider)
            .WithTemplateParsed((path, template) =>
            {
                callbackCount++;
                var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
                return visitor.VisitTemplate(template);
            })
            .Build();

        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'inner' %}", out var template);

        // First render - template is parsed and cached
        var result1 = await template.RenderAsync(context);
        Assert.Equal("8", result1);
        Assert.Equal(1, callbackCount);

        // Second render - template is retrieved from cache, callback should NOT be invoked
        var result2 = await template.RenderAsync(context);
        Assert.Equal("8", result2);
        Assert.Equal(1, callbackCount); // Callback count should still be 1
    }

    [Theory]
    [InlineData("{% include 'inner' %}")]
    [InlineData("{% render 'inner' %}")]
    public async Task TemplateFileProvider_ShouldLoadAndCacheTemplatesAsynchronously(string source)
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sourceLoader = new AsyncTemplateFileProvider { Gate = gate.Task }
            .Add("inner.liquid", "{{ value }}");
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        var context = new TemplateContext(options).SetValue("value", "loaded");
        _parser.TryParse(source, out var template);

        // The render waits for the provider until the gate opens, rather than racing a Task.Yield.
        var renderTask = template.RenderAsync(context);
        Assert.False(renderTask.IsCompleted);
        gate.SetResult(true);
        Assert.Equal("loaded", await renderTask);

        Assert.Equal("loaded", await template.RenderAsync(context));
        Assert.Equal(1, sourceLoader.GetReadCount("inner.liquid"));
        Assert.Contains("inner", sourceLoader.RequestedPaths);
        Assert.Contains("inner.liquid", sourceLoader.RequestedPaths);
    }

    [Theory]
    [InlineData("{% include 'inner' %}")]
    [InlineData("{% render 'inner' %}")]
    public async Task TemplateFileProvider_ShouldInvalidateCachedTemplatesWhenVersionChanges(string source)
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("inner.liquid", "first");
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        var context = new TemplateContext(options);
        _parser.TryParse(source, out var template);

        Assert.Equal("first", await template.RenderAsync(context));

        sourceLoader.Add("inner.liquid", "second");

        Assert.Equal("second", await template.RenderAsync(context));
        Assert.Equal(2, sourceLoader.GetReadCount("inner.liquid"));
    }

    [Theory]
    [InlineData("{% for i in (1..3) %}{% include 'inner' %}{% endfor %}")]
    [InlineData("{% for i in (1..3) %}{% render 'inner' %}{% endfor %}")]
    public async Task TemplateFileProvider_ShouldBeQueriedOncePerPartialInARender(string source)
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("inner.liquid", "x");
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        var context = new TemplateContext(options);
        _parser.TryParse(source, out var template);

        Assert.Equal("xxx", await template.RenderAsync(context));

        // One probe for the bare name and one with the default extension, whatever the number of iterations.
        Assert.Equal(["inner", "inner.liquid"], sourceLoader.RequestedPaths);

        // Another render with the same context asks again, so a file changed in between is seen.
        Assert.Equal("xxx", await template.RenderAsync(context));
        Assert.Equal(["inner", "inner.liquid", "inner", "inner.liquid"], sourceLoader.RequestedPaths);
    }

    [Fact]
    public async Task TemplateFileProvider_ShouldBeQueriedAgainAfterAFailedRender()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("inner.liquid", "first");
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        var context = new TemplateContext(options);
        _parser.TryParse("{% include 'inner' %}{% include 'missing' %}", out var template);

        await Assert.ThrowsAsync<FileNotFoundException>(() => template.RenderAsync(context).AsTask());

        sourceLoader.Add("inner.liquid", "second").Add("missing.liquid", "!");

        Assert.Equal("second!", await template.RenderAsync(context));
    }

    [Fact]
    public async Task TemplateFileProvider_ShouldCacheTemplateParsedResult()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("inner.liquid", "{{ 2 | plus: 2 }}");
        var callbackCount = 0;
        var options = new TemplateOptionsBuilder()
            .WithFileProvider(sourceLoader)
            .WithTemplateParsed((path, template) =>
            {
                callbackCount++;
                var visitor = new Visitors.ReplaceTwosVisitor(NumberValue.Create(4));
                return visitor.VisitTemplate(template);
            })
            .Build();
        _parser.TryParse("{% include 'inner' %}", out var template);

        Assert.Equal("8", await template.RenderAsync(new TemplateContext(options)));
        Assert.Equal("8", await template.RenderAsync(new TemplateContext(options)));
        Assert.Equal(1, callbackCount);
        Assert.Equal(1, sourceLoader.GetReadCount("inner.liquid"));
    }

    [Fact]
    public async Task TemplateFileProvider_ShouldThrowWhenTemplateIsMissing()
    {
        var sourceLoader = new AsyncTemplateFileProvider();
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        _parser.TryParse("{% include 'missing' %}", out var template);

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => template.RenderAsync(new TemplateContext(options)).AsTask());
    }

    [Fact]
    public async Task TemplateFileProvider_ShouldReceiveTheContextCancellationToken()
    {
        var sourceLoader = new AsyncTemplateFileProvider()
            .Add("inner.liquid", "content");
        var options = new TemplateOptionsBuilder().WithFileProvider(sourceLoader).Build();
        using var cancellationTokenSource = new CancellationTokenSource();
        var context = new TemplateContext(options)
        {
            CancellationToken = cancellationTokenSource.Token
        };
        _parser.TryParse("{% include 'inner' %}", out var template);

        Assert.Equal("content", await template.RenderAsync(context));
        Assert.Equal(cancellationTokenSource.Token, sourceLoader.LastCancellationToken);
        Assert.Equal(1, sourceLoader.GetReadCount("inner.liquid"));
    }

    [Fact]
    public async Task TemplateFileProvider_ShouldIsolateCachedTemplatesBySourceCacheKey()
    {
        var lastModified = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var options = new TemplateOptionsBuilder()
            .WithFileProvider(new DelegateTemplateFileProvider(async (path, context, cancellationToken) =>
            {
                await Task.Yield();
                var tenant = context.GetValue("tenant").ToStringValue(context);
                return new TemplateSourceInfo(
                    lastModified,
                    cancellationToken => new ValueTask<Stream>(
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes(tenant))),
                    cacheKey: $"{tenant}:{path}");
            }))
            .Build();
        _parser.TryParse("{% include 'inner.liquid' %}", out var template);

        var tenantA = new TemplateContext(options).SetValue("tenant", "A");
        var tenantB = new TemplateContext(options).SetValue("tenant", "B");

        Assert.Equal("A", await template.RenderAsync(tenantA));
        Assert.Equal("B", await template.RenderAsync(tenantB));
        Assert.Equal("A", await template.RenderAsync(tenantA));
    }
}
