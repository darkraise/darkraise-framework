using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Darkraise.Testing.Generators.Model;

// A diagnostic as equatable data: a Location holds its syntax tree, which would defeat the pipeline's caching.
internal sealed record DiagnosticModel(
    string Id,
    string Path,
    TextSpan Span,
    LinePositionSpan Lines,
    EquatableArray<string> Arguments
)
{
    public static DiagnosticModel Create(DiagnosticDescriptor descriptor, Location? location, params string[] arguments)
    {
        if (location is null || !location.IsInSource)
            return new DiagnosticModel(descriptor.Id, "", default, default, new EquatableArray<string>(arguments));
        FileLinePositionSpan lines = location.GetLineSpan();
        return new DiagnosticModel(
            descriptor.Id,
            lines.Path,
            location.SourceSpan,
            lines.Span,
            new EquatableArray<string>(arguments)
        );
    }

    public Diagnostic ToDiagnostic()
    {
        DiagnosticDescriptor descriptor = Diagnostics.All.First(d => d.Id == Id);
        Location location = Path.Length == 0 ? Location.None : Location.Create(Path, Span, Lines);
        return Diagnostic.Create(descriptor, location, [.. Arguments]);
    }
}
