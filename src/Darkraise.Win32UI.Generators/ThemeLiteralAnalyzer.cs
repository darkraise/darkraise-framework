using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Win32UI.Generators;

/// <summary>
/// DRUI020 — flags hardcoded theme literals (colors, font-family strings, radii, padding/gap,
/// font weights, font sizes, durations) written directly into <c>Controls/**</c> or
/// <c>Builder/**</c> source instead of resolving from <c>ThemeTokens</c> or a documented §3.6
/// named rule. Formalizes the pattern families frozen by
/// <c>Darkraise.Tests.Win32UI.LiteralBaselineTests</c> (the Task 8.1 ratchet stopgap) as a
/// superset: every regex pattern that test pins has an equivalent rule here, plus additional
/// structural-type and parameter-name coverage the text-based ratchet couldn't express.
/// </summary>
/// <remarks>
/// Wired at <see cref="DiagnosticSeverity.Warning"/> (design-polish roadmap Task 8.2a) so the
/// analyzer can land without breaking the 0-error build; Task 8.2b fixes/exempts the flagged
/// sites and flips severity to error. A site is suppressed only by resolving the value from a
/// <c>Tokens.*</c> member (naturally excluded — the walker only inspects literal expressions, and
/// member-access reads never match) or by an explicit <see cref="Theming.ThemeExemptAttribute"/>
/// (member-level scope; see that type's remarks for the statement-level fallback).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ThemeLiteralAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DRUI020";

    public static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Hardcoded theme literal",
        messageFormat: "Hardcoded {0} literal in Controls/Builder — resolve from a Tokens.* value or a §3.6 named "
            + "rule, or apply [ThemeExempt(\"reason\")] if this is a sanctioned exception (design-system.md §12)",
        category: "Theming",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Controls/** and Builder/** must resolve colors, font families, radii, padding/gap, font "
            + "weights, font sizes, and durations from ThemeTokens or a documented §3.6 named rule rather than "
            + "hand-rolled literals."
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(
            AnalyzeObjectCreation,
            SyntaxKind.ObjectCreationExpression,
            SyntaxKind.ImplicitObjectCreationExpression
        );
        context.RegisterSyntaxNodeAction(AnalyzeStringLiteral, SyntaxKind.StringLiteralExpression);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeAssignment, SyntaxKind.SimpleAssignmentExpression);
        context.RegisterSyntaxNodeAction(AnalyzeEqualsValueClause, SyntaxKind.EqualsValueClause);
        context.RegisterSyntaxNodeAction(AnalyzeSwitchArm, SyntaxKind.SwitchExpressionArm);
    }

    // ── Scope gate: Controls/** and Builder/** only (never tests, core Darkraise, the generator
    // itself, or samples) ─────────────────────────────────────────────────────────────────────
    private static bool IsInScope(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            return false;
        var normalized = filePath!.Replace('\\', '/');
        // IndexOf covers real (always-anchored-mid-path) compiler paths; StartsWith additionally
        // covers a bare relative path with no leading separator (e.g. test fixtures).
        return normalized.IndexOf("/Controls/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.IndexOf("/Builder/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.StartsWith("Controls/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("Builder/", StringComparison.OrdinalIgnoreCase);
    }

    // ── Rule: `new Color(...)` / `new Padding(...)` / `new Margin(...)` / `new CornerRadius(...)`
    // (including target-typed `new(...)`) fed a raw numeric literal, plus the generic
    // parameter-name bucket for every other constructor (covers the "~40 constructor gaps" class,
    // review finding L12 — e.g. `new StackLayout(Orientation.Vertical, 4)`). ────────────────────
    private static readonly Dictionary<string, string> StructuralTypeKinds = new(StringComparer.Ordinal)
    {
        ["Darkraise.Win32UI.Graphics.Color"] = "color",
        ["Darkraise.Win32UI.Layout.Padding"] = "padding/gap",
        ["Darkraise.Win32UI.Layout.Margin"] = "padding/gap",
        ["Darkraise.Win32UI.Graphics.CornerRadius"] = "radius",
    };

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var argList = ctx.Node switch
        {
            ObjectCreationExpressionSyntax o => o.ArgumentList,
            ImplicitObjectCreationExpressionSyntax i => i.ArgumentList,
            _ => null,
        };
        if (argList is null)
            return;

        var typeInfo = ctx.SemanticModel.GetTypeInfo(ctx.Node, ctx.CancellationToken);
        var typeName = typeInfo.Type?.ToDisplayString();
        if (typeName is not null && StructuralTypeKinds.TryGetValue(typeName, out var kind))
        {
            foreach (var arg in argList.Arguments)
            {
                if (IsRawNumericLiteral(arg.Expression) && !IsExempt(ctx, arg))
                    ctx.ReportDiagnostic(Diagnostic.Create(Rule, arg.Expression.GetLocation(), kind));
            }
            return;
        }

        var method = ctx.SemanticModel.GetSymbolInfo(ctx.Node, ctx.CancellationToken).Symbol as IMethodSymbol;
        AnalyzeArgumentsByParameterName(ctx, argList, method);
    }

    // ── Rule: font-family string literals ("Consolas", "Segoe UI", ...) — superset of the
    // ratchet's FontFamilyPattern (same family list, matched per-literal instead of per-line). ──
    private static readonly string[] FontFamilyPrefixes =
    [
        "Consolas",
        "Segoe",
        "Cascadia",
        "Arial",
        "Calibri",
        "Times New Roman",
        "Courier New",
        "Verdana",
        "Tahoma",
        "Georgia",
    ];

    private static void AnalyzeStringLiteral(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var literal = (LiteralExpressionSyntax)ctx.Node;
        var value = literal.Token.ValueText;
        if (string.IsNullOrEmpty(value))
            return;
        if (!FontFamilyPrefixes.Any(p => value.StartsWith(p, StringComparison.Ordinal)))
            return;
        if (IsExempt(ctx, literal))
            return;

        ctx.ReportDiagnostic(Diagnostic.Create(Rule, literal.GetLocation(), "font-family"));
    }

    // ── Rule: `TimeSpan.FromMilliseconds(<literal>)` (duration) and `Color.FromArgb(<literal>...)`
    // (color, incl. the 0xAARRGGBB packed-int overload) — superset of the ratchet's DurationPattern
    // — plus the generic parameter-name bucket for every other invocation. ─────────────────────
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var invocation = (InvocationExpressionSyntax)ctx.Node;
        var method = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
        if (method is null)
            return;

        if (method.Name == "FromMilliseconds" && method.ContainingType?.ToDisplayString() == "System.TimeSpan")
        {
            foreach (var arg in invocation.ArgumentList.Arguments)
            {
                if (IsRawNumericLiteral(arg.Expression) && !IsExempt(ctx, arg))
                    ctx.ReportDiagnostic(Diagnostic.Create(Rule, arg.Expression.GetLocation(), "duration"));
            }
            return;
        }

        if (method.Name == "FromArgb" && method.ContainingType?.ToDisplayString() == "Darkraise.Win32UI.Graphics.Color")
        {
            foreach (var arg in invocation.ArgumentList.Arguments)
            {
                if (IsRawNumericLiteral(arg.Expression) && !IsExempt(ctx, arg))
                    ctx.ReportDiagnostic(Diagnostic.Create(Rule, arg.Expression.GetLocation(), "color"));
            }
            return;
        }

        AnalyzeArgumentsByParameterName(ctx, invocation.ArgumentList, method);
    }

    // ── Shared: for any argument list, flag raw numeric literals bound to a parameter whose name
    // reads as a radius/padding-gap/weight/font-size/duration position. ────────────────────────
    private static void AnalyzeArgumentsByParameterName(
        SyntaxNodeAnalysisContext ctx,
        ArgumentListSyntax? argList,
        IMethodSymbol? method
    )
    {
        if (argList is null || method is null)
            return;

        var parameters = method.Parameters;
        for (var i = 0; i < argList.Arguments.Count; i++)
        {
            var arg = argList.Arguments[i];
            if (!IsRawNumericLiteral(arg.Expression))
                continue;

            var paramName = ResolveParameterName(arg, parameters, i);
            if (paramName is null)
                continue;

            var kind = ClassifyName(paramName);
            if (kind is null)
                continue;
            if (IsExempt(ctx, arg))
                continue;

            ctx.ReportDiagnostic(Diagnostic.Create(Rule, arg.Expression.GetLocation(), kind));
        }
    }

    private static string? ResolveParameterName(ArgumentSyntax arg, ImmutableArray<IParameterSymbol> parameters, int index)
    {
        if (arg.NameColon is not null)
            return arg.NameColon.Name.Identifier.Text;
        if (index >= 0 && index < parameters.Length)
            return parameters[index].Name;
        if (parameters.Length > 0 && parameters[parameters.Length - 1].IsParams)
            return parameters[parameters.Length - 1].Name;
        return null;
    }

    // ── Rule: property/field assignment (`FontWeight = 700;`) whose target name reads as a
    // radius/padding-gap/weight/font-size/duration position — superset of the ratchet's
    // WeightPattern (`FontWeight\s*=\s*\d`). ────────────────────────────────────────────────────
    private static void AnalyzeAssignment(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var assignment = (AssignmentExpressionSyntax)ctx.Node;
        if (!IsRawNumericLiteral(assignment.Right))
            return;

        var leftName = assignment.Left switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            _ => null,
        };
        if (leftName is null)
            return;

        var kind = ClassifyName(leftName);
        if (kind is null)
            return;
        if (IsExempt(ctx, assignment))
            return;

        ctx.ReportDiagnostic(Diagnostic.Create(Rule, assignment.Right.GetLocation(), kind));
    }

    // ── Rule: field/property/parameter initializer (`private const int IconTextGap = 8;`) whose
    // target name reads as a radius/padding-gap/weight/font-size/duration position — covers review
    // finding L11 (`IconTextGap = 8`) and default parameter values (`int durationMs = 200`). ─────
    private static void AnalyzeEqualsValueClause(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var clause = (EqualsValueClauseSyntax)ctx.Node;
        if (!IsRawNumericLiteral(clause.Value))
            return;

        var name = clause.Parent switch
        {
            VariableDeclaratorSyntax v => v.Identifier.Text,
            PropertyDeclarationSyntax p => p.Identifier.Text,
            ParameterSyntax prm => prm.Identifier.Text,
            _ => null,
        };
        if (name is null)
            return;

        var kind = ClassifyName(name);
        if (kind is null)
            return;
        if (IsExempt(ctx, clause))
            return;

        ctx.ReportDiagnostic(Diagnostic.Create(Rule, clause.Value.GetLocation(), kind));
    }

    // ── Rule: switch-expression arm resolving to a bare numeric literal inside a member whose own
    // name reads as a dimension (`BadgeSize.Sm => 10f` inside a font-size/diameter accessor) —
    // superset of the ratchet's FontSizePattern `=>\s*10f` half. ──────────────────────────────────
    private static readonly string[] DimensionNameHints =
    [
        "size",
        "radius",
        "weight",
        "gap",
        "padding",
        "spacing",
        "duration",
        "diameter",
        "distance",
        "offset",
    ];

    private static void AnalyzeSwitchArm(SyntaxNodeAnalysisContext ctx)
    {
        if (!IsInScope(ctx.Node.SyntaxTree.FilePath))
            return;

        var arm = (SwitchExpressionArmSyntax)ctx.Node;
        if (!IsRawNumericLiteral(arm.Expression))
            return;

        var enclosingName = FindEnclosingMemberName(arm);
        if (enclosingName is null)
            return;

        var lower = enclosingName.ToLowerInvariant();
        var hint = DimensionNameHints.FirstOrDefault(h => lower.Contains(h));
        if (hint is null)
            return;
        if (IsExempt(ctx, arm))
            return;

        ctx.ReportDiagnostic(Diagnostic.Create(Rule, arm.Expression.GetLocation(), hint));
    }

    private static string? FindEnclosingMemberName(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case PropertyDeclarationSyntax p:
                    return p.Identifier.Text;
                case MethodDeclarationSyntax m:
                    return m.Identifier.Text;
                case LocalFunctionStatementSyntax lf:
                    return lf.Identifier.Text;
                case AccessorDeclarationSyntax when current.Parent?.Parent is PropertyDeclarationSyntax pp:
                    return pp.Identifier.Text;
                case VariableDeclaratorSyntax v:
                    return v.Identifier.Text;
            }
        }
        return null;
    }

    // ── Shared naming classifier: parameter/property/field names that read as a radius, padding,
    // gap, spacing, font-weight, font-size, or duration position. Deliberately does NOT match bare
    // "size"/"width"/"height" — those are general dimensions, not the narrow font-size family the
    // Task 8.1 ratchet already scoped (see LiteralBaselineTests' FontSizePattern comment). Plain
    // substring containment (no word-boundary check), matching the ratchet's own regex philosophy:
    // over-firing on a rare coincidental substring is an acceptable false-positive at WARN
    // severity, whereas under-firing would silently miss a real site. ─────────────────────────────
    private static string? ClassifyName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("fontsize"))
            return "font-size";
        if (n.Contains("weight"))
            return "font-weight";
        if (n.Contains("radius"))
            return "radius";
        if (n.Contains("gap"))
            return "padding/gap";
        if (n.Contains("padding"))
            return "padding/gap";
        if (n.Contains("spacing"))
            return "padding/gap";
        if (n.Contains("duration"))
            return "duration";
        return null;
    }

    // ── Literal detection: unwraps parens/casts/unary +-/checked-unchecked so `(float)6`,
    // `-1`, and `checked(8)` are all recognized as raw literals, not just bare tokens. ─────────────
    private static bool IsRawNumericLiteral(ExpressionSyntax expr) => Unwrap(expr).IsKind(SyntaxKind.NumericLiteralExpression);

    private static ExpressionSyntax Unwrap(ExpressionSyntax expr)
    {
        while (true)
        {
            switch (expr)
            {
                case ParenthesizedExpressionSyntax p:
                    expr = p.Expression;
                    continue;
                case PrefixUnaryExpressionSyntax u
                    when u.IsKind(SyntaxKind.UnaryMinusExpression) || u.IsKind(SyntaxKind.UnaryPlusExpression):
                    expr = u.Operand;
                    continue;
                case CastExpressionSyntax c:
                    expr = c.Expression;
                    continue;
                case CheckedExpressionSyntax chk:
                    expr = chk.Expression;
                    continue;
                default:
                    return expr;
            }
        }
    }

    // ── [ThemeExempt] suppression: member-level scope. Walks up from the flagged node to the
    // nearest field/property/method/constructor/indexer/event/local-function declaration (or, if
    // none carries the attribute, the containing type for a class/struct-level exemption) and
    // checks its symbol's attributes by fully-qualified attribute-class name — resolved
    // semantically, so it matches regardless of using-alias or qualification style at the call
    // site. See Theming.ThemeExemptAttribute's remarks for the statement-level fallback (pragma). ─
    private const string ThemeExemptAttributeName = "Darkraise.Win32UI.Theming.ThemeExemptAttribute";

    private static bool IsExempt(SyntaxNodeAnalysisContext ctx, SyntaxNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            ISymbol? symbol = current switch
            {
                FieldDeclarationSyntax f when f.Declaration.Variables.Count > 0 => ctx.SemanticModel.GetDeclaredSymbol(
                    f.Declaration.Variables[0],
                    ctx.CancellationToken
                ),
                PropertyDeclarationSyntax
                or MethodDeclarationSyntax
                or ConstructorDeclarationSyntax
                or IndexerDeclarationSyntax
                or EventDeclarationSyntax
                or LocalFunctionStatementSyntax
                or ClassDeclarationSyntax
                or StructDeclarationSyntax => ctx.SemanticModel.GetDeclaredSymbol(current, ctx.CancellationToken),
                _ => null,
            };

            if (symbol is not null)
            {
                if (HasThemeExempt(symbol) || (symbol.ContainingType is { } t && HasThemeExempt(t)))
                    return true;
            }

            if (current is ClassDeclarationSyntax or StructDeclarationSyntax)
                return false;
        }
        return false;
    }

    private static bool HasThemeExempt(ISymbol symbol) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ThemeExemptAttributeName);
}
