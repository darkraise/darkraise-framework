using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public sealed class ButtonFontCacheTests : IDisposable
{
    public ButtonFontCacheTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static readonly FieldInfo MeasuredFor = typeof(Button).GetField(
        "_measuredFor",
        BindingFlags.NonPublic | BindingFlags.Instance
    )!;

    [Fact]
    public void CacheKey_CarriesTheFontFamily()
    {
        // A ValueTuple's element names are compiler metadata on the FIELD, not on the type: at runtime
        // the tuple's own fields are Item1/Item2/Item3. So assert on arity and element types, and read
        // the names from the field's TupleElementNamesAttribute.
        var underlying = Nullable.GetUnderlyingType(MeasuredFor.FieldType) ?? MeasuredFor.FieldType;
        var args = underlying.GetGenericArguments();

        Assert.Equal(3, args.Length);
        Assert.Equal(typeof(string), args[2]);

        var names = MeasuredFor.GetCustomAttribute<TupleElementNamesAttribute>()!.TransformNames;
        Assert.Contains("Family", names);
    }

    [Fact]
    public void CacheKey_ResetsAfterAFontChange()
    {
        var button = new Button { Text = "Save" };
        // Seed the cache with a key that matches the current family, as a paint would.
        string seeded = ThemeManager.Current.FontFamily;
        SeedCache(button, "Save", 14f, seeded);

        ThemeManager.SetFontFamily("Consolas");
        button.OnThemeChanged();

        object? key = MeasuredFor.GetValue(button);
        Assert.True(key is null || !KeyMatches(key, "Save", 14f, seeded));
    }

    private static void SeedCache(Button button, string text, float size, string family)
    {
        var keyType = Nullable.GetUnderlyingType(MeasuredFor.FieldType) ?? MeasuredFor.FieldType;
        object key = Activator.CreateInstance(keyType, text, size, family)!;
        MeasuredFor.SetValue(button, key);
    }

    private static bool KeyMatches(object key, string text, float size, string family)
    {
        var type = key.GetType();
        return (string?)type.GetField("Item1")!.GetValue(key) == text
            && (float?)type.GetField("Item2")!.GetValue(key) == size
            && (string?)type.GetField("Item3")!.GetValue(key) == family;
    }
}
