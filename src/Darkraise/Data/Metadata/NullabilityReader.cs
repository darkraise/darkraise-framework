using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Data.Metadata;

/// <summary>Reads a property's nullable annotation.</summary>
/// <returns>The state, or null when the application has no nullability information.</returns>
[Experimental("DRDATA001")]
internal delegate NullabilityState? NullabilityReader(PropertyInfo property);

/// <summary>Creates nullability readers.</summary>
[Experimental("DRDATA001")]
internal static class NullabilityReaders
{
    /// <summary>A reader over one <see cref="NullabilityInfoContext"/>, which is not thread-safe.</summary>
    public static NullabilityReader Create()
    {
        // NullabilityInfoContextSupport=false sets this switch, which asks for the annotations to be trimmed: what Create
        // then reads may be missing. Any exception of Create propagates.
        if (AppContext.TryGetSwitch("System.Reflection.NullabilityInfoContext.IsSupported", out bool supported) && !supported)
            return static _ => null;
        NullabilityInfoContext context = new();
        return property => context.Create(property).ReadState;
    }
}
