using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Simplified Windows registry access.
/// Key paths support shorthand hive prefixes:
/// "HKCU\Software\MyApp" or "HKEY_CURRENT_USER\Software\MyApp".
/// </summary>
[SupportedOSPlatform("windows")]
public static class RegistryHelper
{
    /// <summary>Reads a registry value. Returns <paramref name="defaultValue"/> if the key or value does not exist.</summary>
    public static object? GetValue(string keyPath, string? valueName = null, object? defaultValue = null)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetValue(valueName, defaultValue) ?? defaultValue;
    }

    /// <summary>Reads a registry value and casts it to <typeparamref name="T"/>. Returns <paramref name="defaultValue"/> when absent or on cast failure.</summary>
    public static T? GetValue<T>(string keyPath, string? valueName = null, T? defaultValue = default)
    {
        var raw = GetValue(keyPath, valueName, (object?)defaultValue);
        if (raw is T typed)
            return typed;

        try
        {
            return (T?)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
        }
        catch
        {
            return defaultValue;
        }
    }

    /// <summary>Writes a value to the registry, creating the key path if it does not exist.</summary>
    /// <param name="keyPath">Registry key path (e.g. "HKCU\Software\MyApp").</param>
    /// <param name="valueName">Value name, or <see langword="null"/> for the default value.</param>
    /// <param name="value">Value data to store.</param>
    /// <param name="kind">Optional value kind. When <see langword="null"/>, the kind is inferred from <paramref name="value"/>.</param>
    public static void SetValue(string keyPath, string? valueName, object value, RegistryValueKind? kind = null)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.CreateSubKey(subKey, writable: true);

        if (kind is not null)
            key.SetValue(valueName, value, kind.Value);
        else
            key.SetValue(valueName, value);
    }

    /// <summary>Deletes a named value from a registry key. Does nothing if the key or value does not exist.</summary>
    public static void DeleteValue(string keyPath, string valueName)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// <summary>Deletes a registry key and optionally all of its sub-keys.</summary>
    /// <param name="keyPath">Registry key path to delete.</param>
    /// <param name="recursive">When <see langword="true"/>, deletes all descendant sub-keys first.</param>
    public static void DeleteKey(string keyPath, bool recursive = false)
    {
        var (root, subKey) = ParseKeyPath(keyPath);

        if (recursive)
            root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        else
            root.DeleteSubKey(subKey, throwOnMissingSubKey: false);
    }

    /// <summary>Returns <see langword="true"/> if the registry key exists.</summary>
    public static bool KeyExists(string keyPath)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key is not null;
    }

    /// <summary>Returns <see langword="true"/> if the specified value exists within the registry key.</summary>
    public static bool ValueExists(string keyPath, string valueName)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: false);
        if (key is null)
            return false;

        return Array.Exists(key.GetValueNames(), n => string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Returns the names of all sub-keys directly under the specified key.</summary>
    public static string[] GetSubKeyNames(string keyPath)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }

    /// <summary>Returns the names of all values stored in the specified key.</summary>
    public static string[] GetValueNames(string keyPath)
    {
        var (root, subKey) = ParseKeyPath(keyPath);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetValueNames() ?? [];
    }

    // -------------------------------------------------------------------
    // Internal helpers
    // -------------------------------------------------------------------

    /// <summary>
    /// Parses a key path such as "HKCU\Software\MyApp" into a root <see cref="RegistryKey"/>
    /// and the remaining sub-key path.
    /// </summary>
    static (RegistryKey root, string subKey) ParseKeyPath(string keyPath)
    {
        var sep = keyPath.IndexOf('\\');
        if (sep < 0)
            throw new ArgumentException($"Invalid registry key path (missing backslash separator): '{keyPath}'", nameof(keyPath));

        var hive = keyPath[..sep].ToUpperInvariant();
        var subKeyPath = keyPath[(sep + 1)..];

        var root = hive switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
            "HKU" or "HKEY_USERS" => Registry.Users,
            "HKCC" or "HKEY_CURRENT_CONFIG" => Registry.CurrentConfig,
            _ => throw new ArgumentException($"Unknown registry hive prefix: '{hive}'", nameof(keyPath)),
        };

        return (root, subKeyPath);
    }
}
