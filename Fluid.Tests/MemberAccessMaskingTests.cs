using System;
using System.Threading.Tasks;
using Fluid.Values;
using Xunit;

namespace Fluid.Tests;

// An accessor registered to mask or replace a member must be used whatever way a template reads the member.
public class MemberAccessMaskingTests
{
    private const string Mask = "***";
    private const string Secret = "secret";

    private static readonly FluidParser _parser = new FluidParser();

    private static readonly Action<MemberAccessStrategy> _maskBase =
        static strategy => strategy.Register<Account, object>("ApiKey", static (_, _) => Mask);

    private static TemplateOptions Options(Action<MemberAccessStrategy> configure, StringComparer comparer = null)
    {
        var builder = new TemplateOptionsBuilder().ConfigureMemberAccess(configure);

        if (comparer != null)
        {
            builder.WithModelNamesComparer(comparer);
        }

        return builder.Build();
    }

    private static string Render(string source, object value, TemplateOptions options)
        => _parser.Parse(source).Render(new TemplateContext(options).SetValue("c", value).SetValue("list", new[] { value }));

    [Theory]
    [InlineData("{{ c.ApiKey }}")]
    [InlineData("{{ c.apikey }}")]
    [InlineData("{{ c.APIKEY }}")]
    [InlineData("{{ c['apiKey'] }}")]
    [InlineData("{{ list | map: 'apikey' }}")]
    [InlineData("{% assign name = 'apikey' %}{{ c[name] }}")]
    public void RegisteredNamesUseTheModelNamesComparer(string source)
    {
        Assert.Equal(Mask, Render(source, new Account(), Options(_maskBase)));
        Assert.Equal(Mask, Render(source, new Admin(), Options(_maskBase)));
    }

    [Fact]
    public void RegisteredNamesUseTheNamingPolicyOfTheComparer()
    {
        Assert.Equal(Mask, Render("{{ c.apiKey }}", new Account(), Options(_maskBase, StringComparers.CamelCase)));
        Assert.Equal(Mask, Render("{{ c.api_key }}", new Account(), Options(_maskBase, StringComparers.SnakeCase)));
    }

    [Fact]
    public void RegisteredNamesAreCaseSensitiveWithAnOrdinalComparer()
    {
        var options = Options(_maskBase, StringComparer.Ordinal);

        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new Account(), options));
        Assert.Equal("", Render("{{ c.apikey }}", new Account(), options));
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new Admin(), options));
    }

    [Fact]
    public void RegisteredNamesApplyToTheMembersOfTheModel()
    {
        Assert.Equal(Mask, _parser.Parse("{{ apikey }}").Render(new TemplateContext((object)new Account(), Options(_maskBase))));
        Assert.Equal(Mask, _parser.Parse("{{ apikey }}").Render(new TemplateContext((object)new Admin(), Options(_maskBase))));
    }

    [Fact]
    public void TheExactNameIsPreferred()
    {
        var options = Options(static strategy =>
        {
            strategy.Register<Account, object>("APIKEY", static (_, _) => "upper");
            strategy.Register<Account, object>("apikey", static (_, _) => "lower");
        });

        Assert.Equal("lower upper", Render("{{ c.apikey }} {{ c.APIKEY }}", new Account(), options));
        Assert.DoesNotContain(Secret, Render("{{ c.ApiKey }}", new Account(), options));
    }

    [Fact]
    public void RegisteredNamesApplyToDerivedTypes()
    {
        var options = Options(_maskBase);

        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new Admin(), options));
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new SuperAdmin(), options));
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new OverridingAccount(), options));
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new HidingAccount(), options));

        // Other members are still discovered.
        Assert.Equal("name role", Render("{{ c.Name }} {{ c.Role }}", new Admin(), options));
    }

    [Fact]
    public void RegisteredNamesApplyToImplementationsOfAnInterface()
    {
        var options = Options(static strategy => strategy.Register<IAccount, object>("ApiKey", static (_, _) => Mask));

        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new Account(), options));
        Assert.Equal(Mask, Render("{{ c.apikey }}", new Admin(), options));
    }

    [Fact]
    public void TheClosestTypeIsPreferred()
    {
        var options = Options(static strategy =>
        {
            strategy.Register<IAccount, object>("ApiKey", static (_, _) => "interface");
            strategy.Register<Account, object>("ApiKey", static (_, _) => "base");
            strategy.Register<Admin, object>("ApiKey", static (_, _) => "derived");
        });

        Assert.Equal("base", Render("{{ c.ApiKey }}", new Account(), options));
        Assert.Equal("derived", Render("{{ c.ApiKey }}", new Admin(), options));
        Assert.Equal("derived", Render("{{ c.ApiKey }}", new SuperAdmin(), options));
        Assert.Equal("base", Render("{{ c.ApiKey }}", new OverridingAccount(), options));
    }

    [Fact]
    public void RegisteredNamesArePreferredToWildcards()
    {
        // This is how the source generator registers a type.
        var options = Options(static strategy =>
        {
            strategy.Register<Account, object>("ApiKey", static (_, _) => Mask);
            strategy.Register<Account, object>(static (account, name) => account.ApiKey);
            strategy.Register<Admin, object>(static (admin, name) => admin.ApiKey);
        });

        Assert.Equal(Mask, Render("{{ c.apikey }}", new Account(), options));
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new Admin(), options));
        Assert.Equal(Mask, Render("{{ c.apikey }}", new Admin(), options));
    }

    [Theory]
    [InlineData("ApiKey")]
    [InlineData("apikey")]
    public void WildcardsApplyToInheritedMembers(string name)
    {
        var options = Options(static strategy => strategy.Register<Account, object>(static (_, _) => Mask));

        Assert.Equal(Mask, Render($"{{{{ c.{name} }}}}", new Admin(), options));
        Assert.Equal(Mask, Render($"{{{{ c.{name} }}}}", new OverridingAccount(), options));
        Assert.Equal(Mask, Render("{{ c.Field }}", new Admin(), options));

        // Members that are added by the derived type aren't covered.
        Assert.Equal("role", Render("{{ c.Role }}", new Admin(), options));
        Assert.Equal("hiding secret", Render($"{{{{ c.{name} }}}}", new HidingAccount(), options));

        // A name that isn't a member is still resolved by the wildcard.
        Assert.Equal(Mask, Render("{{ c.Other }}", new Admin(), options));
    }

    [Fact]
    public void AnInheritedMemberThatTheWildcardDoesNotHandleIsNil()
    {
        // Reading the member instead would show the ones that the accessor hides by returning null.
        var options = Options(static strategy => strategy.Register<Account, object>(
            static (_, name) => name == "Extra" ? "extra" : null));

        Assert.Equal("extra|", Render("{{ c.Extra }}|{{ c.Name }}", new Account(), options));
        Assert.Equal("extra||role", Render("{{ c.Extra }}|{{ c.Name }}|{{ c.Role }}", new Admin(), options));
    }

    [Theory]
    [InlineData("LastName")]
    [InlineData("lastName")]
    public void RegisteredNamesArePreferredToSourceGeneratedAccessors(string name)
    {
        var options = new RegisteredPersonOptionsBuilder()
            .WithModelNamesComparer(StringComparers.CamelCase)
            .ConfigureMemberAccess(static strategy => strategy.Register<RegisteredPerson, object>("LastName", static (_, _) => Mask))
            .Build();
        var person = new RegisteredPerson { FirstName = "Ada", LastName = Secret };

        Assert.Equal("Ada " + Mask, Render($"{{{{ c.firstName }}}} {{{{ c.{name} }}}}", person, options));
    }

    [Fact]
    public void WildcardsApplyToMembersInheritedFromAGenericType()
    {
        var options = Options(static strategy => strategy.Register<Generic<int>, object>(static (_, _) => Mask));

        Assert.Equal(Mask, Render("{{ c.Value }}", new ClosedGeneric(), options));
        Assert.Equal("own", Render("{{ c.Own }}", new ClosedGeneric(), options));
    }

    [Fact]
    public void WildcardsApplyToMembersOfAnInterface()
    {
        var options = Options(static strategy => strategy.Register<IPrivilegedAccount, object>(static (_, _) => Mask));

        // ApiKey is declared by an interface that IPrivilegedAccount extends.
        Assert.Equal(Mask, Render("{{ c.ApiKey }}", new PrivilegedAccount(), options));
        Assert.Equal(Mask, Render("{{ c.Level }}", new PrivilegedAccount(), options));
        Assert.Equal("own", Render("{{ c.Own }}", new PrivilegedAccount(), options));
    }

    [Fact]
    public void JsonUsesTheAccessorsOfBaseTypes()
    {
        var output = Render("{{ c | json }}", new Admin(), Options(_maskBase));

        Assert.Contains("\"ApiKey\":\"***\"", output);
        Assert.Contains("\"Role\":\"role\"", output);
        Assert.DoesNotContain(Secret, output);
    }

    [Theory]
    [InlineData("ApiKey")]
    [InlineData("apikey")]
    public void RegisteredNamesArePreferredToDetectedAccessors(string name)
    {
        DefaultMemberAccessStrategy.RegisterSourceGeneratedAccessor(typeof(DetectedAccount), new SecretAccessor(), "ApiKey", "Role");
        var options = Options(_maskBase);
        var context = new TemplateContext((object)new DetectedAccount(), options);

        Assert.Equal(Mask, _parser.Parse($"{{{{ {name} }}}}").Render(context));

        // Other members still use the detected accessor.
        Assert.Equal("detected secret", _parser.Parse("{{ Role }}").Render(context));

        // A wildcard on the base type covers the members it declares.
        options = Options(static strategy => strategy.Register<Account, object>(static (_, _) => Mask));
        context = new TemplateContext((object)new DetectedAccount(), options);
        Assert.Equal("*** detected secret", _parser.Parse($"{{{{ {name} }}}} {{{{ Role }}}}").Render(context));
    }

    [Fact]
    public void RegisteringANameReplacesAResolvedAccessor()
    {
        var strategy = new DefaultMemberAccessStrategy();
        var discovered = strategy.GetAccessor(typeof(Admin), "apikey", StringComparer.OrdinalIgnoreCase);
        Assert.NotNull(discovered);

        _maskBase(strategy);

        var masked = strategy.GetAccessor(typeof(Admin), "apikey", StringComparer.OrdinalIgnoreCase);
        Assert.NotSame(discovered, masked);
        Assert.Same(masked, strategy.GetAccessor(typeof(Account), "ApiKey", StringComparer.Ordinal));

        // The result depends on the comparer.
        Assert.Null(strategy.GetAccessor(typeof(Admin), "apikey", StringComparer.Ordinal));
    }

    public interface IAccount
    {
        string ApiKey { get; }
    }

    public class Account : IAccount
    {
        public string Field = "field " + Secret;
        public string Name { get; set; } = "name";
        public virtual string ApiKey { get; set; } = Secret;
    }

    public class Admin : Account
    {
        public string Role { get; set; } = "role";
    }

    public class SuperAdmin : Admin
    {
    }

    public class OverridingAccount : Account
    {
        public override string ApiKey { get; set; } = "overriding " + Secret;
    }

    public class HidingAccount : Account
    {
        public new string ApiKey { get; set; } = "hiding " + Secret;
    }

    public class DetectedAccount : Account
    {
        public string Role { get; set; } = "role";
    }

    public interface IPrivilegedAccount : IAccount
    {
        int Level { get; }
    }

    public class PrivilegedAccount : IPrivilegedAccount
    {
        public string ApiKey => Secret;
        public int Level => 1;
        public string Own => "own";
    }

    public class Generic<T>
    {
        public T Value { get; set; }
    }

    public class ClosedGeneric : Generic<int>
    {
        public string Own => "own";
    }

    private sealed class SecretAccessor : MemberAccessor
    {
        public override ValueTask<FluidValue> GetAsync(object obj, string name, TemplateContext context)
            => new(StringValue.Create("detected " + Secret));
    }
}
