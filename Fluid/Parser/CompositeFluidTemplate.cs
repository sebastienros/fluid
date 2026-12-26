using Fluid.Ast;
using Fluid.SourceGeneration;
using Fluid.Utils;
using System.Text.Encodings.Web;

namespace Fluid.Parser;

/// <summary>
/// Renders the statements of several templates one after the other, in the same scope.
/// </summary>
/// <remarks>
/// A <c>break</c> or <c>continue</c> outside of a loop ends the template it is in, and the next one still renders.
/// </remarks>
public sealed class CompositeFluidTemplate : IFluidTemplate, IStatementList
{
    // For each template, the index in Statements of the first statement after the ones of the template.
    private readonly int[] _templateEnds;

    public CompositeFluidTemplate(params IFluidTemplate[] templates)
    {
        Templates = new List<IFluidTemplate>(templates);
        Statements = CollectStatements(templates, out _templateEnds);
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public CompositeFluidTemplate(IReadOnlyList<IFluidTemplate> templates)
    {
        Templates = new List<IFluidTemplate>(templates);
        Statements = CollectStatements(templates, out _templateEnds);
        UsesOuterForLoop = ForLoopUsageAnalysis.AnalyzeForInterpreter(Statements);
    }

    public IReadOnlyList<IFluidTemplate> Templates { get; }

    /// <summary>
    /// Gets the statements of all the templates. A template that doesn't implement <see cref="IStatementList"/>, such as
    /// a compiled one, is a single <see cref="TemplateStatement"/>.
    /// </summary>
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
                        index: i);
                }

                if (task.Result != Completion.Normal)
                {
                    i = EndTemplate(i, context);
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

    private async ValueTask Awaited(
        ValueTask<Completion> task,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context,
        int index)
    {
        try
        {
            for (var i = index; i < Statements.Count; i++)
            {
                // The first statement is already running.
                var completion = await (i == index ? task : Statements[i].WriteToAsync(output, encoder, context));

                if (completion != Completion.Normal)
                {
                    i = EndTemplate(i, context);
                }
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

    /// <summary>
    /// Ends the template of a statement that returned an interrupt. Like Liquid, a break or continue outside of a loop
    /// ends the template it is in.
    /// </summary>
    /// <param name="index">The index of the statement.</param>
    /// <param name="context">The template context.</param>
    /// <returns>The index of the last statement of the template.</returns>
    private int EndTemplate(int index, TemplateContext context)
    {
        var template = 0;
        while (_templateEnds[template] <= index)
        {
            template++;
        }

        var end = _templateEnds[template];

        if (end < Statements.Count)
        {
            // The interrupts that reached the end of a template don't apply to the next one.
            while (context.HasPendingInterrupts)
            {
                context.PopInterrupt();
            }
        }

        return end - 1;
    }

    /// <summary>
    /// Applies a function to the statements of each template.
    /// </summary>
    /// <param name="rewrite">Returns the statements it is given when it doesn't change them.</param>
    /// <returns>A template with the new statements, or this one when none changed.</returns>
    internal CompositeFluidTemplate RewriteTemplates(Func<IReadOnlyList<Statement>, IReadOnlyList<Statement>> rewrite)
    {
        var updated = false;
        var rewritten = new IReadOnlyList<Statement>[_templateEnds.Length];
        var start = 0;

        for (var i = 0; i < _templateEnds.Length; i++)
        {
            var statements = new List<Statement>(_templateEnds[i] - start);
            for (; start < _templateEnds[i]; start++)
            {
                statements.Add(Statements[start]);
            }

            rewritten[i] = rewrite(statements);
            updated |= !ReferenceEquals(rewritten[i], statements);
        }

        if (!updated)
        {
            return this;
        }

        var templates = new IFluidTemplate[rewritten.Length];
        for (var i = 0; i < rewritten.Length; i++)
        {
            templates[i] = new FluidTemplate(rewritten[i]);
        }

        return new CompositeFluidTemplate(templates);
    }

    private static List<Statement> CollectStatements(IReadOnlyList<IFluidTemplate> templates, out int[] templateEnds)
    {
        var statements = new List<Statement>();
        var ends = new List<int>(templates.Count);

        foreach (var template in templates)
        {
            if (template is CompositeFluidTemplate composite)
            {
                foreach (var end in composite._templateEnds)
                {
                    ends.Add(statements.Count + end);
                }

                statements.AddRange(composite.Statements);
            }
            else if (template is IStatementList statementList)
            {
                statements.AddRange(statementList.Statements);
                ends.Add(statements.Count);
            }
            else
            {
                // A compiled or custom template, whose statements are not known.
                statements.Add(new TemplateStatement(template));
                ends.Add(statements.Count);
            }
        }

        templateEnds = ends.ToArray();

        return statements;
    }
}
