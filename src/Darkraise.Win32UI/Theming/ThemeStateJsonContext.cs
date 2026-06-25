using System.Text.Json.Serialization;

namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Source-generated JSON metadata for <see cref="ThemeState"/>, so theme persistence works under
/// NativeAOT / trimming (where reflection-based serialization is disabled). Wired into the settings
/// store via <c>SettingsOptions.TypeInfoResolver</c> by the application bootstrap. Enums persist as
/// strings (<see cref="JsonSourceGenerationOptions.UseStringEnumConverter"/>) to match the store's
/// reflection path and keep the on-disk format identical across AOT and JIT builds.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(ThemeState))]
internal sealed partial class ThemeStateJsonContext : JsonSerializerContext;
