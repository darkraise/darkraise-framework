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
/// named rule. A consumer project that opts in with <c>DarkraiseThemeLiteralAnalysis</c> is analyzed whole,
/// not only those folders. Formalizes the pattern families frozen by
/// <c>Darkraise.Win32UI.Tests.LiteralBaselineTests</c> (the Task 8.1 ratchet stopgap) as a
/// superset: every regex pattern that test pins has an equivalent rule here — including Pattern 5's
/// arrow-bodied <c>=&gt; 10f</c> shape, covered by
/// <see cref="AnalyzeArrowExpressionClause"/> — plus additional structural-type and
/// parameter-name coverage the text-based ratchet couldn't express. That ratchet retires once this
/// analyzer is enforced, so the superset relation is a contract, not a nicety.
/// </summary>
/// <remarks>
/// <para>
/// Wired at <see cref="DiagnosticSeverity.Warning"/> (design-polish roadmap Task 8.2a) so the
/// analyzer can land without breaking the 0-error build; Task 8.2b fixes/exempts the flagged
/// sites and flips severity to error. A site is suppressed only by resolving the value from a
/// <c>Tokens.*</c> member (naturally excluded — the walker only inspects literal expressions, and
/// member-access reads never match) or by an explicit <see cref="Theming.ThemeExemptAttribute"/>
/// (member-level scope; see that type's remarks for the statement-level fallback).
/// </para>
/// <para>
/// Scope is gated twice: on the compilation's assembly name (<see cref="TargetAssemblyName"/>) and
/// on the file path (<see cref="IsInScope"/>). Both are required — see
/// <see cref="TargetAssemblyName"/> for why the path check alone is not containment. A consumer
/// project opted in with <c>DarkraiseThemeLiteralAnalysis</c> (<see cref="OptInProperty"/>) skips both
/// gates: every source file of that project is analyzed.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ThemeLiteralAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DRUI020";

    public static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Hardcoded theme literal",
        messageFormat: "Hardcoded {0} literal — resolve from a Tokens.* value or a §3.6 named "
            + "rule, or apply [ThemeExempt(\"reason\")] if this is a sanctioned exception (design-system.md §12)",
        category: "Theming",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Darkraise.Win32UI's Controls/** and Builder/**, and every file of a project that sets "
            + "DarkraiseThemeLiteralAnalysis to true, must resolve colors, font families, radii, padding/gap, font "
            + "weights, font sizes, and durations from ThemeTokens or a documented §3.6 named rule rather than "
            + "hand-rolled literals."
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <summary>
    /// The one assembly DRUI020 analyzes without an opt-in (<see cref="OptInProperty"/> opts a consumer
    /// in). <c>Darkraise.Win32UI.Tests</c> and <c>Darkraise.Win32UIDemo</c>
    /// also reference this analyzer project (pre-existing, for their <c>.draml</c> views), so this
    /// analyzer genuinely runs against their compilations too — the path gate alone would let a
    /// <c>Controls/</c> or <c>Builder/</c> subfolder added to either of them start emitting DRUI020
    /// and break the build once Task 8.2b flips severity to error. Anchoring on the assembly name
    /// makes the intended scope explicit rather than incidental.
    /// </summary>
    private const string TargetAssemblyName = "Darkraise.Win32UI";

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(compilationContext =>
        {
            var isFramework = compilationContext.Compilation.AssemblyName == TargetAssemblyName;
            if (!isFramework && !IsOptedIn(compilationContext.Options.AnalyzerConfigOptionsProvider))
                return;

            // Darkraise.Win32UI is analyzed in Controls/** and Builder/** only; an opted-in consumer is analyzed whole
            // (its theme literals belong in a [ThemeExempt] palette type).
            void Register(Action<SyntaxNodeAnalysisContext> analyze, params SyntaxKind[] kinds) =>
                compilationContext.RegisterSyntaxNodeAction(
                    ctx =>
                    {
                        if (!isFramework || IsInScope(ctx.Node.SyntaxTree.FilePath))
                            analyze(ctx);
                    },
                    kinds
                );

            Register(AnalyzeObjectCreation, SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression);
            Register(AnalyzeStringLiteral, SyntaxKind.StringLiteralExpression);
            Register(AnalyzeInvocation, SyntaxKind.InvocationExpression);
            Register(AnalyzeAssignment, SyntaxKind.SimpleAssignmentExpression);
            Register(AnalyzeEqualsValueClause, SyntaxKind.EqualsValueClause);
            Register(AnalyzeSwitchArm, SyntaxKind.SwitchExpressionArm);
            Register(AnalyzeArrowExpressionClause, SyntaxKind.ArrowExpressionClause);
        });
    }

    /// <summary>
    /// The MSBuild property a consumer project sets to opt in, made visible to analyzers by
    /// <c>Darkraise.ThemeLiteralAnalysis.props</c> through <c>CompilerVisibleProperty</c>.
    /// </summary>
    internal const string OptInProperty = "build_property.DarkraiseThemeLiteralAnalysis";

    private static bool IsOptedIn(AnalyzerConfigOptionsProvider options) =>
        options.GlobalOptions.TryGetValue(OptInProperty, out var value)
        && string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    // ── Scope gate: Controls/** and Builder/** only (never tests, core Darkraise, the generator
    // itself, or samples). Paired with the TargetAssemblyName gate in Initialize — the path check
    // alone matches the substring anywhere in any referencing project's tree. ──────────────────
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
    private static void AnalyzeSwitchArm(SyntaxNodeAnalysisContext ctx)
    {
        var arm = (SwitchExpressionArmSyntax)ctx.Node;
        AnalyzeLiteralByEnclosingMember(ctx, arm, arm.Expression);
    }

    // ── Rule: arrow-expression-bodied member whose body is a bare numeric literal
    // (`protected override float EnterSlideDistance => 10f;`), classified by the enclosing member's
    // own name — the same shape LiteralBaselineTests Pattern 5 pins as `=>\s*10f`. Without this,
    // DRUI020 would not be the superset of the Task 8.1 ratchet it replaces. ────────────────────────
    private static void AnalyzeArrowExpressionClause(SyntaxNodeAnalysisContext ctx)
    {
        var arrow = (ArrowExpressionClauseSyntax)ctx.Node;
        AnalyzeLiteralByEnclosingMember(ctx, arrow, arrow.Expression);
    }

    /// <summary>
    /// Shared body for the two "bare literal, classified by the name of the member it lives in"
    /// rules (switch arm + arrow body). Reports under the canonical bucket vocabulary rather than
    /// the raw matched hint word, so the 8.3-8.5 sweeps read one consistent set of sub-kinds.
    /// </summary>
    private static void AnalyzeLiteralByEnclosingMember(SyntaxNodeAnalysisContext ctx, SyntaxNode node, ExpressionSyntax value)
    {
        if (!IsRawNumericLiteral(value))
            return;

        var kind = ClassifyByEnclosingScopes(node);
        if (kind is null)
            return;
        if (IsExempt(ctx, node))
            return;

        ctx.ReportDiagnostic(Diagnostic.Create(Rule, value.GetLocation(), kind));
    }

    /// <summary>
    /// Walks outward from <paramref name="node"/> through every enclosing named scope — local
    /// variable, local function, then the containing method/property — and returns the first
    /// classification that lands, rather than only consulting the innermost name and giving up.
    /// That distinction is load-bearing: <c>float d = Size switch { _ =&gt; 10f }</c> inside
    /// <c>OverlaySize()</c> names the local <c>d</c>, which says nothing, but the method it lives in
    /// says "size". Stopping at <c>d</c> is what let that exact site (Badge.cs:382 — pinned by
    /// LiteralBaselineTests Pattern 5) escape.
    /// </summary>
    private static string? ClassifyByEnclosingScopes(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            // An accessor needs no case of its own — the walk reaches its PropertyDeclaration.
            var name = current switch
            {
                PropertyDeclarationSyntax p => p.Identifier.Text,
                MethodDeclarationSyntax m => m.Identifier.Text,
                LocalFunctionStatementSyntax lf => lf.Identifier.Text,
                VariableDeclaratorSyntax v => v.Identifier.Text,
                _ => null,
            };

            if (name is not null && ClassifyMemberName(name) is { } kind)
                return kind;

            // Nothing outside the type can name this literal.
            if (current is ClassDeclarationSyntax or StructDeclarationSyntax)
                return null;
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

    /// <summary>
    /// Classifier for the "bare literal inside a named member" rules (switch arm + arrow body).
    /// Broader than <see cref="ClassifyName"/>: it additionally matches pure-dimension words
    /// (size/diameter/distance/offset) and the <c>...Ms</c> millisecond suffix, because here the
    /// name being read is the member the literal is the whole value of — a far narrower, more
    /// intentional shape than an arbitrary argument bound to a parameter slot, so the extra
    /// vocabulary does not carry <see cref="ClassifyName"/>'s false-positive risk. Returns the same
    /// canonical bucket vocabulary as every other rule.
    /// </summary>
    private static string? ClassifyMemberName(string name)
    {
        var n = name.ToLowerInvariant();
        // "fontsize" must precede the bare "size" check below — FontSizeFor is a font size, not a
        // generic dimension.
        if (n.Contains("fontsize"))
            return "font-size";
        if (n.Contains("weight"))
            return "font-weight";
        if (n.Contains("radius"))
            return "radius";
        if (n.Contains("gap") || n.Contains("padding") || n.Contains("spacing"))
            return "padding/gap";
        // `EndsWith("Ms")` on the original casing, not the lowered copy: the .NET convention for a
        // millisecond-valued member (MotionOpenMs, CloseGraceMs, HoverOutMs). Matching "ms"
        // case-insensitively anywhere would fire on any name containing "items"/"forms"/"terms".
        if (n.Contains("duration") || name.EndsWith("Ms", StringComparison.Ordinal))
            return "duration";
        if (n.Contains("size") || n.Contains("diameter") || n.Contains("distance") || n.Contains("offset"))
            return "size";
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
    // nearest field/property/method/constructor/indexer/local-function declaration (or, if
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
                // No EventDeclarationSyntax branch: ThemeExemptAttribute's AttributeUsage omits
                // AttributeTargets.Event, so [ThemeExempt] cannot compile on an event and the walk
                // would never find one. Local functions need no branch of their own either —
                // AttributeTargets.Method covers them.
                PropertyDeclarationSyntax
                or MethodDeclarationSyntax
                or ConstructorDeclarationSyntax
                or IndexerDeclarationSyntax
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
