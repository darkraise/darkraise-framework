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
        NullabilityInfoContext context = new();
        return property =>
        {
            // With NullabilityInfoContextSupport off, Create throws; the constructor does not.
            try
            {
                return context.Create(property).ReadState;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        };
    }
}
