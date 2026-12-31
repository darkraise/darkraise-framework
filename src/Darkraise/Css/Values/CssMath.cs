namespace Darkraise.Css.Values;

/// <summary>
/// The math functions of CSS Values 4 with the constants <c>e</c>, <c>pi</c>, <c>infinity</c>, <c>-infinity</c> and
/// <c>NaN</c>. A product needs a number on one side, and a divisor is a number or of the dividend's kind, which gives a
/// number; <c>+</c> and <c>-</c> need whitespace on both sides.
/// </summary>
internal static class CssMath
{
    private static readonly Dictionary<string, CssMathFunction> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mod"] = CssMathFunction.Mod,
        ["rem"] = CssMathFunction.Rem,
        ["abs"] = CssMathFunction.Abs,
        ["sign"] = CssMathFunction.Sign,
        ["sin"] = CssMathFunction.Sin,
        ["cos"] = CssMathFunction.Cos,
        ["tan"] = CssMathFunction.Tan,
        ["asin"] = CssMathFunction.Asin,
        ["acos"] = CssMathFunction.Acos,
        ["atan"] = CssMathFunction.Atan,
        ["atan2"] = CssMathFunction.Atan2,
        ["pow"] = CssMathFunction.Pow,
        ["sqrt"] = CssMathFunction.Sqrt,
        ["hypot"] = CssMathFunction.Hypot,
        ["log"] = CssMathFunction.Log,
        ["exp"] = CssMathFunction.Exp,
    };

    internal static bool IsMathFunction(string name) =>
        name.Equals("calc", StringComparison.OrdinalIgnoreCase)
        || name.Equals("-webkit-calc", StringComparison.OrdinalIgnoreCase)
        || name.Equals("min", StringComparison.OrdinalIgnoreCase)
        || name.Equals("max", StringComparison.OrdinalIgnoreCase)
        || name.Equals("clamp", StringComparison.OrdinalIgnoreCase)
        || name.Equals("round", StringComparison.OrdinalIgnoreCase)
        || Functions.ContainsKey(name);

    /// <summary>The function's value, or null when it does not parse or is of another kind than the caller accepts.</summary>
    internal static CssNumeric? Parse(CssFunction function, Func<CssNumericKind, bool> accepts)
    {
        CssNumeric? value = ParseFunction(function);
        return value is not null && accepts(value.Kind) ? value : null;
    }

    private static CssNumeric? ParseFunction(CssFunction function)
    {
        string name = function.Name.ToLowerInvariant();
        List<List<CssComponentValue>> arguments = SplitArguments(function.Arguments);
        switch (name)
        {
            case "calc" or "-webkit-calc":
                return arguments.Count == 1 ? ParseSum(arguments[0]) : null;
            case "min":
            case "max":
            {
                var values = new List<CssNumeric>(arguments.Count);
                foreach (List<CssComponentValue> argument in arguments)
                {
                    if (ParseSum(argument) is not { } value)
                        return null;
                    values.Add(value);
                }
                return MinMax(name == "max", values);
            }
            case "clamp":
            {
                if (arguments.Count != 3)
                    return null;
                CssNumeric? value = ParseSum(arguments[1]);
                bool isOpenBelow = IsWord(arguments[0], "none");
                bool isOpenAbove = IsWord(arguments[2], "none");
                CssNumeric? minimum = isOpenBelow ? null : ParseSum(arguments[0]);
                CssNumeric? maximum = isOpenAbove ? null : ParseSum(arguments[2]);
                if (value is not null && isOpenBelow)
                    return isOpenAbove ? value
                        : maximum is null ? null
                        : MinMax(isMax: false, [value, maximum]);
                if (value is not null && isOpenAbove)
                    return minimum is null ? null : MinMax(isMax: true, [minimum, value]);
                if (minimum is null || value is null || maximum is null)
                    return null;
                return Clamp(minimum, value, maximum);
            }
            case "round":
            {
                CssMathFunction? strategy = arguments[0] switch
                {
                    var word when IsWord(word, "nearest") => CssMathFunction.Nearest,
                    var word when IsWord(word, "up") => CssMathFunction.Up,
                    var word when IsWord(word, "down") => CssMathFunction.Down,
                    var word when IsWord(word, "to-zero") => CssMathFunction.ToZero,
                    _ => null,
                };
                if (strategy is not null)
                    arguments.RemoveAt(0);
                return Apply(strategy ?? CssMathFunction.Nearest, arguments);
            }
            default:
                return Functions.TryGetValue(name, out CssMathFunction kind) ? Apply(kind, arguments) : null;
        }
    }

    private static bool IsWord(List<CssComponentValue> argument, string word)
    {
        var reader = new CssValueReader(argument);
        return reader.TryKeyword(word) && reader.AtEnd;
    }

    private static CssNumeric? Apply(CssMathFunction function, List<List<CssComponentValue>> written)
    {
        var arguments = new List<CssNumeric>(written.Count);
        foreach (List<CssComponentValue> argument in written)
        {
            if (ParseSum(argument) is not { } value)
                return null;
            arguments.Add(value);
        }
        if (arguments.Count == 0 || Combine(arguments) is not { } shared)
            return null;
        bool isNumber = shared == CssNumericKind.Number;
        CssNumericKind? kind = (function, arguments.Count) switch
        {
            (CssMathFunction.Abs, 1) or (CssMathFunction.Hypot, _) => shared,
            (CssMathFunction.Mod or CssMathFunction.Rem, 2) => shared,
            (CssMathFunction.Nearest or CssMathFunction.Up or CssMathFunction.Down or CssMathFunction.ToZero, 2) => shared,
            (CssMathFunction.Nearest or CssMathFunction.Up or CssMathFunction.Down or CssMathFunction.ToZero, 1) when isNumber =>
                shared,
            (CssMathFunction.Sign, 1) => CssNumericKind.Number,
            (CssMathFunction.Sin or CssMathFunction.Cos or CssMathFunction.Tan, 1)
                when isNumber || shared == CssNumericKind.Angle => CssNumericKind.Number,
            (CssMathFunction.Asin or CssMathFunction.Acos or CssMathFunction.Atan, 1) when isNumber => CssNumericKind.Angle,
            (CssMathFunction.Atan2, 2) => CssNumericKind.Angle,
            (CssMathFunction.Pow, 2) or (CssMathFunction.Log, 1 or 2) when isNumber => shared,
            (CssMathFunction.Sqrt or CssMathFunction.Exp, 1) when isNumber => shared,
            _ => null,
        };
        if (kind is null)
            return null;
        if (function <= CssMathFunction.ToZero && arguments.Count == 1)
            arguments.Add(CssNumeric.Number(1));
        return Fold(new CssNumericFunction(function, arguments, kind.Value));
    }

    // A function of what no element changes is its value.
    private static CssNumeric Fold(CssNumericFunction function)
    {
        foreach (CssNumeric argument in function.Arguments)
            if (argument is not CssNumericLiteral { Unit: CssUnit.None or CssUnit.Px or CssUnit.Deg or CssUnit.S })
                return function;
        CssUnit unit = function.Kind switch
        {
            CssNumericKind.Length => CssUnit.Px,
            CssNumericKind.Angle => CssUnit.Deg,
            CssNumericKind.Time => CssUnit.S,
            _ => CssUnit.None,
        };
        return new CssNumericLiteral(function.Value(), unit);
    }

    private static List<List<CssComponentValue>> SplitArguments(IReadOnlyList<CssComponentValue> values)
    {
        var arguments = new List<List<CssComponentValue>> { new() };
        foreach (CssComponentValue value in values)
        {
            if (value is CssToken { Kind: CssTokenKind.Comma })
                arguments.Add([]);
            else
                arguments[^1].Add(value);
        }
        return arguments;
    }

    // The operands with whether whitespace came before each; an operator is an operand that is a +, -, * or / delim.
    private readonly record struct Item(CssComponentValue Value, bool SpaceBefore);

    private static CssNumeric? ParseSum(List<CssComponentValue> values)
    {
        var items = new List<Item>(values.Count);
        bool space = false;
        foreach (CssComponentValue value in values)
        {
            if (value is CssToken { Kind: CssTokenKind.Whitespace })
            {
                space = true;
                continue;
            }
            items.Add(new Item(value, space));
            space = false;
        }
        int index = 0;
        CssNumeric? result = ParseSum(items, ref index);
        return result is not null && index == items.Count ? result : null;
    }

    private static CssNumeric? ParseSum(List<Item> items, ref int index)
    {
        if (ParseProduct(items, ref index) is not { } first)
            return null;
        var terms = new List<CssNumeric> { first };
        while (index < items.Count && Operator(items[index]) is '+' or '-')
        {
            char op = Operator(items[index])!.Value;
            // `1px +2px` is two operands, and `1px+ 2px` is invalid: both sides of the sign need whitespace.
            if (!items[index].SpaceBefore || index + 1 >= items.Count || !items[index + 1].SpaceBefore)
                return null;
            index++;
            if (ParseProduct(items, ref index) is not { } term)
                return null;
            terms.Add(op == '-' ? Scale(term, -1) : term);
        }
        return terms.Count == 1 ? first : Sum(terms);
    }

    private static CssNumeric? ParseProduct(List<Item> items, ref int index)
    {
        if (ParseOperand(items, ref index) is not { } result)
            return null;
        while (index < items.Count && Operator(items[index]) is '*' or '/')
        {
            char op = Operator(items[index])!.Value;
            index++;
            if (ParseOperand(items, ref index) is not { } operand)
                return null;
            if (op == '/')
            {
                if (operand.IsLiteral(out double divisor, out CssUnit unit) && unit == CssUnit.None)
                    result = Scale(result, 1 / divisor);
                else if (operand.Kind == CssNumericKind.Number)
                    result = Fold(new CssNumericFunction(CssMathFunction.Quotient, [result, operand], result.Kind));
                else if (Combine(result.Kind, operand.Kind) is not null)
                    result = Fold(new CssNumericFunction(CssMathFunction.Quotient, [result, operand], CssNumericKind.Number));
                else
                    return null;
            }
            else if (result.IsLiteral(out double left, out CssUnit leftUnit) && leftUnit == CssUnit.None)
            {
                result = Scale(operand, left);
            }
            else if (operand.IsLiteral(out double right, out CssUnit rightUnit) && rightUnit == CssUnit.None)
            {
                result = Scale(result, right);
            }
            else if (result.Kind == CssNumericKind.Number || operand.Kind == CssNumericKind.Number)
            {
                CssNumericKind kind = result.Kind == CssNumericKind.Number ? operand.Kind : result.Kind;
                result = new CssNumericFunction(CssMathFunction.Product, [result, operand], kind);
            }
            else
            {
                return null;
            }
        }
        return result;
    }

    private static CssNumeric? ParseOperand(List<Item> items, ref int index)
    {
        if (index >= items.Count || Operator(items[index]) is not null)
            return null;
        CssComponentValue value = items[index++].Value;
        switch (value)
        {
            case CssToken { Kind: CssTokenKind.Number } number:
                return CssNumeric.Number(number.NumericValue);
            case CssToken { Kind: CssTokenKind.Percentage } percentage:
                return CssNumeric.Percent(percentage.NumericValue);
            case CssToken { Kind: CssTokenKind.Dimension } dimension:
                if (!CssUnits.TryParse(dimension.Unit, out CssUnit unit) || unit == CssUnit.Fr)
                    return null;
                return Literal(dimension.NumericValue, unit);
            case CssToken { Kind: CssTokenKind.Ident } ident:
                return ident.Value.ToLowerInvariant() switch
                {
                    "e" => CssNumeric.Number(Math.E),
                    "pi" => CssNumeric.Number(Math.PI),
                    "infinity" => CssNumeric.Number(double.PositiveInfinity),
                    "-infinity" => CssNumeric.Number(double.NegativeInfinity),
                    "nan" => CssNumeric.Number(double.NaN),
                    _ => null,
                };
            case CssSimpleBlock { Opening: CssTokenKind.OpenParenthesis } block:
                return ParseSum([.. block.Contents]);
            case CssFunction function when IsMathFunction(function.Name):
                return ParseFunction(function);
            default:
                return null;
        }
    }

    private static char? Operator(Item item) =>
        item.Value is CssToken { Kind: CssTokenKind.Delim, Value: "+" or "-" or "*" or "/" } token ? token.Value[0] : null;

    private static CssNumericLiteral Literal(double value, CssUnit unit)
    {
        (double canonical, CssUnit canonicalUnit) = CssUnits.Canonical(value, unit);
        return new CssNumericLiteral(canonical, canonicalUnit);
    }

    // The kind two terms of a sum or arguments of a comparison have together, or null when they do not mix.
    private static CssNumericKind? Combine(CssNumericKind a, CssNumericKind b)
    {
        if (a == b)
            return a;
        bool aLength = a is CssNumericKind.Length or CssNumericKind.Percentage or CssNumericKind.LengthPercentage;
        bool bLength = b is CssNumericKind.Length or CssNumericKind.Percentage or CssNumericKind.LengthPercentage;
        return aLength && bLength ? CssNumericKind.LengthPercentage : null;
    }

    private static CssNumericKind? Combine(IEnumerable<CssNumeric> values)
    {
        CssNumericKind? kind = null;
        foreach (CssNumeric value in values)
        {
            kind = kind is { } k ? Combine(k, value.Kind) : value.Kind;
            if (kind is null)
                return null;
        }
        return kind;
    }

    private static CssNumeric Scale(CssNumeric value, double factor) =>
        value switch
        {
            CssNumericLiteral literal => new CssNumericLiteral(literal.Value * factor, literal.Unit),
            CssNumericSum sum => new CssNumericSum([.. sum.Terms.Select(t => Scale(t, factor))], sum.Kind),
            CssNumericProduct product => Scale(product.Term, product.Factor * factor),
            _ => new CssNumericProduct(value, factor),
        };

    // Like units add up; the sum is a literal when one unit is left.
    private static CssNumeric? Sum(List<CssNumeric> terms)
    {
        if (Combine(terms) is not { } kind)
            return null;
        var flat = new List<CssNumeric>();
        foreach (CssNumeric term in terms)
        {
            if (term is CssNumericSum nested)
                flat.AddRange(nested.Terms);
            else
                flat.Add(term);
        }
        var byUnit = new Dictionary<CssUnit, double>();
        var units = new List<CssUnit>();
        var others = new List<CssNumeric>();
        foreach (CssNumeric term in flat)
        {
            if (term is CssNumericLiteral literal)
            {
                if (byUnit.TryGetValue(literal.Unit, out double total))
                {
                    byUnit[literal.Unit] = total + literal.Value;
                }
                else
                {
                    byUnit[literal.Unit] = literal.Value;
                    units.Add(literal.Unit);
                }
            }
            else
            {
                others.Add(term);
            }
        }
        var result = new List<CssNumeric>(units.Count + others.Count);
        foreach (CssUnit unit in units)
        {
            double value = byUnit[unit];
            if (value != 0 || units.Count + others.Count == 1)
                result.Add(new CssNumericLiteral(value, unit));
        }
        result.AddRange(others);
        if (result.Count == 0)
            return new CssNumericLiteral(0, units[0]);
        return result.Count == 1 ? result[0] : new CssNumericSum(result, kind);
    }

    private static CssNumeric? MinMax(bool isMax, List<CssNumeric> values)
    {
        if (Combine(values) is not { } kind)
            return null;
        if (SameUnitLiterals(values) is { } unit)
        {
            double result = ((CssNumericLiteral)values[0]).Value;
            foreach (CssNumericLiteral literal in values.Cast<CssNumericLiteral>().Skip(1))
            {
                result =
                    double.IsNaN(result) || double.IsNaN(literal.Value) ? double.NaN
                    : isMax ? Math.Max(result, literal.Value)
                    : Math.Min(result, literal.Value);
            }
            return new CssNumericLiteral(result, unit);
        }
        return new CssNumericMinMax(isMax, values, kind);
    }

    private static CssNumeric? Clamp(CssNumeric minimum, CssNumeric value, CssNumeric maximum)
    {
        if (Combine([minimum, value, maximum]) is not { } kind)
            return null;
        if (SameUnitLiterals([minimum, value, maximum]) is { } unit)
        {
            double min = ((CssNumericLiteral)minimum).Value;
            double val = ((CssNumericLiteral)value).Value;
            double max = ((CssNumericLiteral)maximum).Value;
            double result =
                double.IsNaN(min) || double.IsNaN(val) || double.IsNaN(max) ? double.NaN : Math.Max(min, Math.Min(val, max));
            return new CssNumericLiteral(result, unit);
        }
        return new CssNumericClamp(minimum, value, maximum, kind);
    }

    private static CssUnit? SameUnitLiterals(List<CssNumeric> values)
    {
        if (values[0] is not CssNumericLiteral first)
            return null;
        foreach (CssNumeric value in values)
        {
            if (value is not CssNumericLiteral literal || literal.Unit != first.Unit)
                return null;
        }
        return first.Unit;
    }
}
