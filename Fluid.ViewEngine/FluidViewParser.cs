#pragma warning disable FLUID001

using Fluid.Ast;
using System;
using System.Collections.Generic;
using static Parlot.Fluent.Parsers;

namespace Fluid.ViewEngine;

public class FluidViewParser : FluidParser
{
    public FluidViewParser() : this(new())
    {
    }

    public FluidViewParser(FluidParserOptions parserOptions) : base(parserOptions)
    {
        RegisterIdentifierTag("rendersection", static async (identifier, output, encoder, context) =>
        {
            if (context.AmbientValues.TryGetValue(Constants.SectionsIndex, out var sections))
            {
                var dictionary = sections as Dictionary<string, IReadOnlyList<Statement>>;

                // dictionary can be null if no "section" tag was invoked

                if (dictionary != null && dictionary.TryGetValue(identifier, out var section))
                {
                    foreach (var statement in section)
                    {
                        await statement.WriteToAsync(output, encoder, context);
                    }
                }
            }

            return Completion.Normal;
        });

        RegisterEmptyTag("renderbody", static (output, encoder, context) =>
        {
            if (context.AmbientValues.TryGetValue(Constants.BodyIndex, out var body))
            {
                output.Write((string)body);
            }
            else
            {
                throw new ParseException("Could not render body, Layouts can't be evaluated directly.");
            }

            return Statement.NormalCompletion;
        });

        RegisterIdentifierBlock("section", static (identifier, statements, output, encoder, context) =>
        {
            if (context.AmbientValues.TryGetValue(Constants.SectionsIndex, out var sections))
            {
                var dictionary = sections as Dictionary<string, IReadOnlyList<Statement>>;

                if (dictionary == null)
                {
                    // Lazily initialize the sections dictionary

                    dictionary = new Dictionary<string, IReadOnlyList<Statement>>();
                    context.AmbientValues[Constants.SectionsIndex] = dictionary;
                }

                dictionary[identifier] = statements;
            }

            return Statement.NormalCompletion;
        });


        RegisterExpressionTag("layout", static async (pathExpression, output, encoder, context) =>
        {
            var layoutPath = (await pathExpression.EvaluateAsync(context)).ToStringValue(context);

            // If '' is assigned, remove any Layout, for instance to override one defined in a _viewstart
            if (string.IsNullOrEmpty(layoutPath))
            {
                context.AmbientValues[Constants.LayoutIndex] = null;
                return Completion.Normal;
            }

            context.AmbientValues[Constants.LayoutIndex] = layoutPath;

            return Completion.Normal;
        });

        var partialAssignment = TrackStatement(
            Identifier.AndSkip(Colon).And(Primary).Then(static x => new AssignStatement(x.Item1, x.Item2)),
            skipLeadingWhitespace: true);

        var partialExpression = OneOf(
                    Primary.AndSkip(Comma).And(Separated(Comma, partialAssignment)).Then(x => new { Expression = x.Item1, Assignments = x.Item2 }),
                    Primary.Then(x => new { Expression = x, Assignments = (IReadOnlyList<AssignStatement>)[] })
                    ).ElseError("Invalid 'partial' tag");

        RegisterParserTag("partial", partialExpression, static async (partialStatement, output, encoder, context) =>
        {
            var relativePartialPath = (await partialStatement.Expression.EvaluateAsync(context)).ToStringValue(context);

            context.IncrementSteps();

            {
                using var scope = context.EnterScope(ScopeBehavior.Local);

                if (!relativePartialPath.EndsWith(Constants.ViewExtension, StringComparison.OrdinalIgnoreCase))
                {
                    relativePartialPath += Constants.ViewExtension;
                }

                var renderer = context.AmbientValues[Constants.RendererIndex] as IFluidViewRenderer;

                if (partialStatement.Assignments != null)
                {
                    foreach (var assignStatement in partialStatement.Assignments)
                    {
                        await assignStatement.WriteToAsync(output, encoder, context);
                    }
                }

                // Like with the render tag, the interrupts pending in the view don't reach the partial and those of the
                // partial don't leave it.
                var viewInterrupts = TakePendingInterrupts(context);

                try
                {
                    await renderer.RenderPartialAsync(output, relativePartialPath, context);
                }
                finally
                {
                    TakePendingInterrupts(context);

                    while (viewInterrupts is { Count: > 0 })
                    {
                        context.PushInterrupt(viewInterrupts.Pop());
                    }
                }
            }

            return Completion.Normal;
        });
    }

    /// <summary>
    /// Removes the pending interrupts from the context.
    /// </summary>
    /// <returns>The interrupts, the first one to restore on top, or <c>null</c> when there is none.</returns>
    private static Stack<Completion> TakePendingInterrupts(TemplateContext context)
    {
        Stack<Completion> interrupts = null;

        while (context.HasPendingInterrupts)
        {
            (interrupts ??= new Stack<Completion>()).Push(context.PopInterrupt());
        }

        return interrupts;
    }
}
