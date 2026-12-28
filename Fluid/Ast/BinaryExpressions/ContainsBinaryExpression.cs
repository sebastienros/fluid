using Fluid.Values;

namespace Fluid.Ast.BinaryExpressions
{
    public sealed class ContainsBinaryExpression : BinaryExpression
    {
        public ContainsBinaryExpression(Expression left, Expression right) : base(left, right)
        {
        }

        internal override FluidValue Evaluate(FluidValue leftValue, FluidValue rightValue, TemplateContext context)
        {
            if (leftValue.Type == FluidValues.String && rightValue.Type == FluidValues.Array)
            {
                // Contains() converts the array to a string without the limits of the context.
                rightValue = new StringValue(rightValue.ToStringValue(context));
            }

            var comparisonResult = leftValue.Contains(rightValue);
            return new BinaryExpressionFluidValue(leftValue, comparisonResult);
        }

        protected internal override Expression Accept(AstVisitor visitor) => visitor.VisitContainsBinaryExpression(this);
    }
}