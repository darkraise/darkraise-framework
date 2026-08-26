namespace Darkraise.Text.Epub;

public sealed record EpubPatchValue<T>(bool IsSpecified, T? Value)
{
    public static EpubPatchValue<T> Unspecified() => new(false, default);

    public static EpubPatchValue<T> Replace(T? value) => new(true, value);
}

public sealed record EpubPackageMetadataPatch(
    EpubPatchValue<string> Title,
    EpubPatchValue<IReadOnlyList<string>> Creators,
    EpubPatchValue<IReadOnlyList<string>> Languages,
    EpubPatchValue<IReadOnlyList<string>> Subjects,
    EpubPatchValue<DateTimeOffset> ModifiedUtc
);

public sealed record EpubPackageEditResult(
    EpubPackageKind PackageKind,
    string OpfPath,
    EpubPackageMetadata Metadata
);
