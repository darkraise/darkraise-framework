using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The metadata module sits above the codec module beside Resampling and Color: it names nothing of the document
// model, and the modules below it name nothing of it.
public sealed class MetadataLayeringTests
{
    private const string Metadata = "Darkraise.Imaging.Metadata";

    private static readonly string[] DocumentModel =
    [
        "Darkraise.Imaging.Documents",
        "Darkraise.Imaging.Formats",
        "Darkraise.Imaging.History",
        "Darkraise.Imaging.Develop",
        "Darkraise.Imaging.Rendering",
    ];

    private static readonly string[] Below =
    [
        "Darkraise.Imaging.Codecs",
        "Darkraise.Imaging.Resampling",
        "Darkraise.Imaging.Color",
    ];

    private static readonly Type[] CoreTypes = typeof(ImagingException).Assembly.GetTypes();

    [Fact]
    public void Metadata_references_no_document_model()
    {
        Type[] module = [.. CoreTypes.Where(type => In(type.Namespace, Metadata))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (DocumentModel.Any(ns => In(referenced.Namespace, ns)))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }
        foreach (Type type in CoreTypes.Where(type => Below.Any(ns => In(type.Namespace, ns))))
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (In(referenced.Namespace, Metadata))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));
}
