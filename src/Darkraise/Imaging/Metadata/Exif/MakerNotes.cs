namespace Darkraise.Imaging.Metadata.Exif;

// Recognises a maker note's vendor from its header bytes and the camera's Make, and whether its offsets count from the
// note itself or from the TIFF header (spec §3, Decision 5). A note that is not known to be self-relative is treated
// as absolute, because keeping an absolute note's offset is safe and moving it is not.
internal static class MakerNotes
{
    public static (MakerNoteVendor Vendor, MakerNoteOffsetBase OffsetBase) Recognise(ReadOnlySpan<byte> note, string? make)
    {
        // Nikon type 3 embeds its own TIFF header after "Nikon\0\x02"; type 1 ("Nikon\0\x01") and type 2 (no header)
        // use the block's offsets.
        if (note.StartsWith("Nikon\0\u0002"u8))
        {
            return (MakerNoteVendor.Nikon, MakerNoteOffsetBase.Self);
        }

        if (note.StartsWith("FUJIFILM"u8))
        {
            return (MakerNoteVendor.Fujifilm, MakerNoteOffsetBase.Self);
        }

        // The new Olympus style ("OLYMPUS\0II" or "OLYMPUS\0MM") and OM System's header count from the note; the old
        // "OLYMP\0" style uses the block's offsets.
        if (note.StartsWith("OLYMPUS\0"u8) || note.StartsWith("OM SYSTEM\0"u8))
        {
            return (MakerNoteVendor.Olympus, MakerNoteOffsetBase.Self);
        }

        if (note.StartsWith("Apple iOS\0"u8))
        {
            return (MakerNoteVendor.Apple, MakerNoteOffsetBase.Self);
        }

        if (note.StartsWith("AOC\0"u8) || note.StartsWith("PENTAX \0"u8))
        {
            return (MakerNoteVendor.Pentax, MakerNoteOffsetBase.Self);
        }

        if (note.StartsWith("LEICA"u8))
        {
            return (MakerNoteVendor.Leica, MakerNoteOffsetBase.Self);
        }

        return (FromMake(note, make), MakerNoteOffsetBase.TiffHeader);
    }

    private static MakerNoteVendor FromMake(ReadOnlySpan<byte> note, string? make)
    {
        if (note.StartsWith("Nikon\0"u8))
        {
            return MakerNoteVendor.Nikon;
        }

        if (note.StartsWith("OLYMP\0"u8))
        {
            return MakerNoteVendor.Olympus;
        }

        if (note.StartsWith("SONY"u8))
        {
            return MakerNoteVendor.Sony;
        }

        if (note.StartsWith("Panasonic\0"u8))
        {
            return MakerNoteVendor.Panasonic;
        }

        if (note.StartsWith("SIGMA\0"u8) || note.StartsWith("FOVEON\0"u8))
        {
            return MakerNoteVendor.Sigma;
        }

        string m = make?.Trim() ?? "";
        return m switch
        {
            _ when Starts(m, "Canon") => MakerNoteVendor.Canon,
            _ when Starts(m, "NIKON") => MakerNoteVendor.Nikon,
            _ when Starts(m, "SONY") => MakerNoteVendor.Sony,
            _ when Starts(m, "FUJIFILM") => MakerNoteVendor.Fujifilm,
            _ when Starts(m, "OLYMPUS") || Starts(m, "OM Digital") => MakerNoteVendor.Olympus,
            _ when Starts(m, "Panasonic") => MakerNoteVendor.Panasonic,
            _ when Starts(m, "PENTAX") || Starts(m, "RICOH IMAGING") => MakerNoteVendor.Pentax,
            _ when Starts(m, "Apple") => MakerNoteVendor.Apple,
            _ when Starts(m, "SAMSUNG") => MakerNoteVendor.Samsung,
            _ when Starts(m, "LEICA") => MakerNoteVendor.Leica,
            _ when Starts(m, "SIGMA") => MakerNoteVendor.Sigma,
            _ when Starts(m, "DJI") => MakerNoteVendor.Dji,
            _ when Starts(m, "Google") => MakerNoteVendor.Google,
            _ => MakerNoteVendor.Unknown,
        };
    }

    private static bool Starts(string make, string vendor) => make.StartsWith(vendor, StringComparison.OrdinalIgnoreCase);
}
