namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// profile_tier_level(), 7.3.3. The decoder decides by tool, not by profile (D2), so only the general profile and level
// are kept.
internal sealed class HevcProfileTierLevel
{
    private const int MaxSubLayers = 8;

    private HevcProfileTierLevel(int generalProfileIdc, int generalLevelIdc)
    {
        GeneralProfileIdc = generalProfileIdc;
        GeneralLevelIdc = generalLevelIdc;
    }

    internal int GeneralProfileIdc { get; }

    // Main, Main 10 and Main Still Picture.
    internal bool IsOfVersion1 => GeneralProfileIdc is >= 1 and <= 3;

    internal int GeneralLevelIdc { get; }

    internal static HevcProfileTierLevel Read(ref HevcBitReader reader, bool profilePresent, int maxSubLayersMinus1)
    {
        int profileIdc = profilePresent ? ReadProfile(ref reader, "general_") : 0;
        int levelIdc = (int)reader.U(8, "general_level_idc");
        Span<bool> subProfile = stackalloc bool[MaxSubLayers];
        Span<bool> subLevel = stackalloc bool[MaxSubLayers];
        for (int i = 0; i < maxSubLayersMinus1; i++)
        {
            subProfile[i] = reader.Flag("sub_layer_profile_present_flag[i]");
            subLevel[i] = reader.Flag("sub_layer_level_present_flag[i]");
        }

        if (maxSubLayersMinus1 > 0)
        {
            for (int i = maxSubLayersMinus1; i < MaxSubLayers; i++)
                reader.U(2, "reserved_zero_2bits");
        }

        for (int i = 0; i < maxSubLayersMinus1; i++)
        {
            if (subProfile[i])
                ReadProfile(ref reader, "sub_layer_");
            if (subLevel[i])
                reader.U(8, "sub_layer_level_idc[i]");
        }

        return new HevcProfileTierLevel(profileIdc, levelIdc);
    }

    // The 43 constraint and reserved bits after frame_only_constraint_flag and the bit after them carry nothing a
    // decoder uses; they are read in the groups the reference decoder's trace names them by, so a trace compares
    // element by element.
    private static int ReadProfile(ref HevcBitReader reader, string prefix)
    {
        reader.U(2, prefix + "profile_space");
        reader.Flag(prefix + "tier_flag");
        int profileIdc = (int)reader.U(5, prefix + "profile_idc");
        uint compatibility = 0;
        for (int j = 0; j < 32; j++)
        {
            if (reader.Flag(prefix + "profile_compatibility_flag[][j]"))
                compatibility |= 1u << j;
        }

        bool Is(int idc) => profileIdc == idc || (compatibility & (1u << idc)) != 0;

        reader.Flag(prefix + "progressive_source_flag");
        reader.Flag(prefix + "interlaced_source_flag");
        reader.Flag(prefix + "non_packed_constraint_flag");
        reader.Flag(prefix + "frame_only_constraint_flag");
        if (Is(4) || Is(5))
        {
            reader.Flag(prefix + "max_12bit_constraint_flag");
            reader.Flag(prefix + "max_10bit_constraint_flag");
            reader.Flag(prefix + "max_8bit_constraint_flag");
            reader.Flag(prefix + "max_422chroma_constraint_flag");
            reader.Flag(prefix + "max_420chroma_constraint_flag");
            reader.Flag(prefix + "max_monochrome_constraint_flag");
            reader.Flag(prefix + "intra_constraint_flag");
            reader.Flag(prefix + "one_picture_only_constraint_flag");
            reader.Flag(prefix + "lower_bit_rate_constraint_flag");
            reader.U(16, prefix + "reserved_zero_34bits[0..15]");
            reader.U(16, prefix + "reserved_zero_34bits[16..31]");
            reader.U(2, prefix + "reserved_zero_34bits[32..33]");
        }
        else if (Is(2))
        {
            reader.U(7, prefix + "reserved_zero_7bits");
            reader.Flag(prefix + "one_picture_only_constraint_flag");
            reader.U(16, prefix + "reserved_zero_35bits[0..15]");
            reader.U(16, prefix + "reserved_zero_35bits[16..31]");
            reader.U(3, prefix + "reserved_zero_35bits[32..34]");
        }
        else
        {
            reader.U(16, prefix + "reserved_zero_43bits[0..15]");
            reader.U(16, prefix + "reserved_zero_43bits[16..31]");
            reader.U(11, prefix + "reserved_zero_43bits[32..42]");
        }

        reader.Flag(
            prefix + (profileIdc is >= 1 and <= 5 || (compatibility & 0b111110) != 0 ? "inbld_flag" : "reserved_zero_bit")
        );
        return profileIdc;
    }
}
