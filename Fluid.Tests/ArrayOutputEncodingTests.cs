using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests
{
    public class ArrayOutputEncodingTests
    {
        private const string Markup = "<b>x</b>";
        private const string Encoded = "&lt;b&gt;x&lt;/b&gt;";

#if COMPILED
        private static readonly FluidParser _parser = new FluidParser().Compile();
#else
        private static readonly FluidParser _parser = new FluidParser();
#endif

        private static async Task<string> RenderAsync(string source, object items, TextEncoder encoder = null)
        {
            var context = new TemplateContext();
            context.SetValue("items", items);

            return await _parser.Parse(source).RenderAsync(context, encoder ?? HtmlEncoder.Default);
        }

        [Fact]
        public async Task ArrayItemsAreEncoded()
        {
            Assert.Equal(Encoded + "a", await RenderAsync("{{ items }}", new[] { Markup, "a" }));
        }

        [Fact]
        public async Task ArrayIsEncodedLikeItsItemsAre()
        {
            var items = new[] { Markup };

            var whole = await RenderAsync("{{ items }}", items);

            Assert.Equal(whole, await RenderAsync("{{ items[0] }}", items));
            Assert.Equal(whole, await RenderAsync("{{ items | join: '' }}", items));
            Assert.Equal(whole, await RenderAsync("{% for item in items %}{{ item }}{% endfor %}", items));
        }

        [Theory]
        [InlineData("{{ items | first | split: ',' }}")]
        [InlineData("{{ items | sort }}")]
        [InlineData("{{ items | reverse }}")]
        [InlineData("{{ items | uniq }}")]
        [InlineData("{{ items | compact }}")]
        [InlineData("{{ items | concat: empty }}")]
        [InlineData("{{ items | slice: 0, 1 }}")]
        [InlineData("{% assign copy = items %}{{ copy }}")]
        [InlineData("{% capture copy %}{{ items }}{% endcapture %}{{ copy }}")]
        public async Task ArraysReturnedByFiltersAndTagsAreEncoded(string source)
        {
            Assert.Equal(Encoded, await RenderAsync(source, new[] { Markup }));
        }

        [Fact]
        public async Task EnumerableItemsAreEncoded()
        {
            var items = new[] { Markup, "a" }.Where(x => x.Length > 0);

            Assert.Equal(Encoded + "a", await RenderAsync("{{ items }}", items));
        }

        [Fact]
        public async Task NestedArrayItemsAreEncoded()
        {
            var items = new object[] { new[] { Markup }, new List<string> { "a", Markup } };

            Assert.Equal(Encoded + "a" + Encoded, await RenderAsync("{{ items }}", items));
        }

        [Fact]
        public async Task RawItemsAreNotEncoded()
        {
            var items = new ArrayValue([new StringValue(Markup, encode: false), new StringValue(Markup)]);

            Assert.Equal(Markup + Encoded, await RenderAsync("{{ items }}", items));
        }

        [Fact]
        public async Task OtherItemsAreWrittenLikeIndividualValues()
        {
            var items = new object[] { 1, 2.50m, true, null, "a" };

            var whole = await RenderAsync("{{ items }}", items);

            Assert.Equal("12.5truea", whole);
            Assert.Equal(whole, await RenderAsync("{% for item in items %}{{ item }}{% endfor %}", items));
        }

        [Fact]
        public async Task NothingIsEncodedWithoutAnEncoder()
        {
            Assert.Equal(Markup + "a", await RenderAsync("{{ items }}", new[] { Markup, "a" }, NullEncoder.Default));
        }

        [Fact]
        public async Task NumbersUseTheRenderCulture()
        {
            var context = new TemplateContext { CultureInfo = CultureInfo.GetCultureInfo("fr-FR") };
            context.SetValue("items", new[] { 2.50m });

            Assert.Equal("2,5", await _parser.Parse("{{ items }}").RenderAsync(context, HtmlEncoder.Default));
        }

        [Fact]
        public void ObsoleteWriteToEncodesItems()
        {
            var items = new ArrayValue(
            [
                new StringValue(Markup),
                new StringValue(Markup, encode: false),
                new ArrayValue([new StringValue(Markup)])
            ]);

            using var writer = new StringWriter();

#pragma warning disable CS0618 // Type or member is obsolete
            items.WriteTo(writer, HtmlEncoder.Default, CultureInfo.InvariantCulture);
#pragma warning restore CS0618 // Type or member is obsolete

            Assert.Equal(Encoded + Markup + Encoded, writer.ToString());
        }

        [Fact]
        public async Task CustomItemsAreAwaitedInOrder()
        {
            var item = new ControlledValue();
            var items = new ArrayValue([new ArrayValue([item]), new StringValue("a")]);
            var task = RenderAsync("{{ items }}", items);

            Assert.False(task.IsCompleted);
            item.Completion.SetResult(true);

            Assert.Equal(Encoded + "a", await task);
        }

        private sealed class ControlledValue : ObjectValueBase
        {
            public ControlledValue() : base(new object())
            {
            }

            public TaskCompletionSource<bool> Completion { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public override string ToStringValue() => "not the rendered value";

            public override async ValueTask WriteToAsync(TextWriter writer, TextEncoder encoder, CultureInfo cultureInfo)
            {
                await Completion.Task;
                await new StringValue(Markup).WriteToAsync(writer, encoder, cultureInfo);
            }
        }
    }
}
