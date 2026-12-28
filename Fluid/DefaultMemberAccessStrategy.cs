using System.ComponentModel;
using Fluid.Accessors;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Fluid;

public class DefaultMemberAccessStrategy : MemberAccessStrategy
{
    internal record struct ReflectedAccessorKey(Type Type, string Name, StringComparer StringComparer);

    private sealed class ReflectionCache
    {
        public ReflectionCache(object registrationToken)
        {
            RegistrationToken = registrationToken;
        }

        public object RegistrationToken { get; }
        public volatile Dictionary<ReflectedAccessorKey, MemberAccessor> Accessors = [];
        public volatile Dictionary<Type, TypeRegistrations> TypeRegistrations = [];
    }

    /// <summary>
    /// The registrations that apply to the members of a type: its own and the ones of its base types and interfaces.
    /// </summary>
    private sealed class TypeRegistrations
    {
        private static readonly TypeRegistrations _empty = new();

        // The registered names, the ones of the closest type first.
        private readonly Dictionary<string, MemberAccessor> _exactNames = new(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, MemberAccessor>> _names = [];

        /// <summary>
        /// The wildcard accessor registered for the type itself.
        /// </summary>
        public MemberAccessor Wildcard { get; private set; }

        /// <summary>
        /// The wildcard accessors registered for the base types and interfaces of the type, or <c>null</c>.
        /// </summary>
        public List<KeyValuePair<Type, MemberAccessor>> InheritedWildcards { get; private set; }

        public static TypeRegistrations Create(Dictionary<Type, Dictionary<string, MemberAccessor>> registrations, Type type)
        {
            TypeRegistrations result = null;

            Add(type);

            for (var baseType = type.BaseType; baseType != typeof(object) && baseType != null; baseType = baseType.BaseType)
            {
                Add(baseType);
            }

            foreach (var interfaceType in type.GetInterfaces())
            {
                Add(interfaceType);
            }

            return result ?? _empty;

            void Add(Type registeredType)
            {
                if (!registrations.TryGetValue(registeredType, out var accessors))
                {
                    return;
                }

                result ??= new TypeRegistrations();

                foreach (var registration in accessors)
                {
                    if (registration.Key != "*")
                    {
                        if (!result._exactNames.ContainsKey(registration.Key))
                        {
                            result._exactNames.Add(registration.Key, registration.Value);
                            result._names.Add(registration);
                        }
                    }
                    else if (registeredType == type)
                    {
                        result.Wildcard = registration.Value;
                    }
                    else
                    {
                        (result.InheritedWildcards ??= []).Add(new(registeredType, registration.Value));
                    }
                }
            }
        }

        public bool TryGetExactName(string name, out MemberAccessor accessor)
            => _exactNames.TryGetValue(name, out accessor);

        /// <summary>
        /// Finds a registered name like the name of a discovered member, such that writing it differently can't skip
        /// its accessor. It only relies on <see cref="StringComparer.Equals(string, string)"/>, as discovered members do.
        /// </summary>
        public MemberAccessor FindEquivalentName(string name, StringComparer stringComparer)
        {
            if (!ReferenceEquals(stringComparer, StringComparer.Ordinal))
            {
                foreach (var registration in _names)
                {
                    if (stringComparer.Equals(registration.Key, name))
                    {
                        return registration.Value.ResolveMember(name, stringComparer);
                    }
                }
            }

            return null;
        }
    }

    private sealed class AccessorCacheState
    {
        public AccessorCacheState(object registrations, object generatedRegistrations)
        {
            Registrations = registrations;
            GeneratedRegistrations = generatedRegistrations;
        }

        public object Registrations { get; }
        public object GeneratedRegistrations { get; }
    }

    private static readonly bool _dynamicCodeSupported = IsDynamicCodeSupported();

    private volatile Dictionary<Type, Dictionary<string, MemberAccessor>> _registrations = [];
    private volatile Dictionary<Type, GeneratedMemberAccessorRegistration[]> _generatedRegistrations = [];
    private volatile object _generatedRegistryToken = GeneratedMemberAccessorRegistry.CacheToken;
    private volatile Type _lastGeneratedType;
    private volatile ReflectionCache _reflectionCache;
    private volatile AccessorCacheState _accessorCacheState;
    private volatile bool _readOnly;

    // Only the exact type opts in. A derived strategy may override GetAccessor to resolve from its
    // own source, which these maps -- and therefore the token -- would not reflect; it would then serve
    // a stale accessor forever. Subclasses give up the caching, not correctness.
    private readonly bool _accessorCachingSupported;

    public DefaultMemberAccessStrategy()
    {
        _accessorCachingSupported = GetType() == typeof(DefaultMemberAccessStrategy);
        _accessorCacheState = new AccessorCacheState(_registrations, _generatedRegistrations);
        _reflectionCache = new ReflectionCache(_accessorCacheState);
    }

    protected internal override object AccessorCacheToken
        => _accessorCachingSupported ? GetAccessorCacheState(_registrations, _generatedRegistrations) : null;

    /// <summary>
    /// Registers an accessor emitted by the Fluid source generator.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterSourceGeneratedAccessor(Type type, MemberAccessor accessor, params string[] memberNames)
        => GeneratedMemberAccessorRegistry.Register(type, accessor, memberNames);

    public override MemberAccessor GetAccessor(Type type, string name, StringComparer stringComparer)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(stringComparer);

        var registrations = _registrations;
        var generatedRegistrations = _generatedRegistrations;
        var reflectionCache = GetReflectionCache(GetAccessorCacheState(registrations, generatedRegistrations));
        MemberAccessor accessor;

        // Names and wildcards are registered explicitly, so they are used before the discovered members.
        TypeRegistrations typeRegistrations = null;

        if (registrations.Count > 0)
        {
            typeRegistrations = GetTypeRegistrations(reflectionCache, registrations, type);

            // An accessor can dedicate one to the member, which callers then cache.
            if (typeRegistrations.TryGetExactName(name, out accessor))
            {
                return accessor.ResolveMember(name, stringComparer);
            }

            if (typeRegistrations.Wildcard is not null)
            {
                // Any name can be requested from a wildcard accessor, so these aren't added to the cache.
                return typeRegistrations.FindEquivalentName(name, stringComparer)
                    ?? typeRegistrations.Wildcard.ResolveMember(name, stringComparer);
            }
        }

        var key = new ReflectedAccessorKey(type, name, stringComparer);

        if (reflectionCache.Accessors.TryGetValue(key, out accessor))
        {
            return accessor;
        }

        accessor = typeRegistrations?.FindEquivalentName(name, stringComparer)
            ?? GetInheritedWildcardAccessor(typeRegistrations, type, name, stringComparer)
            ?? GetGeneratedAccessor(generatedRegistrations, type, name, stringComparer)
            ?? GetMemberAccessor(type, name, stringComparer)
            ?? GetAccessorUnlikely(registrations, type, name, stringComparer);

        AddReflectedAccessor(reflectionCache, key, accessor);
        return accessor;
    }

    private static TypeRegistrations GetTypeRegistrations(
        ReflectionCache reflectionCache,
        Dictionary<Type, Dictionary<string, MemberAccessor>> registrations,
        Type type)
    {
        while (true)
        {
            var typeRegistrations = reflectionCache.TypeRegistrations;

            if (typeRegistrations.TryGetValue(type, out var result))
            {
                return result;
            }

            var updated = new Dictionary<Type, TypeRegistrations>(typeRegistrations)
            {
                [type] = TypeRegistrations.Create(registrations, type)
            };

            Interlocked.CompareExchange(ref reflectionCache.TypeRegistrations, updated, typeRegistrations);
        }
    }

    /// <summary>
    /// Gets the wildcard accessor of the closest base type or interface that declares the member. The members that the
    /// type adds aren't known by these accessors, for instance when only a base type uses the source generator.
    /// </summary>
    private static MemberAccessor GetInheritedWildcardAccessor(
        TypeRegistrations typeRegistrations,
        Type type,
        string name,
        StringComparer stringComparer)
    {
        if (typeRegistrations?.InheritedWildcards is not { } wildcards || FindMember(type, name, stringComparer) is not { } member)
        {
            return null;
        }

        // An overriding property is declared by the type that introduced it, contrary to one that hides another.
        var declaringType = member is PropertyInfo propertyInfo
            ? propertyInfo.GetGetMethod().GetBaseDefinition().DeclaringType
            : member.DeclaringType;

        foreach (var wildcard in wildcards)
        {
            if (wildcard.Key.IsInterface
                ? DeclaresMember(wildcard.Key, name, stringComparer)
                : declaringType.IsAssignableFrom(wildcard.Key))
            {
                return wildcard.Value.ResolveMember(name, stringComparer);
            }
        }

        return null;

        static bool DeclaresMember(Type interfaceType, string name, StringComparer stringComparer)
        {
            if (FindMember(interfaceType, name, stringComparer) is not null)
            {
                return true;
            }

            // Reflection doesn't return the members of the interfaces that an interface extends.
            foreach (var parent in interfaceType.GetInterfaces())
            {
                if (FindMember(parent, name, stringComparer) is not null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static MemberAccessor GetGeneratedAccessor(
        Dictionary<Type, GeneratedMemberAccessorRegistration[]> generatedRegistrations,
        Type type,
        string name,
        StringComparer stringComparer)
    {
        if (generatedRegistrations.TryGetValue(type, out var generatedAccessors))
        {
            foreach (var generatedAccessor in generatedAccessors)
            {
                if (generatedAccessor.CanAccess(name, stringComparer))
                {
                    return generatedAccessor.Accessor;
                }
            }
        }

        return null;
    }

    // Finds a readable public property, or else a public field.
    private static MemberInfo FindMember(Type type, string name, StringComparer stringComparer)
    {
        foreach (var propertyInfo in type.GetTypeInfo().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (propertyInfo.GetIndexParameters().Length > 0)
            {
                // Indexed property...
                continue;
            }

            if (propertyInfo.GetGetMethod() == null)
            {
                // Write-only property...
                continue;
            }

            // Use the comparer to match a property name
            if (stringComparer.Equals(propertyInfo.Name, name))
            {
                return propertyInfo;
            }
        }

        foreach (var fieldInfo in type.GetTypeInfo().GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            // Use the comparer to match a field name
            if (stringComparer.Equals(fieldInfo.Name, name))
            {
                return fieldInfo;
            }
        }

        return null;
    }

    private static MemberAccessor GetMemberAccessor(Type type, string name, StringComparer stringComparer)
    {
        switch (FindMember(type, name, stringComparer))
        {
            case PropertyInfo propertyInfo:
                if (propertyInfo.PropertyType.IsGenericType && propertyInfo.PropertyType.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    return new AsyncDelegateAccessor(async (o, n) =>
                    {
                        var asyncValue = (Task)propertyInfo.GetValue(o);
                        await asyncValue.ConfigureAwait(false);
                        return ((dynamic)asyncValue).Result;
                    });
                }

                if (propertyInfo.GetGetMethod().IsStatic)
                {
                    // For static properties, use DelegateAccessor that ignores the instance
                    return new DelegateAccessor((o, n) => propertyInfo.GetValue(null));
                }

                return _dynamicCodeSupported
                    ? new PropertyInfoAccessor(propertyInfo)
                    : new ReflectionPropertyInfoAccessor(propertyInfo);

            case FieldInfo fieldInfo:
                if (fieldInfo.FieldType.IsGenericType && fieldInfo.FieldType.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    return new AsyncDelegateAccessor(async (o, n) =>
                    {
                        var asyncValue = (Task)fieldInfo.GetValue(o);
                        await asyncValue.ConfigureAwait(false);
                        return ((dynamic)asyncValue).Result;
                    });
                }

                if (fieldInfo.IsStatic)
                {
                    // For static fields, use DelegateAccessor that ignores the instance
                    return new DelegateAccessor((o, n) => fieldInfo.GetValue(null));
                }

                return _dynamicCodeSupported
                    ? new FieldInfoAccessor(fieldInfo)
                    : new ReflectionFieldInfoAccessor(fieldInfo);

            default:
                return null;
        }
    }

    private static bool IsDynamicCodeSupported()
    {
#if NETSTANDARD2_0
        var runtimeFeatureType = Type.GetType("System.Runtime.CompilerServices.RuntimeFeature, System.Runtime");
        var property = runtimeFeatureType?.GetProperty("IsDynamicCodeSupported", BindingFlags.Public | BindingFlags.Static);

        if (property?.PropertyType == typeof(bool))
        {
            return (bool)property.GetValue(null);
        }

        return true;
#else
        return RuntimeFeature.IsDynamicCodeSupported;
#endif
    }

    // Creates accessors based on base types and interfaces. Registered names have already been searched.
    private static MemberAccessor GetAccessorUnlikely(
        Dictionary<Type, Dictionary<string, MemberAccessor>> registrations,
        Type type,
        string name,
        StringComparer stringComparer)
    {
        var currentType = type.GetTypeInfo().BaseType;
        while (currentType != typeof(object) && currentType != null)
        {
            if (TryGetWildcardAccessor(registrations, currentType, name, stringComparer, out var accessor))
            {
                return accessor;
            }

            accessor = GetMemberAccessor(currentType, name, stringComparer);
            if (accessor != null)
            {
                return accessor;
            }

            currentType = currentType.GetTypeInfo().BaseType;
        }

        // Search for accessors defined on interfaces
        foreach (var interfaceType in type.GetTypeInfo().GetInterfaces())
        {
            if (TryGetWildcardAccessor(registrations, interfaceType, name, stringComparer, out var accessor))
            {
                return accessor;
            }

            accessor = GetMemberAccessor(interfaceType, name, stringComparer);
            if (accessor != null)
            {
                return accessor;
            }
        }

        return null;

        static bool TryGetWildcardAccessor(
            Dictionary<Type, Dictionary<string, MemberAccessor>> registrations,
            Type type,
            string name,
            StringComparer stringComparer,
            out MemberAccessor accessor)
        {
            if (registrations.TryGetValue(type, out var accessors) && accessors.TryGetValue("*", out accessor))
            {
                accessor = accessor.ResolveMember(name, stringComparer);
                return true;
            }

            accessor = null;
            return false;
        }
    }

    internal override void MakeReadOnly() => _readOnly = true;

    public override void Register(Type type, string name, MemberAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(name);

        if (_readOnly)
        {
            throw new InvalidOperationException("The member access strategy is read-only. Register members with TemplateOptionsBuilder before building the options.");
        }

        while (true)
        {
            var registrations = _registrations;
            var accessors = registrations.TryGetValue(type, out var existing)
                ? new Dictionary<string, MemberAccessor>(existing, StringComparer.Ordinal)
                : new Dictionary<string, MemberAccessor>(StringComparer.Ordinal);

            accessors[name] = accessor;

            var updated = new Dictionary<Type, Dictionary<string, MemberAccessor>>(registrations)
            {
                [type] = accessors
            };

            if (ReferenceEquals(
                Interlocked.CompareExchange(ref _registrations, updated, registrations),
                registrations))
            {
                _reflectionCache = new ReflectionCache(GetAccessorCacheState(updated, _generatedRegistrations));
                return;
            }
        }
    }

    internal override void RegisterGeneratedAccessor(Type type)
    {
        while (true)
        {
            var registryToken = GeneratedMemberAccessorRegistry.CacheToken;
            var generatedRegistrations = _generatedRegistrations;

            if (ReferenceEquals(_generatedRegistryToken, registryToken))
            {
                if (ReferenceEquals(_lastGeneratedType, type))
                {
                    return;
                }

                if (generatedRegistrations.ContainsKey(type))
                {
                    _lastGeneratedType = type;
                    return;
                }
            }

            var accessors = GeneratedMemberAccessorRegistry.GetAccessors(type, out registryToken);
            if (accessors is null)
            {
                _generatedRegistryToken = registryToken;
                return;
            }

            if (generatedRegistrations.TryGetValue(type, out var registeredAccessors) &&
                ReferenceEquals(registeredAccessors, accessors))
            {
                _generatedRegistryToken = registryToken;
                _lastGeneratedType = type;
                return;
            }

            var updated = new Dictionary<Type, GeneratedMemberAccessorRegistration[]>(generatedRegistrations)
            {
                [type] = accessors
            };

            if (ReferenceEquals(
                Interlocked.CompareExchange(ref _generatedRegistrations, updated, generatedRegistrations),
                generatedRegistrations))
            {
                _generatedRegistryToken = registryToken;
                _lastGeneratedType = type;
                _reflectionCache = new ReflectionCache(GetAccessorCacheState(_registrations, updated));
                return;
            }
        }
    }

    private ReflectionCache GetReflectionCache(object registrationToken)
    {
        while (true)
        {
            var reflectionCache = _reflectionCache;
            if (ReferenceEquals(reflectionCache.RegistrationToken, registrationToken))
            {
                return reflectionCache;
            }

            var updated = new ReflectionCache(registrationToken);
            if (ReferenceEquals(
                Interlocked.CompareExchange(ref _reflectionCache, updated, reflectionCache),
                reflectionCache))
            {
                return updated;
            }
        }
    }

    private AccessorCacheState GetAccessorCacheState(object registrations, object generatedRegistrations)
    {
        while (true)
        {
            var state = _accessorCacheState;

            if (ReferenceEquals(state.Registrations, registrations) &&
                ReferenceEquals(state.GeneratedRegistrations, generatedRegistrations))
            {
                return state;
            }

            var updated = new AccessorCacheState(registrations, generatedRegistrations);
            if (ReferenceEquals(
                Interlocked.CompareExchange(ref _accessorCacheState, updated, state),
                state))
            {
                return updated;
            }
        }
    }

    private static void AddReflectedAccessor(
        ReflectionCache reflectionCache,
        ReflectedAccessorKey key,
        MemberAccessor accessor)
    {
        while (true)
        {
            var reflectedAccessors = reflectionCache.Accessors;

            if (reflectedAccessors.ContainsKey(key))
            {
                return;
            }

            var updated = new Dictionary<ReflectedAccessorKey, MemberAccessor>(reflectedAccessors)
            {
                [key] = accessor
            };

            if (ReferenceEquals(
                Interlocked.CompareExchange(ref reflectionCache.Accessors, updated, reflectedAccessors),
                reflectedAccessors))
            {
                return;
            }
        }
    }
}
