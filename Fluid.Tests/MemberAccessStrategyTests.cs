using Fluid.Accessors;
using Fluid.Tests.Domain;
using Fluid.Values;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

namespace Fluid.Tests;

public class MemberAccessStrategyTests
{
    private static FluidParser _parser = new FluidParser();

    [Fact]
    public void RegisterByTypeAddPublicFields()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.Field1), StringComparer.Ordinal));
        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.Field2), StringComparer.Ordinal));
        Assert.Null(strategy.GetAccessor(typeof(Class1), nameof(Class1.PrivateField), StringComparer.Ordinal));
    }

    [Fact]
    public void RegisterByTypeAddPublicProperties()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.Property1), StringComparer.Ordinal));
        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.Property2), StringComparer.Ordinal));

        Assert.Null(strategy.GetAccessor(typeof(Class1), nameof(Class1.PrivateProperty), StringComparer.Ordinal));
    }

    [Fact]
    public void ReflectedAccessorsShouldVaryByStringComparer()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.NotNull(strategy.GetAccessor(typeof(Class1), "property1", StringComparer.OrdinalIgnoreCase));
        Assert.Null(strategy.GetAccessor(typeof(Class1), "property1", StringComparer.Ordinal));
    }

    [Fact]
    public async Task WildcardRegistrationShouldOverridePreviouslyReflectedAccessor()
    {
        var strategy = new DefaultMemberAccessStrategy();
        var reflected = strategy.GetAccessor(typeof(Class1), nameof(Class1.Property1), StringComparer.Ordinal);

        Assert.NotNull(reflected);

        strategy.Register<Class1, object>((instance, name) =>
            name == nameof(Class1.Property2) ? instance.Property2 : null);

        var accessor = strategy.GetAccessor(typeof(Class1), nameof(Class1.Property1), StringComparer.Ordinal);

        Assert.NotSame(reflected, accessor);
        Assert.Null(await accessor.GetAsync(new Class1(), nameof(Class1.Property1), new TemplateContext()));
    }

    [Fact]
    public void RegistrationsShouldApplyToRenderedAccessorsOfTheirOptionsOnly()
    {
        var model = new Class1 { Property1 = "reflected" };
        var template = _parser.Parse("{{ item.Property1 }}");

        var reflected = new TemplateOptionsBuilder().WithModelNamesComparer(StringComparer.Ordinal).Build();
        var wildcard = reflected.ToBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register(typeof(Class1), "*", new FixedMemberAccessor("wildcard")))
            .Build();
        var exact = wildcard.ToBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register(typeof(Class1), nameof(Class1.Property1), new FixedMemberAccessor("exact")))
            .Build();

        // The same parsed template is rendered against each set of options, and again against the first one.
        Assert.Equal("reflected", template.Render(new TemplateContext(reflected).SetValue("item", model)));
        Assert.Equal("wildcard", template.Render(new TemplateContext(wildcard).SetValue("item", model)));
        Assert.Equal("exact", template.Render(new TemplateContext(exact).SetValue("item", model)));
        Assert.Equal("reflected", template.Render(new TemplateContext(reflected).SetValue("item", model)));
    }

    [Fact]
    public void WildcardAccessorCanResolveADedicatedMemberAccessor()
    {
        var resolving = new ResolvingMemberAccessor();
        var options = new TemplateOptionsBuilder()
            .WithModelNamesComparer(StringComparers.CamelCase)
            .ConfigureMemberAccess(strategy => strategy.Register(typeof(Class1), "*", resolving))
            .Build();

        // The name is matched with the comparer of the options.
        Assert.Same(resolving.Property1, options.MemberAccessStrategy.GetAccessor(typeof(Class1), "property1", StringComparers.CamelCase));

        // Names it doesn't resolve still go to the wildcard accessor.
        Assert.Same(resolving, options.MemberAccessStrategy.GetAccessor(typeof(Class1), "other", StringComparers.CamelCase));

        var template = _parser.Parse("{{ item.property1 }}|{{ item.other }}");
        Assert.Equal("dedicated|wildcard", template.Render(new TemplateContext(options).SetValue("item", new Class1())));
    }

    [Fact]
    public void GeneratedAccessorsShouldResolveEachMemberOnce()
    {
        var options = new RegisteredPersonOptionsBuilder().WithModelNamesComparer(StringComparers.CamelCase).Build();
        var strategy = options.MemberAccessStrategy;

        // Each member gets its own accessor, so templates don't compare names on every access.
        var firstName = strategy.GetAccessor(typeof(RegisteredPerson), "firstName", StringComparers.CamelCase);
        var lastName = strategy.GetAccessor(typeof(RegisteredPerson), "lastName", StringComparers.CamelCase);

        Assert.NotSame(firstName, lastName);
        Assert.Same(firstName, strategy.GetAccessor(typeof(RegisteredPerson), "FirstName", StringComparers.CamelCase));

        var template = _parser.Parse("{{ p.firstName }} {{ p.lastName }} {{ p.age }}");
        var person = new RegisteredPerson { FirstName = "Ada", LastName = "Lovelace", Age = 36 };

        Assert.Equal("Ada Lovelace 36", template.Render(new TemplateContext(options).SetValue("p", person)));
    }

    [Fact]
    public async Task BaseRegistrationChangesShouldInvalidateDerivedAccessors()
    {
        var strategy = new DefaultMemberAccessStrategy();
        strategy.Register<Class1, object>((instance, name) => "first");

        var first = strategy.GetAccessor(typeof(DerivedClass1), "custom", StringComparer.Ordinal);
        Assert.Equal("first", (await first.GetAsync(new DerivedClass1(), "custom", new TemplateContext())).ToObjectValue(new TemplateContext()));

        strategy.Register<Class1, object>((instance, name) => "second");

        var second = strategy.GetAccessor(typeof(DerivedClass1), "custom", StringComparer.Ordinal);
        Assert.Equal("second", (await second.GetAsync(new DerivedClass1(), "custom", new TemplateContext())).ToObjectValue(new TemplateContext()));
    }

    [Fact]
    public void RegisterByTypeUsesAotSafePropertyAccessorWhenDynamicCodeIsUnavailable()
    {
        var strategy = new DefaultMemberAccessStrategy();
        var accessor = strategy.GetAccessor(typeof(Class1), nameof(Class1.Property1), StringComparer.Ordinal);

        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.IsType<PropertyInfoAccessor>(accessor, exactMatch: false);
        }
        else
        {
            Assert.Equal("ReflectionPropertyInfoAccessor", accessor.GetType().Name);
        }
    }

    [Fact]
    public void RegisterByTypeUsesAotSafeFieldAccessorWhenDynamicCodeIsUnavailable()
    {
        var strategy = new DefaultMemberAccessStrategy();
        var accessor = strategy.GetAccessor(typeof(Class1), nameof(Class1.Field1), StringComparer.Ordinal);

        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.IsType<FieldInfoAccessor>(accessor, exactMatch: false);
        }
        else
        {
            Assert.Equal("ReflectionFieldInfoAccessor", accessor.GetType().Name);
        }
    }

    [Fact]
    public void RegisterByTypeAddAsyncPublicFields()
    {
        var strategy = new DefaultMemberAccessStrategy();

        var accessor = strategy.GetAccessor(typeof(Class1), nameof(Class1.Field3), StringComparer.Ordinal);
        Assert.NotNull(accessor);
        Assert.IsType<AsyncDelegateAccessor>(accessor, exactMatch: false);
    }

    [Fact]
    public void RegisterByTypeAddAsyncPublicProperties()
    {
        var strategy = new DefaultMemberAccessStrategy();

        var accessor = strategy.GetAccessor(typeof(Class1), nameof(Class1.Property3), StringComparer.Ordinal);
        Assert.NotNull(accessor);
        Assert.IsType<AsyncDelegateAccessor>(accessor, exactMatch: false);
    }

    [Fact]
    public void RegisterByTypeIncludesStaticMembers()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.StaticField), StringComparer.Ordinal));
        Assert.NotNull(strategy.GetAccessor(typeof(Class1), nameof(Class1.StaticProperty), StringComparer.Ordinal));
    }

    [Fact]
    public void RegisterByTypeIgnoresPrivateMembers()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.Null(strategy.GetAccessor(typeof(Class1), nameof(Class1.PrivateField), StringComparer.Ordinal));
        Assert.Null(strategy.GetAccessor(typeof(Class1), nameof(Class1.PrivateProperty), StringComparer.Ordinal));
    }

    [Fact]
    public async Task ShouldResolvePropertiesWithDots()
    {
        var obj = new JObject(
            new JProperty("a", "1"),
            new JProperty("a.b", "2")
        );

        var options = new TemplateOptionsBuilder().Build();
        var context = new TemplateContext(options);

        var objectValue = FluidValue.Create(obj, options);

        Assert.Equal("1", (await objectValue.GetValueAsync("a", context)).ToObjectValue(context));
        Assert.Equal("2", (await objectValue.GetValueAsync("a.b", context)).ToObjectValue(context));
        Assert.Null((await objectValue.GetValueAsync("a.c", context)).ToObjectValue(context));
    }

    [Fact]
    public async Task ShouldNotBreakJObjectCustomizations()
    {
        var options = new TemplateOptionsBuilder()
            // When a property of a JObject value is accessed, try to look into its properties
            .ConfigureMemberAccess(strategy => strategy.Register<JObject, object>((source, name) => source[name]))
            // Convert JToken to FluidValue
            .AddValueConverter(x => x is JObject o ? ObjectValue.Create(o) : null)
            .AddValueConverter(x => x is JValue v ? v.Value : null)
            .Build();

        var model = JObject.Parse("{\"Name\": \"Bill\",\"Company\":{\"Name\":\"Microsoft\"}}");

        _parser.TryParse("His name is {{ Name }}, Company : {{ Company.Name }}", out var template);
        var context = new TemplateContext(model, options);

        Assert.Equal("His name is Bill, Company : Microsoft", await template.RenderAsync(context));
    }

    [Fact]
    public async Task ShouldRenderReadmeSample()
    {
        var options = new TemplateOptionsBuilder().ConfigureMemberAccess(strategy => strategy.Register<Person, object>((p, name) => p.Firstname)).Build();
        var model = new Person { Firstname = "Bill" };

        _parser.TryParse("His name is {{ Something }}", out var template);
        var context = new TemplateContext(model, options);

        Assert.Equal("His name is Bill", await template.RenderAsync(context));
    }

    [Fact]
    public async Task ShouldAccessJObject()
    {
        var options = new TemplateOptionsBuilder().Build();

        var model = JObject.Parse("{\"Name\": \"Bill\",\"Company\":{\"Name\":\"Microsoft\"}}");

        _parser.TryParse("His name is {{ Name }}, Company : {{ Company | json }}", out var template);
        var context = new TemplateContext(model, options);

        Assert.Equal("His name is Bill, Company : {\"Name\":\"Microsoft\"}", await template.RenderAsync(context));
    }

    [Fact]
    public void ShouldResolveModelProperty()
    {
        var options = new TemplateOptionsBuilder().Build();

        var john = new Person { Firstname = "John", Lastname = "Wick", Address = new Address { City = "Redmond", State = "Washington" } };

        var template = _parser.Parse("{{Firstname}} {{Lastname}}");
        Assert.Equal("John Wick", template.Render(new TemplateContext(john, options)));
    }

    [Fact]
    public void ShouldSkipWriteOnlyProperty()
    {
        var strategy = new DefaultMemberAccessStrategy();

        Assert.Null(strategy.GetAccessor(typeof(Class1), nameof(Class1.WriteOnlyProperty), StringComparer.Ordinal));
    }

    [Fact]
    public void ShouldUseDictionaryAsModel()
    {
        var options = new TemplateOptionsBuilder().Build();

        var model = new Dictionary<string, object>
        {
            { "Firstname", "Bill" },
            { "Lastname", "Gates" }
        };

        var template = _parser.Parse("{{Firstname}} {{Lastname}}");

        Assert.Equal("Bill Gates", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldResolveEnums()
    {
        var options = new TemplateOptionsBuilder().Build();

        var john = new Person { Firstname = "John", EyesColor = Colors.Yellow };

        var template = _parser.Parse("{{Firstname}} {{EyesColor}}");
        Assert.Equal("John Yellow", template.Render(new TemplateContext(john, options)));
    }

    [Fact]
    public void ShouldResolveStructs()
    {
        var options = new TemplateOptionsBuilder().Build();

        var circle = new Shape
        {
            Coordinates = new Point(1, 2)
        };

        var template = _parser.Parse("{{Coordinates.X}} {{Coordinates.Y}}");
        Assert.Equal("1 2", template.Render(new TemplateContext(circle, options)));
    }

    [Fact]
    public void ShouldFindBackingFields()
    {
        var options = new TemplateOptionsBuilder().Build();

        var s = new CustomStruct
        {
            X1 = 1,
            X2 = 2,
            X3 = 3
        };

        var template = _parser.Parse("{{X1}} {{X2}} {{X3}}");
        Assert.Equal("1 2 3", template.Render(new TemplateContext(s, options)));
    }

    [Fact]
    public void ShouldResolveStaticField()
    {
        var options = new TemplateOptionsBuilder().Build();

        Class1.StaticField = "StaticValue";

        var model = new Class1();
        var template = _parser.Parse("{{StaticField}}");
        Assert.Equal("StaticValue", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldResolveStaticProperty()
    {
        var options = new TemplateOptionsBuilder().Build();

        Class1.StaticProperty = "StaticPropertyValue";

        var model = new Class1();
        var template = _parser.Parse("{{StaticProperty}}");
        Assert.Equal("StaticPropertyValue", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldResolveStaticFluidValueForNullComparison()
    {
        var options = new TemplateOptionsBuilder().Build();

        // This test verifies the use case from issue #867
        var model = new ModelWithStaticNull();
        var template = _parser.Parse("{% if product == Null %}Not found{% else %}Found{% endif %}");

        Assert.Equal("Not found", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldApplyGeneratedMemberAccessorsFromTemplateOptionsSubclass()
    {
        var options = new GeneratedTemplateOptionsBuilder().Build();
        var model = new GeneratedModel();

        var template = _parser.Parse("{{Generated}}");

        Assert.Equal("generated", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldReapplyGeneratedMemberAccessorsWhenStrategyIsReplaced()
    {
        var options = new GeneratedTemplateOptionsBuilder()
            .WithMemberAccessStrategy(() => new DefaultMemberAccessStrategy())
            .Build();
        var model = new GeneratedModel();

        var template = _parser.Parse("{{Generated}}");

        Assert.Equal("generated", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldAllowRuntimeRegistrationsToOverrideGeneratedMemberAccessors()
    {
        var options = new GeneratedTemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register(typeof(GeneratedModel), nameof(GeneratedModel.Generated), new FixedMemberAccessor("runtime")))
            .Build();
        var model = new GeneratedModel();

        var template = _parser.Parse("{{Generated}}");

        Assert.Equal("runtime", template.Render(new TemplateContext(model, options)));
    }

    [Fact]
    public void ShouldUseGeneratedMemberAccessorInferredFromTemplateContextConstructor()
    {
        var options = new TemplateOptionsBuilder().Build();
        var model = new InferredModel();
        var context = new TemplateContext(model, options);

        var accessor = options.MemberAccessStrategy.GetAccessor(
            typeof(InferredModel),
            nameof(InferredModel.Inferred),
            options.ModelNamesComparer);

        Assert.Equal("Fluid.SourceGenerated", accessor.GetType().Namespace);
        Assert.Equal("inferred", _parser.Parse("{{ Inferred }}").Render(context));
        Assert.Equal("", _parser.Parse("{{ NotAProperty }}").Render(context));
        Assert.Null(options.MemberAccessStrategy.GetAccessor(
            typeof(InferredModel),
            nameof(InferredModel.NotAProperty),
            options.ModelNamesComparer));
    }

    [Fact]
    public void InferredAccessorShouldPreserveBaseTypeRegistrationFallback()
    {
        var options = new TemplateOptionsBuilder()
            .ConfigureMemberAccess(strategy => strategy.Register<InferredModelBase, object>(
            static (_, name) => name == "Custom" ? "custom" : null))
            .Build();
        var context = new TemplateContext(new InferredModel(), options);

        Assert.Equal("custom", _parser.Parse("{{ Custom }}").Render(context));
    }

    [Fact]
    public void ShouldNotActivateInferredAccessorOnTemplateOptionsDefault()
    {
        var options = TemplateOptions.Default;
        var context = new TemplateContext(new DefaultInferredModel(), options);
        var accessor = options.MemberAccessStrategy.GetAccessor(
            typeof(DefaultInferredModel),
            nameof(DefaultInferredModel.Value),
            options.ModelNamesComparer);

        Assert.Equal("Fluid.Accessors", accessor.GetType().Namespace);
        Assert.Equal("default", _parser.Parse("{{ Value }}").Render(context));
    }

    [Fact]
    public void InferredAccessorShouldUseConfiguredValueConverters()
    {
        var options = new TemplateOptionsBuilder().AddValueConverter(static value => value is int ? "converted" : null).Build();
        var context = new TemplateContext(new InferredModel(), options);

        Assert.Equal("converted", _parser.Parse("{{ Count }}").Render(context));
    }

    [Theory]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Date), false)]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Text), false)]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Number), false)]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Decimal), false)]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Flag), false)]
    [InlineData("PropertyInfoAccessor", nameof(TypedMembersModel.Count), false)]
    [InlineData("FieldInfoAccessor", nameof(TypedMembersModel.DateField), true)]
    [InlineData("FieldInfoAccessor", nameof(TypedMembersModel.TextField), true)]
    [InlineData("ReflectionPropertyInfoAccessor", nameof(TypedMembersModel.Date), false)]
    [InlineData("ReflectionPropertyInfoAccessor", nameof(TypedMembersModel.Text), false)]
    [InlineData("ReflectionPropertyInfoAccessor", nameof(TypedMembersModel.Number), false)]
    [InlineData("ReflectionPropertyInfoAccessor", nameof(TypedMembersModel.Flag), false)]
    [InlineData("ReflectionFieldInfoAccessor", nameof(TypedMembersModel.DateField), true)]
    [InlineData("ReflectionFieldInfoAccessor", nameof(TypedMembersModel.TextField), true)]
    public async Task TypedAccessorsShouldUseConfiguredValueConverters(string accessorType, string member, bool isField)
    {
        var options = new TemplateOptionsBuilder()
            .AddValueConverter(static value => value is DateTime or string or long or decimal or bool or int ? "converted" : null)
            .Build();
        var memberInfo = isField
            ? (System.Reflection.MemberInfo)typeof(TypedMembersModel).GetField(member)
            : typeof(TypedMembersModel).GetProperty(member);
        var accessor = (MemberAccessor)Activator.CreateInstance(
            typeof(MemberAccessor).Assembly.GetType("Fluid.Accessors." + accessorType, throwOnError: true),
            [memberInfo]);
        var context = new TemplateContext(options);

        var value = await accessor.GetAsync(new TypedMembersModel(), member, context);

        Assert.Equal("converted", value.ToStringValue(context));
    }

    [Fact]
    public async Task TypedMembersShouldUseConfiguredValueConvertersWhenRendering()
    {
        var options = new TemplateOptionsBuilder()
            .AddValueConverter(static value => value is DateTime or string or long or decimal ? "converted" : null)
            .Build();

        // Typed as object, so that the source generator doesn't infer an accessor for the model.
        object model = new TypedMembersModel();
        var context = new TemplateContext(model, options);

        Assert.Equal("PropertyInfoAccessor", options.MemberAccessStrategy.GetAccessor(typeof(TypedMembersModel), "Date", options.ModelNamesComparer).GetType().Name);
        Assert.Equal(
            "converted|converted|converted|converted",
            await _parser.Parse("{{ Date }}|{{ Text }}|{{ Number }}|{{ Decimal }}").RenderAsync(context));
    }

    [Fact]
    public async Task TypedMembersShouldKeepTheirValueWithoutValueConverters()
    {
        object model = new TypedMembersModel();
        var context = new TemplateContext(model, new TemplateOptionsBuilder().Build());

        Assert.Equal("text|1.5|true|3", await _parser.Parse("{{ Text }}|{{ Decimal }}|{{ Flag }}|{{ Count }}").RenderAsync(context));
    }

    [Fact]
    public void InferredAccessorShouldPreserveNonGenericAsyncMemberBehavior()
    {
        var options = new TemplateOptionsBuilder().Build();
        _ = new TemplateContext(new InferredModel(), options);

        Assert.Equal("Fluid.Accessors", options.MemberAccessStrategy.GetAccessor(
            typeof(InferredModel),
            nameof(InferredModel.PlainTask),
            options.ModelNamesComparer).GetType().Namespace);
        Assert.Equal("Fluid.Accessors", options.MemberAccessStrategy.GetAccessor(
            typeof(InferredModel),
            nameof(InferredModel.ValueTask),
            options.ModelNamesComparer).GetType().Namespace);
    }

}

public class ModelWithStaticNull
{
    public static FluidValue Null => NilValue.Instance;
    public FluidValue product => NilValue.Instance;
}

public class Class1
{
    public static string StaticField;
    public static string StaticProperty { get; set; }
    internal string PrivateField = null;
    internal string PrivateProperty { get; set; }
    public string Field1;
    public int Field2;
    public Task<string> Field3;
    public string Property1 { get; set; }
    public int Property2 { get; set; }
    public Task<string> Property3 { get; set; }
    public string WriteOnlyProperty { private get; set; }
}

public sealed class DerivedClass1 : Class1
{
}

public sealed class GeneratedModel
{
    public string Generated { get; set; } = "model";
}

public class InferredModelBase
{
}

public sealed class InferredModel : InferredModelBase
{
    public string Inferred { get; set; } = "inferred";
    public int Count { get; set; } = 42;
    public Task PlainTask { get; set; } = Task.CompletedTask;
    public ValueTask<int> ValueTask { get; set; }
    public string NotAProperty() => "method";
}

public sealed class TypedMembersModel
{
    public DateTime Date { get; set; } = new DateTime(2026, 3, 5, 14, 7, 0, DateTimeKind.Utc);
    public string Text { get; set; } = "text";
    public long Number { get; set; } = 2;
    public decimal Decimal { get; set; } = 1.5m;
    public bool Flag { get; set; } = true;
    public int Count { get; set; } = 3;
    public DateTime DateField = new DateTime(2026, 3, 5, 14, 7, 0, DateTimeKind.Utc);
    public string TextField = "text";
}

public sealed class DefaultInferredModel
{
    public string Value => "default";
}

public sealed class GeneratedTemplateOptionsBuilder : TemplateOptionsBuilder, ITemplateOptionsMemberAccessorRegistrar
{
    void ITemplateOptionsMemberAccessorRegistrar.RegisterMemberAccessors(TemplateOptionsBuilder builder)
    {
        builder.ConfigureMemberAccess(strategy => strategy.Register(typeof(GeneratedModel), "*", new FixedMemberAccessor("generated")));
    }
}

public sealed class ResolvingMemberAccessor : MemberAccessor
{
    public MemberAccessor Property1 { get; } = new FixedMemberAccessor("dedicated");

    public override ValueTask<FluidValue> GetAsync(object obj, string name, TemplateContext context)
        => CreateValueTask("wildcard", context);

    public override MemberAccessor ResolveMember(string name, StringComparer comparer)
        => comparer.Equals(name, nameof(Class1.Property1)) ? Property1 : this;
}

public sealed class RegisteredPerson
{
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public int Age { get; set; }
}

[FluidRegister(typeof(RegisteredPerson))]
public partial class RegisteredPersonOptionsBuilder : TemplateOptionsBuilder
{
}

public sealed class FixedMemberAccessor : MemberAccessor
{
    private readonly string _value;

    public FixedMemberAccessor(string value)
    {
        _value = value;
    }

    public override ValueTask<FluidValue> GetAsync(object obj, string name, TemplateContext context)
        => CreateValueTask(_value, context);
}
