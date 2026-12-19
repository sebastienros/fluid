using Fluid.Ast;
using Fluid.Parser;
using Fluid.Values;

namespace Fluid.SourceGeneration;

/// <summary>
/// Finds the loops whose <c>forloop</c> variable a template can read, so that the other loops don't
/// create and update it.
/// </summary>
/// <remarks>
/// A loop is a <see cref="ForStatement"/>, or a <see cref="RenderStatement"/> with a <c>for</c> argument. The analysis
/// follows everything that runs inside a loop: its body, the templates it includes (which share its scope) and the
/// macros it calls (which run in the caller's scope). A template rendered with <c>render</c> is isolated and only sees
/// the loop of a <c>render ... for</c>.
///
/// The analysis is conservative: a loop keeps its variable as soon as something it can't follow runs inside it,
/// such as a filter that isn't built in, a function that isn't a macro of the template, a custom tag/statement, an
/// unresolved <c>include</c>, or a variable whose name is computed. Only .NET code that reads the variable through the
/// <see cref="TemplateContext"/>, from a member accessor, a value converter, a context callback or a custom value,
/// can't be detected.
/// </remarks>
internal sealed class ForLoopUsageAnalysis : AstVisitor
{
    private static readonly HashSet<string> BuiltInFilters = GetBuiltInFilters();

    [ThreadStatic]
    private static ForLoopUsageAnalysis t_interpreterInstance;

    private Func<string, IStatementList> _resolveTemplate;
    private Dictionary<string, List<MacroStatement>> _macros;
    private readonly HashSet<Statement> _loopsUsingVariable = [];
    private HashSet<string> _templatesInProgress;
    private HashSet<MacroStatement> _macrosInProgress;
    private List<(string Name, Statement[] Loops)> _deferredCalls;
    private readonly List<ForStatement> _visitedForStatements = [];
    private HashSet<string> _unresolvedImportedMacros;
    private bool _hasUnresolvedWildcardImport;
    private bool _isInterpreterMode;
    private bool _resolvingDeferredCalls;
    private bool _usesOuterForLoop;

    // The loops enclosing the node being visited, innermost last.
    private List<Statement> _loops = [];

    private ForLoopUsageAnalysis()
    {
    }

    private ForLoopUsageAnalysis(Func<string, IStatementList> resolveTemplate, Dictionary<string, List<MacroStatement>> macros)
    {
        _resolveTemplate = resolveTemplate;
        _macros = macros;
    }

    /// <summary>
    /// Analyzes a template and the templates it references for source generation.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="referencedTemplates">The templates referenced by <c>render</c>, <c>include</c> and <c>from</c>, by path.</param>
    public static ForLoopUsageAnalysis Analyze(IStatementList template, IReadOnlyDictionary<string, IStatementList> referencedTemplates)
    {
        // Macros are called by name, and can be defined by any of the templates.
        var macros = new Dictionary<string, List<MacroStatement>>(StringComparer.Ordinal);
        var collector = new MacroCollector(macros);
        collector.VisitStatements(template.Statements);

        foreach (var referencedTemplate in referencedTemplates.Values)
        {
            collector.VisitStatements(referencedTemplate.Statements);
        }

        var analysis = new ForLoopUsageAnalysis(
            path => referencedTemplates.TryGetValue(path, out var statements) ? statements : null,
            macros);

        analysis.VisitStatements(template.Statements);

        return analysis;
    }

    /// <summary>
    /// Analyzes a parsed template for interpreted execution, updating every visited <see cref="ForStatement"/>
    /// with whether its <c>forloop</c> variable can be read, and returning whether the template can read an
    /// outer <c>forloop</c> variable (such as from <c>render ... for</c>).
    /// </summary>
    public static bool AnalyzeForInterpreter(IReadOnlyList<Statement> statements)
    {
        if (statements is null || statements.Count == 0)
        {
            return false;
        }

        var analysis = t_interpreterInstance;
        if (analysis is null)
        {
            analysis = new ForLoopUsageAnalysis();
        }
        else
        {
            t_interpreterInstance = null;
        }

        try
        {
            analysis._isInterpreterMode = true;
            analysis.VisitStatements(statements);
            analysis.ResolveDeferredCalls();

            var visited = analysis._visitedForStatements;
            var used = analysis._loopsUsingVariable;
            for (var i = 0; i < visited.Count; i++)
            {
                var forStatement = visited[i];
                forStatement.ApplyForLoopUsage(used.Contains(forStatement));
            }

            return analysis._usesOuterForLoop;
        }
        finally
        {
            analysis.Reset();
            t_interpreterInstance = analysis;
        }
    }

    private void Reset()
    {
        _resolveTemplate = null;
        _loopsUsingVariable.Clear();
        _visitedForStatements.Clear();
        _loops.Clear();
        _macros?.Clear();
        _templatesInProgress?.Clear();
        _macrosInProgress?.Clear();
        _deferredCalls?.Clear();
        _unresolvedImportedMacros?.Clear();
        _hasUnresolvedWildcardImport = false;
        _isInterpreterMode = false;
        _resolvingDeferredCalls = false;
        _usesOuterForLoop = false;
    }

    /// <summary>
    /// Gets whether the <c>forloop</c> variable of a loop can be read.
    /// </summary>
    public bool UsesForLoop(Statement loop) => _loopsUsingVariable.Contains(loop);

    private void VisitStatements(IReadOnlyList<Statement> statements)
    {
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }
    }

    protected internal override Statement VisitForStatement(ForStatement forStatement)
    {
        if (_isInterpreterMode && !_resolvingDeferredCalls)
        {
            _visitedForStatements.Add(forStatement);
        }

        // The source and modifiers are evaluated before the loop starts, and the else block runs without it.
        Visit(forStatement.Source);
        Visit(forStatement.Limit);
        Visit(forStatement.Offset);

        _loops.Add(forStatement);
        VisitStatements(forStatement.Statements);
        _loops.RemoveAt(_loops.Count - 1);

        Visit(forStatement.Else);

        return forStatement;
    }

    protected internal override Statement VisitIncludeStatement(IncludeStatement includeStatement)
    {
        Visit(includeStatement.Path);
        Visit(includeStatement.With);
        Visit(includeStatement.For);

        for (var i = 0; i < includeStatement.AssignStatements.Count; i++)
        {
            Visit(includeStatement.AssignStatements[i]);
        }

        if (_resolveTemplate is null ||
            !SourceGenerationContext.TryGetLiteralString(includeStatement.Path, out var path) ||
            _resolveTemplate(path) is not { } template)
        {
            UseAllEnclosingLoops();
            return includeStatement;
        }

        // A template that includes itself is followed once.
        _templatesInProgress ??= new HashSet<string>(StringComparer.Ordinal);
        if (!_templatesInProgress.Add("include:" + path))
        {
            UseAllEnclosingLoops();
            return includeStatement;
        }

        // The included template runs in the scope of the include. Like Liquid, include ... for defines no
        // forloop variable: the template sees the loops enclosing the include.
        VisitStatements(template.Statements);

        _templatesInProgress.Remove("include:" + path);

        return includeStatement;
    }

    protected internal override Statement VisitRenderStatement(RenderStatement renderStatement)
    {
        Visit(renderStatement.With);
        Visit(renderStatement.For);

        for (var i = 0; i < renderStatement.AssignStatements.Count; i++)
        {
            Visit(renderStatement.AssignStatements[i]);
        }

        if (_resolveTemplate is null || _resolveTemplate(renderStatement.Path) is not { } template)
        {
            // A rendered template is isolated and cannot read enclosing loops (unless `self` was passed
            // in its arguments, which visiting With, For and AssignStatements above already catches).
            if (renderStatement.For != null)
            {
                _loopsUsingVariable.Add(renderStatement);
            }

            return renderStatement;
        }

        // The rendered template is isolated: the only loop it sees is the one of a render ... for.
        var enclosingLoops = _loops;
        _loops = [];

        if (renderStatement.For != null)
        {
            _loops.Add(renderStatement);
        }

        _templatesInProgress ??= new HashSet<string>(StringComparer.Ordinal);
        if (_templatesInProgress.Add("render:" + renderStatement.Path))
        {
            VisitStatements(template.Statements);
            _templatesInProgress.Remove("render:" + renderStatement.Path);
        }
        else
        {
            // Its loops are already analyzed by the render in progress, only this loop is left.
            UseAllEnclosingLoops();
        }

        _loops = enclosingLoops;

        return renderStatement;
    }

    protected internal override Statement VisitFromStatement(FromStatement fromStatement)
    {
        Visit(fromStatement.Path);

        if (_resolveTemplate is not null &&
            SourceGenerationContext.TryGetLiteralString(fromStatement.Path, out var path) &&
            _resolveTemplate(FromStatement.GetTemplatePath(path)) is { } template)
        {
            _templatesInProgress ??= new HashSet<string>(StringComparer.Ordinal);
            var key = "from:" + path;
            if (_templatesInProgress.Add(key))
            {
                VisitStatements(template.Statements);
                _templatesInProgress.Remove(key);
            }
            else
            {
                UseAllEnclosingLoops();
            }

            return fromStatement;
        }

        // Unresolved `from` executes the imported template in a child scope of the current scope
        // and imports unknown macros that can shadow local ones.
        UseAllEnclosingLoops();

        if (fromStatement.Functions.Count == 0)
        {
            _hasUnresolvedWildcardImport = true;
        }
        else
        {
            _unresolvedImportedMacros ??= new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < fromStatement.Functions.Count; i++)
            {
                _unresolvedImportedMacros.Add(NormalizeName(fromStatement.Functions[i]));
            }
        }

        return fromStatement;
    }

    protected internal override Statement VisitMacroStatement(MacroStatement macroStatement)
    {
        for (var i = 0; i < macroStatement.Arguments.Count; i++)
        {
            Visit(macroStatement.Arguments[i].Expression);
        }

        if (_isInterpreterMode && !_resolvingDeferredCalls)
        {
            var name = NormalizeName(macroStatement.Identifier);
            _macros ??= new Dictionary<string, List<MacroStatement>>(StringComparer.Ordinal);
            if (!_macros.TryGetValue(name, out var macros))
            {
                _macros[name] = macros = [];
            }

            macros.Add(macroStatement);
        }

        // The body runs where the macro is called, which VisitMemberExpression follows. Its own loops are analyzed
        // here too, in case the macro is never called by the template.
        var enclosingLoops = _loops;
        _loops = [];
        VisitStatements(macroStatement.Statements);
        _loops = enclosingLoops;

        return macroStatement;
    }

    protected internal override Statement VisitCallbackStatement(CallbackStatement callbackStatement)
    {
        UseAllEnclosingLoops();
        return callbackStatement;
    }

    protected internal override Statement VisitEmptyTagStatement(EmptyTagStatement emptyTagStatement)
    {
        UseAllEnclosingLoops();
        return emptyTagStatement;
    }

    protected internal override Statement VisitEmptyBlockStatement(EmptyBlockStatement emptyBlockStatement)
    {
        UseAllEnclosingLoops();
        return base.VisitEmptyBlockStatement(emptyBlockStatement);
    }

    protected internal override Statement VisitParserTagStatement<T>(ParserTagStatement<T> parserTagStatement)
    {
        UseAllEnclosingLoops();
        return parserTagStatement;
    }

    protected internal override Statement VisitParserBlockStatement<T>(ParserBlockStatement<T> parserBlockStatement)
    {
        UseAllEnclosingLoops();
        return base.VisitParserBlockStatement(parserBlockStatement);
    }

    public override Statement VisitOtherStatement(Statement statement)
    {
        if (statement is DocStatement)
        {
            return statement;
        }

        UseAllEnclosingLoops();

        if (statement is TagStatement tagStatement)
        {
            VisitStatements(tagStatement.Statements);
        }

        return statement;
    }

    public override Expression VisitOtherExpression(Expression expression)
    {
        UseAllEnclosingLoops();
        return expression;
    }

    protected internal override Expression VisitFilterExpression(FilterExpression filterExpression)
    {
        // A custom filter receives the TemplateContext and can read the variable.
        if (!BuiltInFilters.Contains(filterExpression.Name))
        {
            UseAllEnclosingLoops();
        }

        return base.VisitFilterExpression(filterExpression);
    }

    protected internal override Expression VisitMemberExpression(MemberExpression memberExpression)
    {
        var segments = memberExpression.Segments;

        AnalyzeVariableAccess(segments);
        AnalyzeFunctionCalls(segments);

        for (var i = 0; i < segments.Count; i++)
        {
            switch (segments[i])
            {
                case IndexerSegment indexer:
                    Visit(indexer.Expression);
                    break;
                case FunctionCallSegment call:
                    for (var j = 0; j < call.Arguments.Count; j++)
                    {
                        Visit(call.Arguments[j].Expression);
                    }
                    break;
            }
        }

        return memberExpression;
    }

    private void AnalyzeVariableAccess(IReadOnlyList<MemberSegment> segments)
    {
        var start = 0;
        string variable = null;
        while (start < segments.Count && TryGetName(segments[start], out variable) && IsName(variable, SelfValue.Name))
        {
            start++;
        }

        if (start > 0 && start == segments.Count)
        {
            // `self` (or `self.self`) itself is read as a value, so any variable in scope can be read through it.
            UseAllEnclosingLoops();
            return;
        }

        if (start >= segments.Count || !TryGetName(segments[start], out variable))
        {
            // A variable whose name is computed, like {{ [name] }} or {{ self[name] }}, can be the loop variable.
            UseAllEnclosingLoops();
            return;
        }

        // forloop is the innermost loop, parentloop and each .parentloop the loop around it.
        int outerLoops;
        if (IsName(variable, "forloop"))
        {
            outerLoops = 0;
        }
        else if (IsName(variable, "parentloop"))
        {
            outerLoops = 1;
        }
        else
        {
            return;
        }

        var i = start + 1;
        string property = null;
        while (i < segments.Count && TryGetName(segments[i], out property) && IsName(property, "parentloop"))
        {
            outerLoops++;
            i++;
        }

        // The walk stops on the first segment that isn't parentloop: a named one is a property, anything else
        // (a computed index or a call) leaves property null.
        var hasNamedProperty = i < segments.Count && property != null;

        if (!hasNamedProperty || outerLoops >= _loops.Count)
        {
            _usesOuterForLoop = true;
        }

        if (_loops.Count == 0)
        {
            // Outside of any loop of this template, the variable comes from the model or a caller.
            return;
        }

        // A chain that goes past the loops of this template still goes through them.
        var loop = Math.Max(0, _loops.Count - 1 - outerLoops);

        var first = hasNamedProperty
            // A property of a loop, like forloop.index or forloop.parentloop.index. The loops in between are
            // used too, since the outer loop is reached through their variable, and parentloop is set by them.
            ? loop
            // The loop value itself is used, or one of its properties can't be named: its outer loops can be
            // read through it.
            : 0;

        for (var j = first; j < _loops.Count; j++)
        {
            _loopsUsingVariable.Add(_loops[j]);
        }
    }

    private void AnalyzeFunctionCalls(IReadOnlyList<MemberSegment> segments)
    {
        var calls = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i] is FunctionCallSegment)
            {
                calls++;
            }
        }

        if (calls == 0)
        {
            return;
        }

        // A macro of the template, like {{ field('name') }}, runs in the scope of the call.
        if (calls == 1 && segments.Count == 2 && segments[1] is FunctionCallSegment &&
            TryGetName(segments[0], out var name))
        {
            var normalizedName = NormalizeName(name);

            if (_isInterpreterMode && !_resolvingDeferredCalls)
            {
                // Defer until every macro and `from` statement in the template has been seen.
                _deferredCalls ??= [];
                var snapshot = _loops.Count == 0 ? Array.Empty<Statement>() : _loops.ToArray();
                _deferredCalls.Add((normalizedName, snapshot));
                return;
            }

            FollowMacroCall(normalizedName);
            return;
        }

        // Any other function can be .NET code that receives the TemplateContext.
        UseAllEnclosingLoops();
    }

    private void FollowMacroCall(string normalizedName)
    {
        if (!_hasUnresolvedWildcardImport &&
            (_unresolvedImportedMacros is null || !_unresolvedImportedMacros.Contains(normalizedName)) &&
            _macros is not null &&
            _macros.TryGetValue(normalizedName, out var macros))
        {
            _macrosInProgress ??= [];
            for (var i = 0; i < macros.Count; i++)
            {
                var macro = macros[i];
                if (!_macrosInProgress.Add(macro))
                {
                    // A recursive macro is followed once.
                    UseAllEnclosingLoops();
                    continue;
                }

                VisitStatements(macro.Statements);
                _macrosInProgress.Remove(macro);
            }

            return;
        }

        // Any other function can be .NET code (or an imported macro) that receives the TemplateContext.
        UseAllEnclosingLoops();
    }

    private void ResolveDeferredCalls()
    {
        if (_deferredCalls is null || _deferredCalls.Count == 0)
        {
            return;
        }

        _resolvingDeferredCalls = true;

        for (var i = 0; i < _deferredCalls.Count; i++)
        {
            var (name, loops) = _deferredCalls[i];
            _loops.Clear();
            for (var j = 0; j < loops.Length; j++)
            {
                _loops.Add(loops[j]);
            }

            FollowMacroCall(name);
        }

        _loops.Clear();
        _resolvingDeferredCalls = false;
    }

    private void UseAllEnclosingLoops()
    {
        _usesOuterForLoop = true;

        for (var i = 0; i < _loops.Count; i++)
        {
            _loopsUsingVariable.Add(_loops[i]);
        }
    }

    private static bool TryGetName(MemberSegment segment, out string name)
    {
        switch (segment)
        {
            case IdentifierSegment identifier:
                name = identifier.Identifier;
                return true;
            case IndexerSegment indexer when SourceGenerationContext.TryGetLiteralString(indexer.Expression, out var literal):
                name = literal;
                return true;
            default:
                name = null;
                return false;
        }
    }

    // Variable names are compared with TemplateOptions.ModelNamesComparer, which is only known at render time.
    // Ignoring case and underscores matches a name the way any of the built-in comparers can.
    // `expected` must be lowercase ASCII with no underscores.
    private static bool IsName(string name, string expected)
    {
        var j = 0;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c == '_')
            {
                continue;
            }

            if (j >= expected.Length)
            {
                return false;
            }

            if (c >= 'A' && c <= 'Z')
            {
                c = (char)(c | 0x20);
            }

            if (c != expected[j])
            {
                return false;
            }

            j++;
        }

        return j == expected.Length;
    }

    private static string NormalizeName(string name) => name.Replace("_", "").ToLowerInvariant();

    private static HashSet<string> GetBuiltInFilters()
    {
        var options = new TemplateOptionsBuilder().WithColorFilters().WithMoneyFilters().Build();
        var filters = new HashSet<string>(StringComparer.Ordinal);

        foreach (var filter in options.Filters)
        {
            filters.Add(filter.Key);
        }

        return filters;
    }

    private sealed class MacroCollector : AstVisitor
    {
        private readonly Dictionary<string, List<MacroStatement>> _macros;

        public MacroCollector(Dictionary<string, List<MacroStatement>> macros)
        {
            _macros = macros;
        }

        public void VisitStatements(IReadOnlyList<Statement> statements)
        {
            for (var i = 0; i < statements.Count; i++)
            {
                Visit(statements[i]);
            }
        }

        protected internal override Statement VisitMacroStatement(MacroStatement macroStatement)
        {
            var name = NormalizeName(macroStatement.Identifier);
            if (!_macros.TryGetValue(name, out var macros))
            {
                _macros[name] = macros = [];
            }

            macros.Add(macroStatement);

            return base.VisitMacroStatement(macroStatement);
        }
    }
}
