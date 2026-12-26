using Fluid.Ast.BinaryExpressions;
using Fluid.Parser;

namespace Fluid.Ast;

public class AstVisitor
{
    public virtual IFluidTemplate VisitTemplate(IFluidTemplate template)
    {
        if (template is IStatementList list)
        {
            foreach (var statement in list.Statements)
            {
                Visit(statement);
            }

            return template;
        }

        throw new NotSupportedException("The template cannot be visited as it doesn't implement IStatementList");
    }

    public virtual Statement Visit(Statement statement)
    {
        return statement?.Accept(this);
    }

    public virtual Expression Visit(Expression expression)
    {
        return expression?.Accept(this);
    }

    public virtual Expression VisitOtherExpression(Expression expression)
    {
        // Custom visitor implementations need to override this method to handle
        // AST nodes that are not part of the core types.

        return expression;
    }

    public virtual Statement VisitOtherStatement(Statement statement)
    {
        // Custom visitor implementations need to override this method to handle
        // AST nodes that are not part of the core types.

        return statement;
    }

    protected internal virtual Statement VisitAssignStatement(AssignStatement assignStatement)
    {
        Visit(assignStatement.Value);

        return assignStatement;
    }

    protected internal virtual Expression VisitAddBinaryExpression(AddBinaryExpression addBinaryExpression)
    {
        Visit(addBinaryExpression.Left);

        Visit(addBinaryExpression.Right);

        return addBinaryExpression;
    }

    protected internal virtual Expression VisitAndBinaryExpression(AndBinaryExpression andBinaryExpression)
    {
        Visit(andBinaryExpression.Left);

        Visit(andBinaryExpression.Right);

        return andBinaryExpression;
    }

    protected internal virtual Expression VisitContainsBinaryExpression(ContainsBinaryExpression containsBinaryExpression)
    {
        Visit(containsBinaryExpression.Left);

        Visit(containsBinaryExpression.Right);

        return containsBinaryExpression;
    }

    protected internal virtual Expression VisitDivideBinaryExpression(DivideBinaryExpression divideBinaryExpression)
    {
        Visit(divideBinaryExpression.Left);

        Visit(divideBinaryExpression.Right);

        return divideBinaryExpression;
    }

    protected internal virtual Expression VisitEndsWithBinaryExpression(EndsWithBinaryExpression endsWithBinaryExpression)
    {
        Visit(endsWithBinaryExpression.Left);

        Visit(endsWithBinaryExpression.Right);

        return endsWithBinaryExpression;
    }

    protected internal virtual Expression VisitEqualBinaryExpression(EqualBinaryExpression equalBinaryExpression)
    {
        Visit(equalBinaryExpression.Left);

        Visit(equalBinaryExpression.Right);

        return equalBinaryExpression;
    }

    protected internal virtual Expression VisitGreaterThanBinaryExpression(GreaterThanBinaryExpression greaterThanBinaryExpression)
    {
        Visit(greaterThanBinaryExpression.Left);

        Visit(greaterThanBinaryExpression.Right);

        return greaterThanBinaryExpression;
    }

    protected internal virtual Expression VisitLowerThanBinaryExpression(LowerThanBinaryExpression lowerThanBinaryExpression)
    {
        Visit(lowerThanBinaryExpression.Left);

        Visit(lowerThanBinaryExpression.Right);

        return lowerThanBinaryExpression;
    }

    protected internal virtual Expression VisitModuloBinaryExpression(ModuloBinaryExpression moduloBinaryExpression)
    {
        Visit(moduloBinaryExpression.Left);

        Visit(moduloBinaryExpression.Right);

        return moduloBinaryExpression;
    }

    protected internal virtual Expression VisitMultiplyBinaryExpression(MultiplyBinaryExpression multiplyBinaryExpression)
    {
        Visit(multiplyBinaryExpression.Left);

        Visit(multiplyBinaryExpression.Right);

        return multiplyBinaryExpression;
    }

    protected internal virtual Expression VisitNotEqualBinaryExpression(NotEqualBinaryExpression notEqualBinaryExpression)
    {
        Visit(notEqualBinaryExpression.Left);

        Visit(notEqualBinaryExpression.Right);

        return notEqualBinaryExpression;
    }

    protected internal virtual Expression VisitOrBinaryExpression(OrBinaryExpression orBinaryExpression)
    {
        Visit(orBinaryExpression.Left);

        Visit(orBinaryExpression.Right);

        return orBinaryExpression;
    }

    protected internal virtual Expression VisitSubtractBinaryExpression(SubtractBinaryExpression subtractBinaryExpression)
    {
        Visit(subtractBinaryExpression.Left);

        Visit(subtractBinaryExpression.Right);

        return subtractBinaryExpression;
    }

    protected internal virtual Expression VisitStartsWithBinaryExpression(StartsWithBinaryExpression startsWithBinaryExpression)
    {
        Visit(startsWithBinaryExpression.Left);

        Visit(startsWithBinaryExpression.Right);

        return startsWithBinaryExpression;
    }

    protected internal virtual Statement VisitBreakStatement(BreakStatement breakStatement)
    {
        return breakStatement;
    }

    protected internal virtual Statement VisitCallbackStatement(CallbackStatement callbackStatement)
    {
        return callbackStatement;
    }

    protected internal virtual Statement VisitCaptureStatement(CaptureStatement captureStatement)
    {
        var statements = captureStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return captureStatement;
    }

    protected internal virtual Statement VisitCaseStatement(CaseStatement caseStatement)
    {

        Visit(caseStatement.Expression);

        var blocks = caseStatement.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block is WhenBlock whenBlock)
            {
                var options = whenBlock.Options;
                for (var j = 0; j < options.Count; j++)
                {
                    Visit(options[j]);
                }
                var statements = whenBlock.Statements;
                for (var j = 0; j < statements.Count; j++)
                {
                    Visit(statements[j]);
                }
            }
            else if (block is ElseBlock elseBlock)
            {
                var statements = elseBlock.Statements;
                for (var j = 0; j < statements.Count; j++)
                {
                    Visit(statements[j]);
                }
            }
        }

        return caseStatement;
    }

    protected internal virtual Statement VisitCommentStatement(CommentStatement commentStatement)
    {
        return commentStatement;
    }

    protected internal virtual Statement VisitContinueStatement(ContinueStatement continueStatement)
    {
        return continueStatement;
    }

    protected internal virtual Statement VisitCycleStatement(CycleStatement cycleStatement)
    {
        Visit(cycleStatement.Group);

        var values = cycleStatement.Values;
        for (var i = 0; i < values.Count; i++)
        {
            Visit(values[i]);
        }

        return cycleStatement;
    }

    protected internal virtual Statement VisitDecrementStatement(DecrementStatement decrementStatement)
    {
        return decrementStatement;
    }

    protected internal virtual Statement VisitElseIfStatement(ElseIfStatement elseIfStatement)
    {
        Visit(elseIfStatement.Condition);

        var statements = elseIfStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return elseIfStatement;
    }

    protected internal virtual Statement VisitElseStatement(ElseStatement elseStatement)
    {
        var statements = elseStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return elseStatement;
    }

    protected internal virtual Statement VisitEmptyBlockStatement(EmptyBlockStatement emptyBlockStatement)
    {
        var statements = emptyBlockStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return emptyBlockStatement;
    }

    protected internal virtual Statement VisitEmptyTagStatement(EmptyTagStatement emptyTagStatement)
    {
        return emptyTagStatement;
    }

    protected internal virtual Expression VisitFilterExpression(FilterExpression filterExpression)
    {
        Visit(filterExpression.Input);

        var parameters = filterExpression.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            Visit(parameters[i].Expression);
        }

        return filterExpression;
    }

    protected internal virtual Statement VisitForStatement(ForStatement forStatement)
    {
        Visit(forStatement.Source);
        Visit(forStatement.Limit);
        Visit(forStatement.Offset);

        var statements = forStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        Visit(forStatement.Else);

        return forStatement;
    }

    protected internal virtual Statement VisitTableRowStatement(TableRowStatement tableRowStatement)
    {
        Visit(tableRowStatement.Source);
        Visit(tableRowStatement.Limit);
        Visit(tableRowStatement.Offset);
        Visit(tableRowStatement.Cols);

        var statements = tableRowStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return tableRowStatement;
    }

    protected internal virtual Statement VisitFromStatement(FromStatement fromStatement)
    {
        Visit(fromStatement.Path);

        return fromStatement;
    }

    protected internal virtual Statement VisitIfStatement(IfStatement ifStatement)
    {
        Visit(ifStatement.Condition);
        Visit(ifStatement.Else);

        var statements = ifStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        var elseIfs = ifStatement.ElseIfs;
        for (var i = 0; i < elseIfs.Count; i++)
        {
            Visit(elseIfs[i]);
        }

        return ifStatement;
    }

    protected internal virtual Statement VisitIfChangedStatement(IfChangedStatement ifChangedStatement)
    {
        var statements = ifChangedStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return ifChangedStatement;
    }

    protected internal virtual Statement VisitIncludeStatement(IncludeStatement includeStatement)
    {
        Visit(includeStatement.For);
        var assignStatements = includeStatement.AssignStatements;
        for (var i = 0; i < assignStatements.Count; i++)
        {
            Visit(assignStatements[i]);
        }

        Visit(includeStatement.With);
        Visit(includeStatement.For);
        Visit(includeStatement.Path);

        return includeStatement;
    }

    protected internal virtual Statement VisitIncrementStatement(IncrementStatement incrementStatement)
    {
        return incrementStatement;
    }

    protected internal virtual Statement VisitLiquidStatement(LiquidStatement liquidStatement)
    {
        var statements = liquidStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return liquidStatement;
    }

    protected internal virtual Expression VisitLiteralExpression(LiteralExpression literalExpression)
    {
        return literalExpression;
    }

    protected internal virtual Statement VisitMacroStatement(MacroStatement macroStatement)
    {
        var arguments = macroStatement.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            Visit(arguments[i].Expression);
        }

        var statements = macroStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return macroStatement;
    }

    protected internal virtual Expression VisitMemberExpression(MemberExpression memberExpression)
    {
        return memberExpression;
    }

    protected internal virtual Statement VisitNoOpStatement(NoOpStatement noOpStatement)
    {
        return noOpStatement;
    }

    protected internal virtual Statement VisitParserBlockStatement<T>(ParserBlockStatement<T> parserBlockStatement)
    {
        var statements = parserBlockStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }

        return parserBlockStatement;
    }

    protected internal virtual Statement VisitParserTagStatement<T>(ParserTagStatement<T> parserTagStatement)
    {
        return parserTagStatement;
    }

    protected internal virtual Statement VisitOutputStatement(OutputStatement outputStatement)
    {
        Visit(outputStatement.Expression);

        return outputStatement;
    }

    protected internal virtual Expression VisitRangeExpression(RangeExpression rangeExpression)
    {
        Visit(rangeExpression.From);
        Visit(rangeExpression.To);

        return rangeExpression;
    }

    protected internal virtual Statement VisitRawStatement(RawStatement rawStatement)
    {
        return rawStatement;
    }

    protected internal virtual Statement VisitRenderStatement(RenderStatement renderStatement)
    {
        Visit(renderStatement.With);
        Visit(renderStatement.For);

        var assignStatements = renderStatement.AssignStatements;
        for (var i = 0; i < assignStatements.Count; i++)
        {
            Visit(assignStatements[i]);
        }

        return renderStatement;
    }

    protected internal virtual Statement VisitTemplateStatement(TemplateStatement templateStatement)
    {
        return templateStatement;
    }

    protected internal virtual Statement VisitTextSpanStatement(TextSpanStatement textSpanStatement)
    {
        return textSpanStatement;
    }

    protected internal virtual Statement VisitUnlessStatement(UnlessStatement unlessStatement)
    {
        Visit(unlessStatement.Condition);

        var elseIfs = unlessStatement.ElseIfs;
        for (var i = 0; i < elseIfs.Count; i++)
        {
            Visit(elseIfs[i]);
        }

        Visit(unlessStatement.Else);

        var statements = unlessStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }
        return unlessStatement;
    }

    protected internal virtual Statement VisitWhenStatement(WhenStatement whenStatement)
    {
        var options = whenStatement.Options;
        for (var i = 0; i < options.Count; i++)
        {
            Visit(options[i]);
        }

        var statements = whenStatement.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            Visit(statements[i]);
        }
        return whenStatement;
    }
}
