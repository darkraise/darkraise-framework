using System.Numerics;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// BigInt and its prototype; the operations themselves are in JsBigInt.
internal sealed partial class Realm
{
    private void AddBigInt()
    {
        NativeFunction constructor = Constructor(
            "BigInt",
            1,
            BigIntPrototype,
            static (realm, _, arguments) =>
            {
                JsValue value = Operations.ToPrimitive(realm, Argument(arguments, 0), Operations.PreferredType.Number);
                if (!value.IsNumber)
                    return JsBigInt.From(JsBigInt.Of(realm, value));
                if (!IsIntegral(value))
                    throw JsException.Range($"The number {value} cannot be converted to a BigInt because it is not an integer");
                return JsBigInt.From(new BigInteger(value.Number));
            },
            static (_, _, _) => throw JsException.Type("BigInt is not a constructor")
        );
        Method(constructor, "asIntN", 2, static (realm, _, arguments) => Wrapped(realm, arguments, isSigned: true));
        Method(constructor, "asUintN", 2, static (realm, _, arguments) => Wrapped(realm, arguments, isSigned: false));

        Method(
            BigIntPrototype,
            "toLocaleString",
            0,
            static (_, self, _) => Grouped(JsBigInt.Text(ThisBigInt(self, "toLocaleString").AsBigInt))
        );
        Method(
            BigIntPrototype,
            "toString",
            0,
            static (realm, self, arguments) =>
            {
                BigInteger value = ThisBigInt(self, "toString").AsBigInt;
                JsValue given = Argument(arguments, 0);
                double radix = given.IsUndefined ? 10 : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, given));
                if (radix is < 2 or > 36)
                    throw JsException.Range("toString() radix must be between 2 and 36");
                return JsBigInt.Text(value, (int)radix);
            }
        );
        Method(BigIntPrototype, "valueOf", 0, static (_, self, _) => ThisBigInt(self, "valueOf"));
        BigIntPrototype.Add(SymbolToStringTag, "BigInt", PropertyFlags.Configurable);
    }

    private static JsValue ThisBigInt(JsValue self, string method) =>
        self.Tag == JsTag.BigInt ? self
        : self.ObjectOrNull is JsPrimitiveObject { Primitive.Tag: JsTag.BigInt } wrapper ? wrapper.Primitive
        : throw JsException.Type($"BigInt.prototype.{method} requires that 'this' be a BigInt");

    private static JsValue Wrapped(Realm realm, ReadOnlySpan<JsValue> arguments, bool isSigned)
    {
        double bits = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
        if (bits is < 0 or > 9007199254740991)
            throw JsException.Range("Invalid value: not (convertible to) a safe integer");
        return JsBigInt.From(JsBigInt.Wrap(bits, JsBigInt.Of(realm, Argument(arguments, 1)), isSigned));
    }

    private static string Grouped(string digits)
    {
        Heap.Allocate(Heap.StringBytes(digits.Length + digits.Length / 3));
        var text = new StringBuilder(digits.Length + digits.Length / 3);
        int first = digits[0] == '-' ? 1 : 0;
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > first && (digits.Length - i) % 3 == 0)
                text.Append(',');
            text.Append(digits[i]);
        }
        return text.ToString();
    }
}
