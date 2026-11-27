using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Imaging;

/// <summary>Whether an optional Microsoft Store image codec is installed, and where to get it.</summary>
/// <param name="FormatId">The format id, as the codec registry and its known-signature table name it.</param>
/// <param name="Installed">Whether Windows can decode the format now.</param>
/// <param name="StoreProductId">The Microsoft Store product id of the extension, or empty when there is none.</param>
/// <param name="Requirement">What to install, or why the format is unavailable; null when installed.</param>
public sealed record WindowsCodecStatus(string FormatId, bool Installed, string StoreProductId, string? Requirement);

/// <summary>Reports the Store-delivered Windows codecs for HEIF, AVIF and JPEG XL.</summary>
public static class WindowsCodecStore
{
    /// <summary>
    /// Asks Windows which of the Store codecs are installed. HEIC and AVIF share the HEIF container, which WIC gives no
    /// separate AVIF identity, so one HEIF probe answers both; the extension to install is what tells them apart.
    /// </summary>
    /// <returns>One row each for <c>heif</c>, <c>avif</c> and <c>jxl</c>.</returns>
    public static IReadOnlyList<WindowsCodecStatus> Query()
    {
        bool heif = HasHeifDecoder();
        return
        [
            new WindowsCodecStatus("heif", heif, "9NMZLZ57R3T7", heif ? null : "HEVC Video Extensions"),
            new WindowsCodecStatus("avif", heif, "9MVZQVXJBQ9V", heif ? null : "AV1 Video Extension"),
            new WindowsCodecStatus("jxl", false, "", "No in-box JPEG XL decoder"),
        ];
    }

    // CreateDecoder on a container GUID succeeds only when a decoder for it is registered
    // (WINCODEC_ERR_COMPONENTNOTFOUND otherwise): an install probe that needs no stream and no registry scraping.
    private static bool HasHeifDecoder()
    {
        try
        {
            using var factory = new WicFactory();
            IWICBitmapDecoder? decoder = null;
            try
            {
                return factory.Factory.CreateDecoder(Wic.ContainerFormatHeif, 0, out decoder) >= 0 && decoder is not null;
            }
            finally
            {
                if (decoder is not null)
                    ((ComObject)(object)decoder).FinalRelease();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return false;
        }
    }
}
