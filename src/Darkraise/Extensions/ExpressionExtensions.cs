using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Extensions;

public static class ExpressionExtensions
{
    public static MemberInfo GetMemberInfo(this Expression expression)
    {
        var lambda = (LambdaExpression)expression;

        MemberExpression memberExpression = lambda.Body is UnaryExpression unaryExpression
            ? (MemberExpression)unaryExpression.Operand
            : (MemberExpression)lambda.Body;
        return memberExpression.Member;
    }
}
