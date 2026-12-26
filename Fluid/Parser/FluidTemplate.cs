using System.Text.Encodings.Web;
using Fluid.Ast;
using Fluid.SourceGeneration;
using Fluid.Utils;

namespace Fluid.Parser;

public sealed class FluidTemplate : IFluidTemplate, IStatementList
{
    public FluidTemplate(params Statement[] statements)
    {
        Statements = statements ?? [];
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public FluidTemplate(IReadOnlyList<Statement> statements)
    {
        Statements = statements ?? throw new ArgumentNullException(nameof(statements));
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public IReadOnlyList<Statement> Statements { get; }

    /// <summary>
    /// Gets whether this template can read an outer <c>forloop</c> variable, such as the one exposed by
    /// <c>render ... for</c>.
    /// </summary>
    internal bool UsesOuterForLoop { get; }

    public ValueTask RenderAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(context);

        context.CancellationToken.ThrowIfCancellationRequested();
        output = LimitedFluidOutput.Create(output, context.MaxOutputSize);

        context.EnterRender(output);
        var exitRender = true;

        try
        {
            var count = Statements.Count;
            for (var i = 0; i < count; i++)
            {
                var statement = Statements[i];

                if (statement is TextSpanStatement textSpan)
                {
                    textSpan.WriteText(output, context);
                    continue;
                }

                if (statement is OutputStatement outputStatement)
                {
                    var outputTask = outputStatement.WriteOutputAsync(output, encoder, context);
                    if (!outputTask.IsCompletedSuccessfully)
                    {
                        exitRender = false;
                        return AwaitedOutput(
                            outputTask,
                            output,
                            encoder,
                            context,
                            Statements,
                            startIndex: i + 1);
                    }

                    continue;
                }

                var task = statement.WriteToAsync(output, encoder, context);
                if (!task.IsCompletedSuccessfully)
                {
                    // The awaited continuation takes over leaving the render.
                    exitRender = false;
                    return Awaited(
                        task,
                        output,
                        encoder,
                        context,
                        Statements,
                        startIndex: i + 1);
                }

                // Like Liquid, a break or continue outside of a loop ends the template.
                if (task.Result != Completion.Normal)
                {
                    break;
                }
            }
        }
        finally
        {
            if (exitRender)
            {
                context.ExitRender();
            }
        }

        context.CancellationToken.ThrowIfCancellationRequested();

        // A partial leaves the flush to the render it is part of.
        if (context.IsFlushedByEnclosingRender(output))
        {
            return default;
        }

        return output.FlushAsync();
    }

    private static async ValueTask AwaitedOutput(
        ValueTask task,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context,
        IReadOnlyList<Statement> statements,
        int startIndex)
    {
        try
        {
            await task;
            var completion = Completion.Normal;
            for (var i = startIndex; i < statements.Count && completion == Completion.Normal; i++)
            {
                completion = await statements[i].WriteToAsync(output, encoder, context);
            }
        }
        finally
        {
            context.ExitRender();
        }

        context.CancellationToken.ThrowIfCancellationRequested();

        if (!context.IsFlushedByEnclosingRender(output))
        {
            await output.FlushAsync();
        }
    }

    private static async ValueTask Awaited(
        ValueTask<Completion> task,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context,
        IReadOnlyList<Statement> statements,
        int startIndex)
    {
        try
        {
            var completion = await task;
            for (var i = startIndex; i < statements.Count && completion == Completion.Normal; i++)
            {
                completion = await statements[i].WriteToAsync(output, encoder, context);
            }
        }
        finally
        {
            context.ExitRender();
        }

        context.CancellationToken.ThrowIfCancellationRequested();

        if (!context.IsFlushedByEnclosingRender(output))
        {
            await output.FlushAsync();
        }
    }
}
