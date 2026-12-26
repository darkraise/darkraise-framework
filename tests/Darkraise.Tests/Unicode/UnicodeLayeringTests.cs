using System.Globalization;
using System.Reflection;
using System.Text;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// <c>Darkraise.Text.Unicode</c> names only the BCL and itself (text shaping plan, D1), so PDF text extraction can
/// reorder text with it alone; and it reads no property from the runtime's Unicode data, whose version follows the
/// runtime's: no <c>CharUnicodeInfo</c>, <c>StringInfo</c>, <c>TextInfo</c>, <c>CompareInfo</c>, normalization, or
/// property method of <c>char</c> and <c>Rune</c> but the surrogate and ASCII ones.
/// </summary>
public sealed class UnicodeLayeringTests
{
    private const string Unicode = "Darkraise.Text.Unicode";

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Type[] RuntimeData =
    [
        typeof(CharUnicodeInfo),
        typeof(StringInfo),
        typeof(TextInfo),
        typeof(CompareInfo),
    ];

    private static readonly string[] AllowedCharacterMethods =
    [
        "IsSurrogate",
        "IsHighSurrogate",
        "IsLowSurrogate",
        "IsSurrogatePair",
        "IsAscii",
        "IsAsciiDigit",
        "IsAsciiHexDigit",
        "IsAsciiHexDigitLower",
        "IsAsciiHexDigitUpper",
        "IsAsciiLetter",
        "IsAsciiLetterLower",
        "IsAsciiLetterUpper",
        "IsAsciiLetterOrDigit",
        "IsBetween",
        "IsValid",
    ];

    [Fact]
    public void The_module_names_only_the_BCL_and_itself()
    {
        Type[] types = [.. typeof(UnicodeProperties).Assembly.GetTypes().Where(type => In(type.Namespace, Unicode))];
        Assert.Contains(typeof(UnicodeScript), types);
        Assert.Contains(types, type => type.Namespace == Unicode + ".Data");

        string[] convictions = [.. types.SelectMany(Convictions).Distinct().Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void A_type_that_names_the_engine_is_convicted()
    {
        Assert.Contains(Convictions(typeof(ImageServer)), line => line.Contains("Darkraise.Imaging.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_runtime_s_Unicode_data_is_convicted_and_ASCII_and_surrogate_tests_are_not()
    {
        string[] convictions = [.. Convictions(typeof(Probe))];

        Assert.Contains(convictions, line => line.EndsWith("System.Char.GetUnicodeCategory", StringComparison.Ordinal));
        Assert.Contains(convictions, line => line.EndsWith("System.Text.Rune.IsLetter", StringComparison.Ordinal));
        Assert.Contains(convictions, line => line.EndsWith("System.String.Normalize", StringComparison.Ordinal));
        Assert.Contains(convictions, line => line.EndsWith("System.Globalization.CharUnicodeInfo", StringComparison.Ordinal));
        Assert.DoesNotContain(convictions, line => line.Contains("IsAsciiDigit", StringComparison.Ordinal));
        Assert.DoesNotContain(convictions, line => line.Contains("IsHighSurrogate", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Convictions(Type type)
    {
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (In(referenced.Namespace, "Darkraise") && !In(referenced.Namespace, Unicode))
                yield return $"{type.FullName} -> {referenced.FullName}";
            if (RuntimeData.Contains(referenced))
                yield return $"{type.FullName} -> {referenced.FullName}";
        }

        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
        {
            foreach (MethodBase called in IlTypeReferences.Members(method).OfType<MethodBase>())
            {
                if (ReadsRuntimeData(called))
                    yield return $"{type.FullName}.{method.Name} -> {called.DeclaringType!.FullName}.{called.Name}";
            }
        }
    }

    private static bool ReadsRuntimeData(MethodBase method)
    {
        Type? owner = method.DeclaringType;
        if (owner == typeof(string))
            return method.Name is "Normalize" or "IsNormalized";
        if (owner != typeof(char) && owner != typeof(Rune))
            return false;
        bool property =
            method.Name.StartsWith("Is", StringComparison.Ordinal) || method.Name is "GetUnicodeCategory" or "GetNumericValue";
        return property && !AllowedCharacterMethods.Contains(method.Name);
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));

    private static class Probe
    {
        internal static int Use(string text) =>
            (int)char.GetUnicodeCategory(text[0])
            + (Rune.IsLetter(new Rune(text[1])) ? 1 : 0)
            + text.Normalize().Length
            + (int)CharUnicodeInfo.GetUnicodeCategory(text, 0)
            + (char.IsAsciiDigit(text[2]) ? 1 : 0)
            + (char.IsHighSurrogate(text[3]) ? 1 : 0);
    }
}
