using Fluid.Values;

namespace Fluid.Accessors;

internal abstract class Invoker
{
    public abstract FluidValue Invoke(object target, TemplateOptions options);
}

internal sealed class Invoker<T, TResult> : Invoker
{
    private readonly Func<T, TResult> _d;
    private readonly Func<TResult, TemplateOptions, FluidValue> _converter;

    public Invoker(Delegate d, Func<TResult, TemplateOptions, FluidValue> converter)
    {
        _d = (Func<T, TResult>)d;
        _converter = converter;
    }

    public override FluidValue Invoke(object target, TemplateOptions options)
    {
        var result = _d((T)target);
        if (result is null)
        {
            return null;
        }

        // The typed converter skips the value converters of the options, so it is only used without them.
        return _converter != null && !options.HasValueConverters
            ? _converter(result, options)
            : FluidValue.Create(result, options);
    }
}
