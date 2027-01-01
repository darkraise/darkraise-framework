using System.Globalization;
using System.Reflection;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Darkraise.Text.Shaping;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// <c>Darkraise.Text.Shaping</c> names only the BCL, <c>Darkraise.IO</c>, <c>Darkraise.Text.Unicode</c>,
/// <c>Darkraise.Text.Fonts</c>, itself and the file-format failures (text shaping plan D1), and reads no property from
/// the runtime's Unicode data, whose version follows the runtime's.
/// </summary>
public sealed class ShapingLayeringTests
{
    private const string Shaping = "Darkraise.Text.Shaping";

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Type[] Failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(UnsupportedFormatException),
        typeof(LimitExceededException),
    ];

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
    public void The_module_names_only_the_layers_below_it_and_no_runtime_Unicode_data()
    {
        Type[] types = [.. typeof(TextShaper).Assembly.GetTypes().Where(type => In(type.Namespace, Shaping))];
        Assert.Contains(typeof(ShapingFont), types);
        Assert.Contains(types, type => type.Namespace == Shaping + ".OpenType");
        Assert.Contains(types, type => type.Namespace == Shaping + ".Shapers");

        string[] convictions = [.. types.SelectMany(Convictions).Distinct().Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void A_type_that_names_the_engine_or_runtime_Unicode_data_is_convicted()
    {
        Assert.Contains(Convictions(typeof(ImageServer)), line => line.Contains("Darkraise.Imaging.", StringComparison.Ordinal));
        Assert.Contains(
            Convictions(typeof(Probe)),
            line => line.EndsWith("System.Char.GetUnicodeCategory", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(Convictions(typeof(Probe)), line => line.Contains("IsAsciiDigit", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Convictions(Type type)
    {
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (!MayName(referenced) || RuntimeData.Contains(referenced))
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

    private static bool MayName(Type type) =>
        !In(type.Namespace, "Darkraise")
        || In(type.Namespace, Shaping)
        || In(type.Namespace, "Darkraise.Text.Unicode")
        || In(type.Namespace, "Darkraise.Text.Fonts")
        || In(type.Namespace, "Darkraise.IO")
        || Failures.Contains(type);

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
        internal static int Use(string text) => (int)char.GetUnicodeCategory(text[0]) + (char.IsAsciiDigit(text[1]) ? 1 : 0);
    }
}
