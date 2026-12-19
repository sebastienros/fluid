using Fluid.Utils;
using Fluid.Values;
using System.Globalization;
using System.Runtime.CompilerServices;
#if NET8_0_OR_GREATER
using System.Runtime.InteropServices;
#endif
using System.Text;
using System.Text.Encodings.Web;
using Fluid.SourceGeneration;

namespace Fluid.Ast;

public sealed class ForStatement : TagStatement, ISourceable
{
    // Precomputed whenever the collection has a name. Both `forloop.name` and the `offset: continue`
    // key are then constant for the lifetime of the statement, so they don't need to be rebuilt
    // on every execution of the loop.
    private readonly string _staticContinueOffsetLiteral;

    // The source when it is a range without a name, which is then named by its evaluated bounds.
    private readonly RangeExpression _rangeSource;

    // Renders an iteration that starts while interrupts are pending.
    private readonly PendingInterruptsStatement _pendingInterruptsBody;

    // Statements never change after construction, and PrepareBuffer can only shrink a TextSpanStatement
    // by trimming whitespace, so a whitespace-only body stays whitespace-only.
    private readonly bool _isBlank;

    // Pre-filtered statements to execute per iteration without interface dispatch or runtime blank checks.
    // Parlot produces a List<Statement>, which is kept directly when not blank to avoid allocating an array.
    private readonly List<Statement> _statementsList;
    private readonly Statement[] _writtenStatements;

    // Defaults to true so standalone ForStatements constructed outside a parsed template always maintain
    // their forloop variable. ForLoopUsageAnalysis updates this once when the template is constructed,
    // and only widens false -> true if the same statement instance is reused in another template.
    private bool _usesForLoop = true;
    private bool _forLoopUsageAnalyzed;

    public ForStatement(
        IReadOnlyList<Statement> statements,
        string identifier,
        Expression source,
        Expression limit,
        Expression offset,
        bool reversed,
        ElseStatement elseStatement = null,
        string collectionName = null
    ) : base(statements)
    {
        Identifier = identifier;
        Source = source;
        Limit = limit;
        Offset = offset;
        Reversed = reversed;
        Else = elseStatement;

        OffsetIsContinue = Offset is MemberExpression l && l.Segments.Count == 1 && l.Segments[0] is IdentifierSegment { Identifier: "continue" };

        // Like Liquid, the loop is named "{variable}-{collection}", with the collection as written, and the name
        // keys the `offset: continue` cursor, shared by the loops of the same name.
        CollectionName = string.IsNullOrEmpty(collectionName) ? GetCollectionName(source) : collectionName;

        if (CollectionName is not null)
        {
            _staticContinueOffsetLiteral = BuildContinueOffsetLiteral(CollectionName);
        }
        else if (source is RangeExpression range)
        {
            _rangeSource = range;
        }
        else
        {
            // Fallback for a source that has no name: stable within the current render (statement instance).
            _staticContinueOffsetLiteral = $"for_continue_{Identifier}-stmt_" + RuntimeHelpers.GetHashCode(this).ToString(CultureInfo.InvariantCulture);
        }

        // Like Liquid, a loop whose body and else branch only contain whitespace, comments or
        // assignments is blank: its whitespace isn't rendered.
        var isBlank = Else == null || Else.IsWhitespaceOrCommentOnly;
        for (var i = 0; isBlank && i < Statements.Count; i++)
        {
            isBlank = Statements[i].IsWhitespaceOrCommentOnly;
        }

        _isBlank = isBlank;
        Else?.SetEnclosingTagIsBlank(isBlank);

        if (isBlank)
        {
            var nonTextCount = 0;
            for (var i = 0; i < Statements.Count; i++)
            {
                if (Statements[i] is not TextSpanStatement)
                {
                    nonTextCount++;
                }
            }

            if (nonTextCount == 0)
            {
                _writtenStatements = [];
            }
            else
            {
                var filtered = new Statement[nonTextCount];
                var idx = 0;
                for (var i = 0; i < Statements.Count; i++)
                {
                    if (Statements[i] is not TextSpanStatement)
                    {
                        filtered[idx++] = Statements[i];
                    }
                }

                _writtenStatements = filtered;
            }
        }
        else if (Statements is List<Statement> statementsList)
        {
            _statementsList = statementsList;
        }
        else if (Statements is Statement[] statementsArray)
        {
            _writtenStatements = statementsArray;
        }
        else if (Statements.Count == 0)
        {
            _writtenStatements = [];
        }
        else
        {
            var copy = new Statement[Statements.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                copy[i] = Statements[i];
            }

            _writtenStatements = copy;
        }

        _pendingInterruptsBody = new PendingInterruptsStatement(Statements, isBlank);
    }

    public override bool IsWhitespaceOrCommentOnly => _isBlank;

    public string Identifier { get; }
    public RangeExpression Range { get; }
    public Expression Source { get; }
    public Expression Limit { get; }
    public Expression Offset { get; }
    public bool Reversed { get; }
    public ElseStatement Else { get; }
    public bool OffsetIsContinue { get; }

    /// <summary>
    /// Gets whether this loop maintains its <c>forloop</c> variable when interpreted.
    /// </summary>
    internal bool UsesForLoop => _usesForLoop;

    internal void ApplyForLoopUsage(bool usesForLoop)
    {
        if (!_forLoopUsageAnalyzed)
        {
            _usesForLoop = usesForLoop;
            _forLoopUsageAnalyzed = true;
        }
        else if (usesForLoop)
        {
            _usesForLoop = true;
        }
    }

    private int WrittenStatementsCount => _statementsList is not null ? _statementsList.Count : _writtenStatements.Length;

    private Statement GetWrittenStatement(int index) => _statementsList is not null ? _statementsList[index] : _writtenStatements[index];

    /// <summary>
    /// Gets the collection as written in the template, like <c>items</c>, <c>a[0]</c>, <c>(1..3)</c> or <c>"abc"</c>,
    /// which names the loop in <c>forloop.name</c> and keys its <c>offset: continue</c> cursor. It is <c>null</c> when
    /// the statement isn't parsed from a template and the source has no name, like a range with computed bounds.
    /// </summary>
    public string CollectionName { get; }

    public override ValueTask<Completion> WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
    {
        // The `offset: continue` feature uses a per-source key to store the absolute index
        // of the next item to render. In Liquid, this state is updated by every `for` loop
        // over the same source, even if the loop itself doesn't specify `offset: continue`.
        var continueOffsetLiteral = _staticContinueOffsetLiteral;
        var collectionName = CollectionName;

        FluidValue evaluatedSource;

        if (_rangeSource is not null)
        {
            // The name of a range with computed bounds is only known now. Evaluate the bounds once,
            // for both the name and the items, instead of once for each.
            var fromTask = _rangeSource.From.EvaluateAsync(context);
            if (!fromTask.IsCompletedSuccessfully)
            {
                return WriteToAsyncAwaitedFrom(fromTask, output, encoder, context);
            }

            var from = RangeExpression.ToBound(fromTask.Result, context);
            var toTask = _rangeSource.To.EvaluateAsync(context);
            if (!toTask.IsCompletedSuccessfully)
            {
                return WriteToAsyncAwaitedTo(from, toTask, output, encoder, context);
            }

            var to = RangeExpression.ToBound(toTask.Result, context);

            evaluatedSource = RangeExpression.CreateRangeValue(from, to, context);
            collectionName = BuildRangeSourceLiteral(from, to);
            continueOffsetLiteral = BuildContinueOffsetLiteral(collectionName);
        }
        else
        {
            var sourceTask = Source.EvaluateAsync(context);
            if (!sourceTask.IsCompletedSuccessfully)
            {
                return WriteToAsyncAwaitedSource(sourceTask, continueOffsetLiteral, collectionName, output, encoder, context);
            }

            evaluatedSource = sourceTask.Result;
        }

        // Like Liquid, a string is a single item, or none when it is empty, whatever the limit and offset.
        // Indexed values are read by index, so limit, offset and reversed only read the items they render.
        // Other values are enumerated into a list.
        var isString = evaluatedSource.Type == FluidValues.String;
        IFluidArray source = null;

        if (!isString)
        {
            var arrayTask = ArrayValue.ToFluidArrayAsync(evaluatedSource, context);
            if (!arrayTask.IsCompletedSuccessfully)
            {
                return WriteToAsyncAwaitedArray(evaluatedSource, arrayTask, continueOffsetLiteral, collectionName, output, encoder, context);
            }

            source = arrayTask.Result;
        }

        // Apply options
        var startIndex = 0;
        if (Offset is not null)
        {
            if (OffsetIsContinue)
            {
                startIndex = continueOffsetLiteral is null
                    ? 0
                    : (int)context.GetValue(continueOffsetLiteral).ToNumberValue(context);
            }
            else
            {
                // Like Liquid, a nil offset starts at the first item.
                var offsetTask = Offset.EvaluateAsync(context);
                if (!offsetTask.IsCompletedSuccessfully)
                {
                    return WriteToAsyncAwaitedOffset(evaluatedSource, isString, source, offsetTask, continueOffsetLiteral, collectionName, output, encoder, context);
                }

                startIndex = ParseIntegerArgument("offset", offsetTask.Result, context) ?? 0;
            }
        }

        // Liquid starts a negative offset at the first item, but still ends the slice at offset + limit.
        var itemsBeforeFirst = 0;
        if (startIndex < 0)
        {
            itemsBeforeFirst = -startIndex;
            startIndex = 0;
        }

        int count;

        if (isString)
        {
            // The limit is still evaluated, so that an invalid one fails like in Liquid.
            if (Limit is not null)
            {
                var limitTask = Limit.EvaluateAsync(context);
                if (!limitTask.IsCompletedSuccessfully)
                {
                    return WriteToAsyncAwaitedLimit(evaluatedSource, isString, source, startIndex, itemsBeforeFirst, limitTask, continueOffsetLiteral, collectionName, output, encoder, context);
                }

                ParseIntegerArgument("limit", limitTask.Result, context);
            }

            // The cursor still moves from the offset, like for any other value.
            itemsBeforeFirst -= startIndex;
            startIndex = 0;
            count = string.IsNullOrEmpty(evaluatedSource.ToStringValue(context)) ? 0 : 1;
        }
        else
        {
            count = Math.Max(0, source.Count - startIndex);

            // Like Liquid, a nil limit doesn't limit the items.
            if (Limit is not null)
            {
                var limitTask = Limit.EvaluateAsync(context);
                if (!limitTask.IsCompletedSuccessfully)
                {
                    return WriteToAsyncAwaitedLimit(evaluatedSource, isString, source, startIndex, itemsBeforeFirst, limitTask, continueOffsetLiteral, collectionName, output, encoder, context);
                }

                if (ParseIntegerArgument("limit", limitTask.Result, context) is int limit)
                {
                    // Like Liquid, the slice ends at offset + limit, so a negative limit renders nothing.
                    count = Math.Min(count, Math.Max(0, limit - itemsBeforeFirst));
                }
            }
        }

        return ExecuteLoopAsync(evaluatedSource, isString, source, startIndex, itemsBeforeFirst, count, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private ValueTask<Completion> ExecuteLoopAsync(
        FluidValue evaluatedSource,
        bool isString,
        IFluidArray source,
        int startIndex,
        int itemsBeforeFirst,
        int count,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        // Like Liquid, the continue cursor moves to the end of the slice when the loop starts, before the body runs:
        // a nested loop over the same source continues after the items of the enclosing one. It is the offset as
        // written plus the items in the slice, so a negative offset counts from where it was, not from the first item.
        if (continueOffsetLiteral != null)
        {
            context.SetValue(continueOffsetLiteral, startIndex + count - itemsBeforeFirst);
        }

        if (count == 0)
        {
            if (Else != null)
            {
                var elseTask = Else.WriteToAsync(output, encoder, context);
                if (!elseTask.IsCompletedSuccessfully)
                {
                    return AwaitedElse(elseTask, context);
                }
            }

            return Statement.FromCompletion(PopPendingInterrupt(context));
        }

        var usesForLoop = _usesForLoop;
        var parentLoop = usesForLoop ? context.LocalScope.GetValue("forloop") : null;

        var scope = context.EnterScope(ScopeBehavior.WriteThrough);
        var disposeScope = true;

        try
        {
            var endIndexExclusive = startIndex + count;
            var localScope = context.LocalScope;
            var identifier = Identifier;
            var reversed = Reversed;

            ForLoopValue forloop = null;
            if (usesForLoop)
            {
                forloop = ForLoopValue.Create();
                forloop.Identifier = identifier;
                forloop.Source = collectionName;
                forloop.Length = count;

                localScope.SetOwnValue("forloop", forloop);

                // Render tag forloops should not be accessible as parentloop from nested for loops
                // (render creates an isolated scope where parent relationships don't cross boundaries)
                if (!parentLoop.IsNil() && parentLoop is ForLoopValue parentForLoop && !parentForLoop.IsRenderLoop)
                {
                    forloop.ParentLoop = parentForLoop;

                    // Legacy Liquid compatibility: expose the parent loop as `parentloop`
                    localScope.SetOwnValue("parentloop", parentForLoop);
                }
            }

#if NET8_0_OR_GREATER
            var written = _statementsList is not null
                ? CollectionsMarshal.AsSpan(_statementsList)
                : _writtenStatements.AsSpan();
            var writtenCount = written.Length;
#else
            var writtenList = _statementsList;
            var writtenArray = _writtenStatements;
            var writtenCount = writtenList is not null ? writtenList.Count : writtenArray.Length;
#endif

            for (var iteration = 0; iteration < count; iteration++)
            {
                context.IncrementSteps();

                // When reversed, iterate the slice in reverse without mutating the underlying list.
                var itemIndex = reversed ? endIndexExclusive - 1 - iteration : startIndex + iteration;
                var item = isString ? evaluatedSource : source[itemIndex];

                localScope.SetOwnValue(identifier, item);

                if (forloop is not null)
                {
                    // Set helper variables
                    forloop.Index = iteration + 1;
                    forloop.Index0 = iteration;
                    forloop.RIndex = count - iteration;
                    forloop.RIndex0 = count - iteration - 1;
                    forloop.First = iteration == 0;
                    forloop.Last = iteration == count - 1;
                }

                var completion = Completion.Normal;

                if (context.HasPendingInterrupts)
                {
                    // Like Liquid, the iteration renders up to its first tag or output, then consumes an interrupt.
                    var pendingTask = _pendingInterruptsBody.WriteToAsync(output, encoder, context);
                    if (!pendingTask.IsCompletedSuccessfully)
                    {
                        disposeScope = false;
                        return AwaitedLoop(
                            pendingTask,
                            statementIndex: writtenCount,
                            iteration,
                            count,
                            startIndex,
                            endIndexExclusive,
                            isString,
                            evaluatedSource,
                            source,
                            forloop,
                            scope,
                            output,
                            encoder,
                            context);
                    }

                    completion = pendingTask.Result;
                }
                else
                {
                    for (var index = 0; index < writtenCount; index++)
                    {
#if NET8_0_OR_GREATER
                        var statement = written[index];
#else
                        var statement = writtenList is not null ? writtenList[index] : writtenArray[index];
#endif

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
                                disposeScope = false;
                                return AwaitedLoopOutput(
                                    outputTask,
                                    statementIndex: index + 1,
                                    iteration,
                                    count,
                                    startIndex,
                                    endIndexExclusive,
                                    isString,
                                    evaluatedSource,
                                    source,
                                    forloop,
                                    scope,
                                    output,
                                    encoder,
                                    context);
                            }

                            continue;
                        }

                        var task = statement.WriteToAsync(output, encoder, context);
                        if (!task.IsCompletedSuccessfully)
                        {
                            disposeScope = false;
                            return AwaitedLoop(
                                task,
                                statementIndex: index + 1,
                                iteration,
                                count,
                                startIndex,
                                endIndexExclusive,
                                isString,
                                evaluatedSource,
                                source,
                                forloop,
                                scope,
                                output,
                                encoder,
                                context);
                        }

                        completion = task.Result;

                        if (completion != Completion.Normal)
                        {
                            // Stop processing the block statements
                            break;
                        }
                    }
                }

                if (completion == Completion.Continue)
                {
                    // Go to next iteration
                    continue;
                }

                if (completion == Completion.Break)
                {
                    // Leave the loop
                    break;
                }
            }
        }
        finally
        {
            if (disposeScope)
            {
                scope.Dispose();
            }
        }

        return Statement.FromCompletion(PopPendingInterrupt(context));
    }

    private async ValueTask<Completion> AwaitedLoop(
        ValueTask<Completion> pendingTask,
        int statementIndex,
        int iteration,
        int count,
        int startIndex,
        int endIndexExclusive,
        bool isString,
        FluidValue evaluatedSource,
        IFluidArray source,
        ForLoopValue forloop,
        TemplateContext.ScopeLease scope,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        try
        {
            var completion = await pendingTask;
            return await ContinueAwaitedLoopAsync(
                completion,
                statementIndex,
                iteration,
                count,
                startIndex,
                endIndexExclusive,
                isString,
                evaluatedSource,
                source,
                forloop,
                output,
                encoder,
                context);
        }
        finally
        {
            scope.Dispose();
        }
    }

    private async ValueTask<Completion> AwaitedLoopOutput(
        ValueTask pendingTask,
        int statementIndex,
        int iteration,
        int count,
        int startIndex,
        int endIndexExclusive,
        bool isString,
        FluidValue evaluatedSource,
        IFluidArray source,
        ForLoopValue forloop,
        TemplateContext.ScopeLease scope,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        try
        {
            await pendingTask;
            return await ContinueAwaitedLoopAsync(
                Completion.Normal,
                statementIndex,
                iteration,
                count,
                startIndex,
                endIndexExclusive,
                isString,
                evaluatedSource,
                source,
                forloop,
                output,
                encoder,
                context);
        }
        finally
        {
            scope.Dispose();
        }
    }

    private async ValueTask<Completion> ContinueAwaitedLoopAsync(
        Completion completion,
        int statementIndex,
        int iteration,
        int count,
        int startIndex,
        int endIndexExclusive,
        bool isString,
        FluidValue evaluatedSource,
        IFluidArray source,
        ForLoopValue forloop,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var writtenCount = WrittenStatementsCount;

        if (completion == Completion.Normal)
        {
            for (var index = statementIndex; index < writtenCount; index++)
            {
                var statement = GetWrittenStatement(index);

                if (statement is TextSpanStatement textSpan)
                {
                    textSpan.WriteText(output, context);
                    continue;
                }

                completion = await statement.WriteToAsync(output, encoder, context);

                if (completion != Completion.Normal)
                {
                    break;
                }
            }
        }

        if (completion != Completion.Break)
        {
            var localScope = context.LocalScope;
            var identifier = Identifier;
            var reversed = Reversed;

            for (iteration++; iteration < count; iteration++)
            {
                context.IncrementSteps();

                var itemIndex = reversed ? endIndexExclusive - 1 - iteration : startIndex + iteration;
                var item = isString ? evaluatedSource : source[itemIndex];

                localScope.SetOwnValue(identifier, item);

                if (forloop is not null)
                {
                    forloop.Index = iteration + 1;
                    forloop.Index0 = iteration;
                    forloop.RIndex = count - iteration;
                    forloop.RIndex0 = count - iteration - 1;
                    forloop.First = iteration == 0;
                    forloop.Last = iteration == count - 1;
                }

                completion = Completion.Normal;

                if (context.HasPendingInterrupts)
                {
                    completion = await _pendingInterruptsBody.WriteToAsync(output, encoder, context);
                }
                else
                {
                    for (var index = 0; index < writtenCount; index++)
                    {
                        var statement = GetWrittenStatement(index);

                        if (statement is TextSpanStatement textSpan)
                        {
                            textSpan.WriteText(output, context);
                            continue;
                        }

                        completion = await statement.WriteToAsync(output, encoder, context);

                        if (completion != Completion.Normal)
                        {
                            break;
                        }
                    }
                }

                if (completion == Completion.Continue)
                {
                    continue;
                }

                if (completion == Completion.Break)
                {
                    break;
                }
            }
        }

        return PopPendingInterrupt(context);
    }

    private static async ValueTask<Completion> AwaitedElse(ValueTask<Completion> elseTask, TemplateContext context)
    {
        await elseTask;
        return PopPendingInterrupt(context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedFrom(
        ValueTask<FluidValue> fromTask,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var from = RangeExpression.ToBound(await fromTask, context);
        var to = RangeExpression.ToBound(await _rangeSource.To.EvaluateAsync(context), context);
        var evaluatedSource = RangeExpression.CreateRangeValue(from, to, context);
        var collectionName = BuildRangeSourceLiteral(from, to);
        var continueOffsetLiteral = BuildContinueOffsetLiteral(collectionName);
        return await ContinueAfterSourceAsync(evaluatedSource, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedTo(
        long from,
        ValueTask<FluidValue> toTask,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var to = RangeExpression.ToBound(await toTask, context);
        var evaluatedSource = RangeExpression.CreateRangeValue(from, to, context);
        var collectionName = BuildRangeSourceLiteral(from, to);
        var continueOffsetLiteral = BuildContinueOffsetLiteral(collectionName);
        return await ContinueAfterSourceAsync(evaluatedSource, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedSource(
        ValueTask<FluidValue> sourceTask,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var evaluatedSource = await sourceTask;
        return await ContinueAfterSourceAsync(evaluatedSource, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedArray(
        FluidValue evaluatedSource,
        ValueTask<IFluidArray> arrayTask,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var source = await arrayTask;
        return await ContinueAfterArrayAsync(evaluatedSource, isString: false, source, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> ContinueAfterSourceAsync(
        FluidValue evaluatedSource,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var isString = evaluatedSource.Type == FluidValues.String;
        var source = isString ? null : await ArrayValue.ToFluidArrayAsync(evaluatedSource, context);
        return await ContinueAfterArrayAsync(evaluatedSource, isString, source, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> ContinueAfterArrayAsync(
        FluidValue evaluatedSource,
        bool isString,
        IFluidArray source,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var startIndex = 0;
        if (Offset is not null)
        {
            if (OffsetIsContinue)
            {
                startIndex = continueOffsetLiteral is null
                    ? 0
                    : (int)context.GetValue(continueOffsetLiteral).ToNumberValue(context);
            }
            else
            {
                startIndex = ParseIntegerArgument("offset", await Offset.EvaluateAsync(context), context) ?? 0;
            }
        }

        return await ContinueAfterOffsetAsync(evaluatedSource, isString, source, startIndex, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedOffset(
        FluidValue evaluatedSource,
        bool isString,
        IFluidArray source,
        ValueTask<FluidValue> offsetTask,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var startIndex = ParseIntegerArgument("offset", await offsetTask, context) ?? 0;
        return await ContinueAfterOffsetAsync(evaluatedSource, isString, source, startIndex, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> ContinueAfterOffsetAsync(
        FluidValue evaluatedSource,
        bool isString,
        IFluidArray source,
        int startIndex,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var itemsBeforeFirst = 0;
        if (startIndex < 0)
        {
            itemsBeforeFirst = -startIndex;
            startIndex = 0;
        }

        int count;

        if (isString)
        {
            if (Limit is not null)
            {
                ParseIntegerArgument("limit", await Limit.EvaluateAsync(context), context);
            }

            itemsBeforeFirst -= startIndex;
            startIndex = 0;
            count = string.IsNullOrEmpty(evaluatedSource.ToStringValue(context)) ? 0 : 1;
        }
        else
        {
            count = Math.Max(0, source.Count - startIndex);

            if (Limit is not null && ParseIntegerArgument("limit", await Limit.EvaluateAsync(context), context) is int limit)
            {
                count = Math.Min(count, Math.Max(0, limit - itemsBeforeFirst));
            }
        }

        return await ExecuteLoopAsync(evaluatedSource, isString, source, startIndex, itemsBeforeFirst, count, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    private async ValueTask<Completion> WriteToAsyncAwaitedLimit(
        FluidValue evaluatedSource,
        bool isString,
        IFluidArray source,
        int startIndex,
        int itemsBeforeFirst,
        ValueTask<FluidValue> limitTask,
        string continueOffsetLiteral,
        string collectionName,
        IFluidOutput output,
        TextEncoder encoder,
        TemplateContext context)
    {
        var limitValue = ParseIntegerArgument("limit", await limitTask, context);

        int count;
        if (isString)
        {
            itemsBeforeFirst -= startIndex;
            startIndex = 0;
            count = string.IsNullOrEmpty(evaluatedSource.ToStringValue(context)) ? 0 : 1;
        }
        else
        {
            count = Math.Max(0, source.Count - startIndex);
            if (limitValue is int limit)
            {
                count = Math.Min(count, Math.Max(0, limit - itemsBeforeFirst));
            }
        }

        return await ExecuteLoopAsync(evaluatedSource, isString, source, startIndex, itemsBeforeFirst, count, continueOffsetLiteral, collectionName, output, encoder, context);
    }

    /// <summary>
    /// The completion of a loop: like Liquid, an interrupt still pending once the loop ends stops the blocks
    /// around it, up to the next enclosing loop, which consumes it.
    /// </summary>
    internal static Completion PopPendingInterrupt(TemplateContext context)
    {
        return context.HasPendingInterrupts ? context.PopInterrupt() : Completion.Normal;
    }

    private static string BuildRangeSourceLiteral(long from, long to)
    {
        return $"({from}..{to})";
    }

    /// <summary>
    /// Builds the key holding the `offset: continue` cursor.
    /// </summary>
    private string BuildContinueOffsetLiteral(string collectionName)
    {
        // Key is based on Liquid's `forloop.name`: "{identifier}-{collection}".
        // This means changing the loop variable changes the key.
        return $"for_continue_{Identifier}-{collectionName}";
    }

    /// <summary>
    /// The name of a source built without the template text, from its expression.
    /// </summary>
    private static string GetCollectionName(Expression source)
    {
        switch (source)
        {
            case RangeExpression range:
                // Like Liquid, the name of a range is the range as written: (1..l) stays (1..l) whatever l is.
                return TryGetBoundSource(range.From, range.FromSource, out var from) && TryGetBoundSource(range.To, range.ToSource, out var to)
                    ? $"({from}..{to})"
                    : null;

            case MemberExpression member:
                if (TryGetBoundSource(member, null, out var name))
                {
                    return name;
                }

                // A computed index: the names of the members alone.
                var identifiers = string.Join(".", member.Segments.OfType<IdentifierSegment>().Select(static s => s.Identifier));
                return identifiers.Length > 0 ? identifiers : null;

            case LiteralExpression { Value: StringValue value }:
                return "\"" + value.Value + "\"";

            default:
                return null;
        }
    }

    /// <summary>
    /// The text of a range bound written as a literal or a variable, like Liquid's parser gives it.
    /// </summary>
    private static bool TryGetBoundSource(Expression expression, string literalSource, out string source)
    {
        if (literalSource is not null)
        {
            source = literalSource;
            return true;
        }

        if (TryGetLiteralBound(expression, out var bound))
        {
            source = bound.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        source = null;

        if (expression is not MemberExpression member)
        {
            return false;
        }

        var builder = new StringBuilder();

        foreach (var segment in member.Segments)
        {
            switch (segment)
            {
                case IdentifierSegment identifier:
                    builder.Append(builder.Length > 0 ? "." : "").Append(identifier.Identifier);
                    break;
                case IndexerSegment { Expression: LiteralExpression { Value: NumberValue index } } when builder.Length > 0:
                    builder.Append('[').Append(index.Value.ToString(CultureInfo.InvariantCulture)).Append(']');
                    break;
                case IndexerSegment { Expression: LiteralExpression { Value: StringValue key } } when builder.Length > 0:
                    builder.Append("[\"").Append(key.Value).Append("\"]");
                    break;
                default:
                    return false;
            }
        }

        source = builder.ToString();
        return true;
    }

    private static bool TryGetLiteralBound(Expression expression, out long bound)
    {
        bound = 0;

        if (expression is not LiteralExpression { Value: NumberValue number })
        {
            return false;
        }

        // Left to the render when out of range, so that it fails there like any other range does.
        var value = number.Value;
        if (value < long.MinValue || value > long.MaxValue)
        {
            return false;
        }

        bound = (long)value;
        return true;
    }

    private static int? ParseIntegerArgument(string name, FluidValue value, TemplateContext context)
    {
        if (value.IsNil())
        {
            return null;
        }

        if (value.Type == FluidValues.Number)
        {
            return NumberConversions.ToInt32Saturated(value.ToNumberValue(context));
        }

        if (value.Type == FluidValues.String)
        {
            // Like a number, a value out of an int's range means all or none.
            if (NumberConversions.TryParseInt32Saturated(value.ToStringValue(context), out var parsed))
            {
                return parsed;
            }

            throw new LiquidException($"for: {name} is not a number");
        }

        throw new LiquidException($"for: {name} must be a number");
    }

    protected internal override Statement Accept(AstVisitor visitor) => visitor.VisitForStatement(this);

    public void WriteTo(SourceGenerationContext context)
    {
        var sourceExpr = context.GetExpressionMethodName(Source);
        var identifierLit = SourceGenerationContext.ToCSharpStringLiteral(Identifier);
        var continueOffsetLiteralName = context.GetUniqueId("continueOffsetLiteral");

        // Nothing reads the forloop variable of most loops, which then don't create or update it.
        var usesForLoop = context.UsesForLoop(this);

        // The collection part of forloop.name, which for a range without a name is only known once the bounds are evaluated.
        // It is only built when the loop has a forloop variable to name.
        string collectionName = null;

        if (CollectionName is not null)
        {
            // The name is a constant of the generated code.
            collectionName = SourceGenerationContext.ToCSharpStringLiteral(CollectionName);
            context.WriteLine($"var {continueOffsetLiteralName} = {SourceGenerationContext.ToCSharpStringLiteral(_staticContinueOffsetLiteral)};");
        }
        else if (_rangeSource is { } range)
        {
            var fromExpr = context.GetExpressionMethodName(range.From);
            var toExpr = context.GetExpressionMethodName(range.To);
            var rangeText = $"\"(\" + global::Fluid.Ast.RangeExpression.GetBound(await {fromExpr}({context.ContextName}), {context.ContextName}).ToString(CultureInfo.InvariantCulture) + \"..\" + global::Fluid.Ast.RangeExpression.GetBound(await {toExpr}({context.ContextName}), {context.ContextName}).ToString(CultureInfo.InvariantCulture) + \")\"";

            // Only build the name separately when the loop has a forloop variable to name.
            if (usesForLoop)
            {
                collectionName = context.GetUniqueId("rangeSource");
                context.WriteLine($"var {collectionName} = {rangeText};");
                rangeText = collectionName;
            }

            context.WriteLine($"var {continueOffsetLiteralName} = {SourceGenerationContext.ToCSharpStringLiteral($"for_continue_{Identifier}-")} + {rangeText};");
        }
        else
        {
            context.WriteLine($"var {continueOffsetLiteralName} = {SourceGenerationContext.ToCSharpStringLiteral(_staticContinueOffsetLiteral)};");
        }

        context.WriteLine($"var evaluatedSource = await {sourceExpr}({context.ContextName});");

        // Like Liquid, a string is a single item, or none when it is empty, whatever the limit and offset.
        context.WriteLine("var isString = evaluatedSource.Type == FluidValues.String;");
        context.WriteLine($"var source = isString ? null : await ArrayValue.ToFluidArrayAsync(evaluatedSource, {context.ContextName});");
        context.WriteLine("var startIndex = 0;");
        if (Offset is not null)
        {
            if (OffsetIsContinue)
            {
                context.WriteLine($"startIndex = (int){context.ContextName}.GetValue({continueOffsetLiteralName}).ToNumberValue({context.ContextName});");
            }
            else
            {
                var offsetExpr = context.GetExpressionMethodName(Offset);
                context.WriteLine($"startIndex = (int)global::System.Math.Max(int.MinValue, global::System.Math.Min(int.MaxValue, decimal.Truncate((await {offsetExpr}({context.ContextName})).ToNumberValue({context.ContextName}))));");
            }
        }

        context.WriteLine("var itemsBeforeFirst = 0;");
        context.WriteLine("if (startIndex < 0)");
        context.WriteLine("{");
        using (context.Indent())
        {
            context.WriteLine("itemsBeforeFirst = -startIndex;");
            context.WriteLine("startIndex = 0;");
        }
        context.WriteLine("}");

        context.WriteLine("var count = isString ? 0 : Math.Max(0, source!.Count - startIndex);");
        if (Limit is not null)
        {
            var limitExpr = context.GetExpressionMethodName(Limit);
            context.WriteLine($"var limitValue = await {limitExpr}({context.ContextName});");
            context.WriteLine("if (!limitValue.IsNil())");
            context.WriteLine("{");
            using (context.Indent())
            {
                context.WriteLine($"var limit = (int)global::System.Math.Max(int.MinValue, global::System.Math.Min(int.MaxValue, decimal.Truncate(limitValue.ToNumberValue({context.ContextName}))));");
                context.WriteLine("count = Math.Min(count, Math.Max(0, limit - itemsBeforeFirst));");
            }
            context.WriteLine("}");
        }

        context.WriteLine("if (isString)");
        context.WriteLine("{");
        using (context.Indent())
        {
            context.WriteLine("itemsBeforeFirst -= startIndex;");
            context.WriteLine("startIndex = 0;");
            context.WriteLine($"count = string.IsNullOrEmpty(evaluatedSource.ToStringValue({context.ContextName})) ? 0 : 1;");
        }
        context.WriteLine("}");

        context.WriteLine($"{context.ContextName}.SetValue({continueOffsetLiteralName}, startIndex + count - itemsBeforeFirst);");
        context.WriteLine("if (count == 0)");
        context.WriteLine("{");
        using (context.Indent())
        {
            if (Else != null)
            {
                var elseStmt = context.GetStatementMethodName(Else);
                context.WriteLine($"await {elseStmt}({context.WriterName}, {context.EncoderName}, {context.ContextName});");
            }
            context.WriteLine($"return {context.ContextName}.HasPendingInterrupts ? {context.ContextName}.PopInterrupt() : Completion.Normal;");
        }
        context.WriteLine("}");

        if (usesForLoop)
        {
            context.WriteLine($"var parentLoop = {context.ContextName}.LocalScope.GetValue(\"forloop\");");
        }

        context.WriteLine($"using var scope = {context.ContextName}.EnterScope(ScopeBehavior.WriteThrough);");
        context.WriteLine("try");
        context.WriteLine("{");
        using (context.Indent())
        {
            var sourceLiteral = collectionName ?? "null";

            context.WriteLine("var endIndexExclusive = startIndex + count;");

            if (usesForLoop)
            {
                context.WriteLine("var forloop = ForLoopValue.Create();");
                context.WriteLine($"forloop.Identifier = {identifierLit};");
                context.WriteLine($"forloop.Source = {sourceLiteral};");
                context.WriteLine("forloop.Length = count;");
                context.WriteLine($"{context.ContextName}.LocalScope.SetOwnValue(\"forloop\", forloop);");
                context.WriteLine("if (!parentLoop.IsNil() && parentLoop is ForLoopValue parentForLoop && !parentForLoop.IsRenderLoop)");
                context.WriteLine("{");
                using (context.Indent())
                {
                    context.WriteLine("forloop.ParentLoop = parentForLoop;");
                    context.WriteLine($"{context.ContextName}.LocalScope.SetOwnValue(\"parentloop\", parentForLoop);");
                }
                context.WriteLine("}");
            }

            context.WriteLine("for (var iteration = 0; iteration < count; iteration++)");
            context.WriteLine("{");
            using (context.Indent())
            {
                context.WriteLine($"{context.ContextName}.IncrementSteps();");
                context.WriteLine($"var itemIndex = {(Reversed ? "endIndexExclusive - 1 - iteration" : "startIndex + iteration")};");
                context.WriteLine("var item = isString ? evaluatedSource : source![itemIndex];");
                context.WriteLine($"{context.ContextName}.LocalScope.SetOwnValue({identifierLit}, item);");

                if (usesForLoop)
                {
                    context.WriteLine("forloop.Index = iteration + 1;");
                    context.WriteLine("forloop.Index0 = iteration;");
                    context.WriteLine("forloop.RIndex = count - iteration;");
                    context.WriteLine("forloop.RIndex0 = count - iteration - 1;");
                    context.WriteLine("forloop.First = iteration == 0;");
                    context.WriteLine("forloop.Last = iteration == count - 1;");
                }

                // Like the interpreter, an iteration that starts while interrupts are pending renders up to its first tag or output.
                var pendingInterruptsMethod = context.GetStatementMethodName(_pendingInterruptsBody);
                context.WriteLine($"if ({context.ContextName}.HasPendingInterrupts)");
                context.WriteLine("{");
                using (context.Indent())
                {
                    context.WriteLine($"if (await {pendingInterruptsMethod}({context.WriterName}, {context.EncoderName}, {context.ContextName}) == Completion.Break) break;");
                    context.WriteLine("continue;");
                }
                context.WriteLine("}");

                // Like the interpreter, the whitespace of a blank loop isn't written.
                var statements = SourceGenerationContext.GetWrittenStatements(Statements, _isBlank);

                // Declared on first use, an unused variable is a warning in the generated code.
                var declared = false;

                for (var s = 0; s < statements.Count; s++)
                {
                    // Text always completes normally, it is written inline.
                    if (statements[s] is TextSpanStatement textSpan)
                    {
                        textSpan.WriteTextTo(context);
                        continue;
                    }

                    var stmtMethod = context.GetStatementMethodName(statements[s]);
                    context.WriteLine($"{(declared ? "" : "var ")}completion = await {stmtMethod}({context.WriterName}, {context.EncoderName}, {context.ContextName});");
                    declared = true;

                    // The statements are emitted inline in the loop body, so each one leaves or skips the iteration itself.
                    context.WriteLine("if (completion == Completion.Break) break;");
                    context.WriteLine("if (completion == Completion.Continue) continue;");
                }
            }
            context.WriteLine("}");
        }
        context.WriteLine("}");
        context.WriteLine("finally");
        context.WriteLine("{");
        using (context.Indent())
        {
        }
        context.WriteLine("}");

        context.WriteLine($"return {context.ContextName}.HasPendingInterrupts ? {context.ContextName}.PopInterrupt() : Completion.Normal;");
    }
}
