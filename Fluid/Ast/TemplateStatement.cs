using System.Text.Encodings.Web;

namespace Fluid.Ast;

/// <summary>
/// Renders a template that doesn't expose its statements, such as a compiled template or a custom
/// <see cref="IFluidTemplate"/>, as part of a list of statements.
/// </summary>
/// <remarks>
/// It isn't created by the parser: a <see cref="Fluid.Parser.CompositeFluidTemplate"/> adds one for each of its templates
/// that isn't an <see cref="IStatementList"/>. What the template contains is not known, so it can't be visited.
/// </remarks>
public sealed class TemplateStatement : Statement
{
    internal TemplateStatement(IFluidTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        Template = template;
    }

    public IFluidTemplate Template { get; }

    public override ValueTask<Completion> WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        static async ValueTask<Completion> Awaited(ValueTask task, TemplateContext context)
        {
            await task;
            return ForStatement.PopPendingInterrupt(context);
        }

        context.IncrementSteps();

        var task = Template.RenderAsync(output, encoder, context);
        if (!task.IsCompletedSuccessfully)
        {
            return Awaited(task, context);
        }

        // Observe the result, the task may be backed by a pooled source.
        task.GetAwaiter().GetResult();

        // The template can render another one that ends with interrupts still pending.
        return FromCompletion(ForStatement.PopPendingInterrupt(context));
    }

    protected internal override Statement Accept(AstVisitor visitor) => visitor.VisitTemplateStatement(this);
}
