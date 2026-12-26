using Fluid.Ast;
using Fluid.SourceGeneration;
using Fluid.Utils;
using System.Text.Encodings.Web;

namespace Fluid.Parser;

public sealed class CompositeFluidTemplate : IFluidTemplate, IStatementList
{
    public CompositeFluidTemplate(params IFluidTemplate[] templates)
    {
        Templates = new List<IFluidTemplate>(templates);
        Statements = CollectStatements(templates);
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public CompositeFluidTemplate(IReadOnlyList<IFluidTemplate> templates)
    {
        Templates = new List<IFluidTemplate>(templates);
        Statements = CollectStatements(templates);
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public IReadOnlyList<IFluidTemplate> Templates { get; }

    public IReadOnlyList<Statement> Statements { get; }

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
                var task = Statements[i].WriteToAsync(output, encoder, context);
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
            await task;
            for (var i = startIndex; i < statements.Count; i++)
            {
                await statements[i].WriteToAsync(output, encoder, context);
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

    private static List<Statement> CollectStatements(IEnumerable<IFluidTemplate> templates)
    {
        var statements = new List<Statement>();

        foreach (var template in templates)
        {
            if (template is IStatementList statementList)
            {
                statements.AddRange(statementList.Statements);
            }
        }

        return statements;
    }
}
