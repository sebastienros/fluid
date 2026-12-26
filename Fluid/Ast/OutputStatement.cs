using System.Text.Encodings.Web;
using Fluid.Values;
using Fluid.SourceGeneration;

namespace Fluid.Ast;

public sealed class OutputStatement : Statement, ISynchronousSourceable
{
    public OutputStatement(Expression expression)
    {
        Expression = expression;
    }

    public Expression Expression { get; }

    public IReadOnlyList<FilterExpression> Filters { get; }

    internal ValueTask WriteOutputAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        static async ValueTask Awaited(
            ValueTask<FluidValue> t,
            IFluidOutput o,
            TextEncoder enc,
            TemplateContext ctx)
        {
            var value = await t;
            await value.WriteToAsync(o, enc, ctx);
        }

        context.IncrementSteps();

        var task = Expression.EvaluateAsync(context);
        if (task.IsCompletedSuccessfully)
        {
            return task.Result.WriteToAsync(output, encoder, context);
        }

        return Awaited(task, output, encoder, context);
    }

    public override ValueTask<Completion> WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        static async ValueTask<Completion> Awaited(
            ValueTask<FluidValue> t,
            IFluidOutput o,
            TextEncoder enc,
            TemplateContext ctx)
        {
            var value = await t;
            await value.WriteToAsync(o, enc, ctx);
            return Completion.Normal;
        }

        context.IncrementSteps();

        var task = Expression.EvaluateAsync(context);
        if (task.IsCompletedSuccessfully)
        {
            var valueTask = task.Result.WriteToAsync(output, encoder, context);

            if (valueTask.IsCompletedSuccessfully)
            {
                return Statement.NormalCompletion;
            }

            return AwaitedWriteTo(valueTask);

            static async ValueTask<Completion> AwaitedWriteTo(ValueTask t)
            {
                await t;
                return Completion.Normal;
            }
        }

        return Awaited(task, output, encoder, context);
    }

    protected internal override Statement Accept(AstVisitor visitor) => visitor.VisitOutputStatement(this);

    bool ISynchronousSourceable.IsSynchronous => true;

    public void WriteTo(SourceGenerationContext context)
    {
        var exprMethod = context.GetExpressionMethodName(Expression);

        context.WriteLine($"{context.ContextName}.IncrementSteps();");

        context.WriteLine($"var task = {exprMethod}({context.ContextName});");
        context.WriteLine("if (task.IsCompletedSuccessfully)");
        context.WriteLine("{");
        using (context.Indent())
        {
            context.WriteLine($"var valueTask = task.Result.WriteToAsync({context.WriterName}, {context.EncoderName}, {context.ContextName});");
            context.WriteLine("if (valueTask.IsCompletedSuccessfully)");
            context.WriteLine("{");
            using (context.Indent())
            {
                context.WriteLine("return new ValueTask<Completion>(Completion.Normal);");
            }
            context.WriteLine("}");

            context.WriteLine("return AwaitedWriteTo(valueTask);");
            context.WriteLine();
            context.WriteLine("static async ValueTask<Completion> AwaitedWriteTo(ValueTask t)");
            context.WriteLine("{");
            using (context.Indent())
            {
                context.WriteLine("await t;");
                context.WriteLine("return Completion.Normal;");
            }
            context.WriteLine("}");
        }
        context.WriteLine("}");

        context.WriteLine($"return Awaited(task, {context.WriterName}, {context.EncoderName}, {context.ContextName});");
        context.WriteLine();
        context.WriteLine("static async ValueTask<Completion> Awaited(ValueTask<FluidValue> t, IFluidOutput w, TextEncoder enc, TemplateContext ctx)");
        context.WriteLine("{");
        using (context.Indent())
        {
            context.WriteLine("var value = await t;");
            context.WriteLine("await value.WriteToAsync(w, enc, ctx);");
            context.WriteLine("return Completion.Normal;");
        }
        context.WriteLine("}");
    }
}
