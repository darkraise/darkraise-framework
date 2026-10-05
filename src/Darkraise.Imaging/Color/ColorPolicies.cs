namespace Darkraise.Imaging.Color;

/// What to do with a profile embedded in an opened file.
public enum ImportColorPolicy
{
    /// Keep the file's own profile as the document's working profile.
    PreserveEmbedded,

    /// Convert the document to the working profile, discarding the embedded one.
    ConvertToWorking,

    /// Ignore the embedded profile and assume the working profile without converting.
    DiscardEmbedded,
}

public readonly record struct ImportColorDecision(
    ColorProfileId Working,
    bool NeedsConversion,
    ImportWarning? Warning
);

public readonly record struct ExportColorDecision(ColorProfileId Target, bool NeedsConversion);

public static class ColorPolicies
{
    public static ImportColorDecision PlanImport(
        ColorProfileId? embedded,
        ColorProfileId workingDefault,
        ImportColorPolicy policy
    )
    {
        if (embedded is not { } embeddedId)
        {
            return new ImportColorDecision(workingDefault, NeedsConversion: false, Warning: null);
        }

        if (embeddedId == workingDefault)
        {
            return new ImportColorDecision(workingDefault, NeedsConversion: false, Warning: null);
        }

        return policy switch
        {
            ImportColorPolicy.PreserveEmbedded => new ImportColorDecision(
                embeddedId,
                NeedsConversion: false,
                Warning: null
            ),
            ImportColorPolicy.ConvertToWorking => new ImportColorDecision(
                workingDefault,
                NeedsConversion: true,
                Warning: null
            ),
            _ => new ImportColorDecision(
                workingDefault,
                NeedsConversion: false,
                Warning: new ImportWarning(
                    ImportWarningKind.ProfileDiscarded,
                    $"The embedded profile '{embeddedId.Name}' was discarded; pixels are now "
                        + $"interpreted as '{workingDefault.Name}'."
                )
            ),
        };
    }

    public static ExportColorDecision PlanExport(
        ColorProfileId documentProfile,
        ExportColorMode mode
    ) =>
        mode switch
        {
            ExportColorMode.ConvertToSRgb => new ExportColorDecision(
                ColorProfileId.SRgb,
                NeedsConversion: documentProfile != ColorProfileId.SRgb
            ),
            _ => new ExportColorDecision(documentProfile, NeedsConversion: false),
        };
}
