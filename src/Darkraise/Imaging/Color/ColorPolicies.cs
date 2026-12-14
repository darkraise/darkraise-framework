namespace Darkraise.Imaging.Color;

/// <summary>What to do with a profile embedded in an opened file.</summary>
public enum ImportColorPolicy
{
    /// <summary>Keep the file's own profile as the document's working profile.</summary>
    PreserveEmbedded,

    /// <summary>Convert the document to the working profile, discarding the embedded one.</summary>
    ConvertToWorking,

    /// <summary>Ignore the embedded profile and assume the working profile without converting.</summary>
    DiscardEmbedded,
}

/// <summary>What opening a file does with its colour.</summary>
/// <param name="Working">The document's working profile.</param>
/// <param name="NeedsConversion">Whether the pixels are converted from the embedded profile to <paramref name="Working"/>.</param>
/// <param name="Warning">The warning to report, when the embedded profile was discarded; otherwise null.</param>
public readonly record struct ImportColorDecision(ColorProfileId Working, bool NeedsConversion, ImportWarning? Warning);

/// <summary>What an export does with a document's colour.</summary>
/// <param name="Target">The profile the exported pixels are in.</param>
/// <param name="NeedsConversion">Whether the pixels are converted from the document's profile to <paramref name="Target"/>.</param>
public readonly record struct ExportColorDecision(ColorProfileId Target, bool NeedsConversion);

/// <summary>Decides how opening and exporting treat a document's colour profile.</summary>
public static class ColorPolicies
{
    /// <summary>
    /// Plans the colour of an opened file. A file without a profile, or with the working default, takes the working
    /// default unconverted; otherwise <paramref name="policy"/> keeps the embedded profile, converts to the working
    /// default, or discards the embedded profile with a <see cref="ImportWarningKind.ProfileDiscarded"/> warning.
    /// </summary>
    /// <param name="embedded">The id of the file's embedded profile, or null when it has none.</param>
    /// <param name="workingDefault">The working profile a document takes by default.</param>
    /// <param name="policy">What to do with an embedded profile other than the default.</param>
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
            ImportColorPolicy.PreserveEmbedded => new ImportColorDecision(embeddedId, NeedsConversion: false, Warning: null),
            ImportColorPolicy.ConvertToWorking => new ImportColorDecision(workingDefault, NeedsConversion: true, Warning: null),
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

    /// <summary>
    /// Plans the colour of an export: under <see cref="ExportColorMode.ConvertToSRgb"/> the target is sRGB, converted
    /// unless the document is already sRGB; otherwise the document's profile, unconverted.
    /// </summary>
    /// <param name="documentProfile">The id of the document's working profile.</param>
    /// <param name="mode">The export's colour mode.</param>
    public static ExportColorDecision PlanExport(ColorProfileId documentProfile, ExportColorMode mode) =>
        mode switch
        {
            ExportColorMode.ConvertToSRgb => new ExportColorDecision(
                ColorProfileId.SRgb,
                NeedsConversion: documentProfile != ColorProfileId.SRgb
            ),
            _ => new ExportColorDecision(documentProfile, NeedsConversion: false),
        };
}
