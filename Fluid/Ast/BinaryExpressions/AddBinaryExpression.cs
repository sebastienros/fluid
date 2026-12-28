using Fluid.Values;

namespace Fluid.Ast.BinaryExpressions
{
    public sealed class AddBinaryExpression : BinaryExpression
    {
        public AddBinaryExpression(Expression left, Expression right) : base(left, right)
        {
        }

        internal override FluidValue Evaluate(FluidValue leftValue, FluidValue rightValue, TemplateContext context)
        {
            if (leftValue is StringValue)
            {
                var left = leftValue.ToStringValue(context);

                return new StringValue(context.EnsureOutputSize(left + rightValue.ToStringValue(context), left));
            }

            if (leftValue is NumberValue)
            {
                return NumberValue.Create(leftValue.ToNumberValue() + rightValue.ToNumberValue());
            }

            return NilValue.Instance;
        }

        protected internal override Expression Accept(AstVisitor visitor) => visitor.VisitAddBinaryExpression(this);
    }
}
