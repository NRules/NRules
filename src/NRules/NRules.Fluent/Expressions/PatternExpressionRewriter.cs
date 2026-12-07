using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using NRules.RuleModel;

namespace NRules.Fluent.Expressions;

/// <summary>
/// Rewrites an expression applied to a pattern, normalizing the pattern parameter
/// to the pattern's declaration.
/// </summary>
/// <param name="patternDeclaration">Declaration of the pattern.</param>
/// <param name="symbolLookup">Lookup table of declarations visible to the expression.</param>
/// <param name="omitUnusedPatternParameter">
/// If <c>true</c>, the pattern parameter is removed from the rewritten expression when the
/// expression body does not reference it, so that the expression's imports reflect
/// only the facts the expression actually depends on.
/// </param>
internal class PatternExpressionRewriter(
    Declaration patternDeclaration,
    ISymbolLookup symbolLookup,
    bool omitUnusedPatternParameter = false)
    : ExpressionRewriter(symbolLookup)
{
    private ParameterExpression? _originalParameter;
    private bool _isPatternParameterUsed;

    protected override void InitParameters(LambdaExpression expression)
    {
        _originalParameter = expression.Parameters.Single();
        _isPatternParameterUsed = false;
        var normalizedParameter = patternDeclaration.ToParameterExpression();
        Parameters.Add(normalizedParameter);
    }

    protected override Expression VisitParameter(ParameterExpression node)
    {
        if (node == _originalParameter || node == Parameters[0])
        {
            _isPatternParameterUsed = true;
            return Parameters[0];
        }
        return base.VisitParameter(node);
    }

    protected override IEnumerable<ParameterExpression> GetFinalParameters()
    {
        if (omitUnusedPatternParameter && !_isPatternParameterUsed)
            return Parameters.Skip(1);
        return Parameters;
    }
}
