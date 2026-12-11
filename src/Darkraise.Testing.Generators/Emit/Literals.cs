using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Testing.Generators.Emit;

internal static class Literals
{
    // Types as generated code declares them: global:: qualified, with nullable reference annotations kept.
    public static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
        SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
    );

    public static string Type(ITypeSymbol type) => type.ToDisplayString(TypeFormat);

    public static string String(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    // An expression of the constant's own type; the target only decides how null is written, since the conversion to
    // the target is left to the compiler (an implicit one, as the language allows it).
    public static string Of(TypedConstant constant, ITypeSymbol? target)
    {
        if (constant.IsNull)
            return Null(target);
        switch (constant.Kind)
        {
            case TypedConstantKind.Array:
                ITypeSymbol element = ((IArrayTypeSymbol)constant.Type!).ElementType;
                return "new "
                    + Type(element)
                    + "[] { "
                    + string.Join(", ", constant.Values.Select(value => Of(value, element)))
                    + " }";
            case TypedConstantKind.Type:
                return "typeof(" + TypeOf((ITypeSymbol)constant.Value!) + ")";
            case TypedConstantKind.Enum:
                return "((" + Type(constant.Type!) + ")" + Primitive(constant.Value!) + ")";
            default:
                return Primitive(constant.Value!);
        }
    }

    // A null for a non-nullable reference is what xUnit passes too; the ! keeps it from warning in generated code.
    public static string Null(ITypeSymbol? target) => target is { IsReferenceType: true } ? "null!" : "null";

    private static string TypeOf(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsUnboundGenericType: true } unbound)
            return Type(type);
        string name = unbound.ConstructedFrom.ToDisplayString(
            SymbolDisplayFormat.FullyQualifiedFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None)
        );
        return name + "<" + new string(',', unbound.Arity - 1) + ">";
    }

    private static string Primitive(object value) =>
        value switch
        {
            string text => String(text),
            char character => SymbolDisplay.FormatLiteral(character, quote: true),
            bool flag => flag ? "true" : "false",
            double number => Floating(number, "D"),
            float number => Floating(number, "F"),
            int number => "(" + number.ToString(CultureInfo.InvariantCulture) + ")",
            long number => "(" + number.ToString(CultureInfo.InvariantCulture) + "L)",
            uint number => "(" + number.ToString(CultureInfo.InvariantCulture) + "U)",
            ulong number => "(" + number.ToString(CultureInfo.InvariantCulture) + "UL)",
            short number => "((short)" + number.ToString(CultureInfo.InvariantCulture) + ")",
            ushort number => "((ushort)" + number.ToString(CultureInfo.InvariantCulture) + ")",
            sbyte number => "((sbyte)" + number.ToString(CultureInfo.InvariantCulture) + ")",
            byte number => "((byte)" + number.ToString(CultureInfo.InvariantCulture) + ")",
            _ => throw new ArgumentException("An attribute cannot hold a constant of type " + value.GetType().FullName),
        };

    private static string Floating(double number, string suffix)
    {
        string type = suffix == "D" ? "double" : "float";
        if (double.IsNaN(number))
            return type + ".NaN";
        if (double.IsPositiveInfinity(number))
            return type + ".PositiveInfinity";
        if (double.IsNegativeInfinity(number))
            return type + ".NegativeInfinity";
        string text =
            suffix == "D"
                ? number.ToString("R", CultureInfo.InvariantCulture)
                : ((float)number).ToString("R", CultureInfo.InvariantCulture);
        return "(" + text + suffix + ")";
    }
}
