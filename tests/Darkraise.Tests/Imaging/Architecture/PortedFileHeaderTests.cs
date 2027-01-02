using System.Xml.Linq;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// Every file ported from libjpeg-turbo or RFC 6386 opens with its Origin header, and the notices carry both licences;
// every other file that opens with an Origin header has the same five-line form and a project link in the notices,
// except data ports under src/Darkraise/Data/, which need only its first three lines and may not open with the
// one-line "// Ported from" form.
public sealed class PortedFileHeaderTests
{
    private const string LibjpegTurboTag = "3.1.4.1";

    private const string LibjpegTurbo = "https://github.com/libjpeg-turbo/libjpeg-turbo/blob/" + LibjpegTurboTag + "/src/";

    private const string Rfc6386 = "https://www.rfc-editor.org/rfc/rfc6386";

    private const string Apngdis = "https://downloads.sourceforge.net/project/apngdis/2.9/apngdis-2.9-src.zip";

    private const string LibWebPTag = "v1.6.0";

    private const string LibWebP = "https://github.com/webmproject/libwebp/blob/" + LibWebPTag + "/src/";

    private const string OptimizedRoutinesTag = "v26.07";

    private const string OptimizedRoutines =
        "https://github.com/ARM-software/optimized-routines/blob/" + OptimizedRoutinesTag + "/math/";

    private const string FreeType = "https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/";

    private const string TinySkiaPath = "https://github.com/linebender/tiny-skia/blob/v0.12.0/path/src/";

    private const string Resvg = "https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/";

    private const string Usvg = "https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/";

    private const string SvgTypes = "https://github.com/linebender/svgtypes/blob/v0.15.3/src/";

    private const string SimpleCss = "https://github.com/linebender/simplecss/blob/v0.2.2/src/";

    private const string WuQuantizer =
        "https://github.com/erich666/GraphicsGems/blob/aed3c42de96bb34c6ed5d517040a86c93ff9e5f1/gemsii/quantizer.c";

    private const string QoiCommit = "ffb2d2cb74a1de60819b21b939f7209aa53e91c1";

    private const string Qoi = "https://github.com/phoboslab/qoi/blob/" + QoiCommit + "/qoi.h";

    private const string LittleCms = "https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/";

    private const string TtfParser = "https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/";

    private const string FontTools = "https://github.com/fonttools/fonttools/blob/4.69.1/Lib/fontTools/";

    private const string HarfBuzz = "https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/";

    private const string Woff2 = "https://github.com/google/woff2/blob/v1.0.3/src/";

    private const string LibAvif = "https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/";
    private const string Kvazaar = "https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/";

    private const string LibAom = "https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 ";

    private const string Hm = "https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/";

    private const string Libjxl = "https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/";

    private const string Libtiff = "https://download.osgeo.org/libtiff/tiff-4.7.1.tar.gz";
    private const string OpenJpeg = "https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/";

    private const string PdfiumCommit = "5f9b5daac01fad24c0d6604d120922ce10a7b910";

    private const string PdfiumParser = "https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/parser/";

    private const string Pdfium = "https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/";

    private const string Dcraw = "https://dechifro.org/dcraw/dcraw.c";

    private const string GprCommit = "commit 446c736a38fb14f51343605c0780d347dc602f89";

    private const string Gpr = "https://github.com/gopro/gpr";

    private const string X3fCommit = "commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3";

    private const string X3f = "https://github.com/Kalpanika/x3f";

    internal static readonly (string Path, string Origin, string Version)[] Ported =
    [
        ("IO/Compression/QmDecoder.cs", LibjpegTurbo + "jdarith.c", LibjpegTurboTag),
        ("IO/Compression/CcittFaxTables.cs", Libtiff + " (tools/mkg3states.c", "libtiff 4.7.1"),
        ("IO/Compression/CcittFaxDecoder.cs", Libtiff + " (libtiff/tif_fax3.c", "libtiff 4.7.1"),
        ("Imaging/Codecs/Tiff/TiffYCbCr.cs", Libtiff + " (libtiff/tif_color.c", "libtiff 4.7.1"),
        ("Pdf/Objects/CrossReferenceReader.cs", PdfiumParser + "cpdf_parser.cpp", PdfiumCommit),
        ("Pdf/Objects/PdfReader.cs", PdfiumParser + "cpdf_syntax_parser.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2Bitmap.cs", Pdfium + "jbig2_image.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2BitReader.cs", Pdfium + "jbig2_bit_stream.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2ArithmeticDecoder.cs", Pdfium + "jbig2_arith_decoder.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2IntegerDecoder.cs", Pdfium + "jbig2_arith_int_decoder.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2HuffmanTable.cs", Pdfium + "jbig2_huffman_table.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2HuffmanStandardTables.cs", Pdfium + "jbig2_huffman_table.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2GenericDecoder.cs", Pdfium + "jbig2_grd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2RefinementDecoder.cs", Pdfium + "jbig2_grrd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2SymbolCoder.cs", Pdfium + "jbig2_sdd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2SymbolDecoder.cs", Pdfium + "jbig2_sdd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2TextDecoder.cs", Pdfium + "jbig2_trd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jbig2/Jbig2HalftoneDecoder.cs", Pdfium + "jbig2_pdd_proc.cpp", PdfiumCommit),
        ("Imaging/Codecs/Jpeg2000/BlockDecoder.cs", OpenJpeg + "t1.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/BlockEncoder.cs", OpenJpeg + "t1.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/BlockTables.cs", OpenJpeg + "t1_luts.h", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamCoding.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamMarkers.cs", OpenJpeg + "j2k.h", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamPackedHeaders.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamReader.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamSegments.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/CodestreamWriter.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/ComponentTransform.cs", OpenJpeg + "mct.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/HighThroughputBits.cs", OpenJpeg + "ht_dec.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/HighThroughputBlockDecoder.cs", OpenJpeg + "ht_dec.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/HighThroughputEventDecoder.cs", OpenJpeg + "ht_dec.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/HighThroughputRefinement.cs", OpenJpeg + "ht_dec.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/HighThroughputTables.cs", OpenJpeg + "t1_ht_luts.h", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/Jp2Boxes.cs", OpenJpeg + "jp2.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/Jpeg2000Decoder.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/Jpeg2000Encoder.cs", OpenJpeg + "j2k.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/MqDecoder.cs", OpenJpeg + "mqc_inl.h", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/MqEncoder.cs", OpenJpeg + "mqc.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/PacketReader.cs", OpenJpeg + "t2.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/PacketSequence.cs", OpenJpeg + "pi.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/PacketWriter.cs", OpenJpeg + "t2.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/PrecinctTrees.cs", OpenJpeg + "tgt.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/RateAllocator.cs", OpenJpeg + "tcd.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/SampleChannels.cs", OpenJpeg + "jp2.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/SampleMapping.cs", OpenJpeg + "jp2.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/TagTree.cs", OpenJpeg + "tgt.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/TileDecoder.cs", OpenJpeg + "tcd.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/TileEncoder.cs", OpenJpeg + "tcd.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/TileLayout.cs", OpenJpeg + "tcd.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/Wavelet.cs", OpenJpeg + "dwt.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/WaveletFilters.cs", OpenJpeg + "dwt.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Jpeg2000/WaveletKernels.cs", OpenJpeg + "dwt.c", "OpenJPEG 2.5.4"),
        ("Imaging/Codecs/Dct/JpegIdct.cs", LibjpegTurbo + "jidctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegIdct.Reduced.cs", LibjpegTurbo + "jidctred.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegIdct.Vector.cs", LibjpegTurbo + "jidctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegFdct.cs", LibjpegTurbo + "jfdctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegFdct.Vector.cs", LibjpegTurbo + "jfdctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegDctLanes.cs", LibjpegTurbo + "jfdctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegQuantizer.cs", LibjpegTurbo + "jcdctmgr.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegColor.cs", LibjpegTurbo + "jdcolor.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegColor.Vector.cs", LibjpegTurbo + "jdcolor.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegResample.cs", LibjpegTurbo + "jdsample.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegResample.Vector.cs", LibjpegTurbo + "jdsample.c", LibjpegTurboTag),
        ("Imaging/Codecs/JpegXl/Bitstream/JxlEntropyDecoder.cs", Libjxl + "dec_ans.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Bitstream/JxlHeader.cs", Libjxl + "headers.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Bitstream/JxlIccPredictor.cs", Libjxl + "icc_codec.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlColorEncoding.cs", Libjxl + "cms/color_encoding_cms.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlIccProfiles.cs", Libjxl + "cms/jxl_cms_internal.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlMatrix.cs", Libjxl + "base/matrix_ops.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlOpsinParams.cs", Libjxl + "cms/opsin_params.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlToneMapping.cs", Libjxl + "cms/tone_mapping.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Color/JxlTransferFunctions.cs", Libjxl + "cms/transfer_functions.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Bitstream/JxlImageMetadata.cs", Libjxl + "image_metadata.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Bitstream/JxlPermutation.cs", Libjxl + "coeff_order.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlFrameDimensions.cs", Libjxl + "frame_dimensions.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlFrameHeader.cs", Libjxl + "frame_header.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlFrameScan.cs", Libjxl + "decode.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlLoopFilter.cs", Libjxl + "loop_filter.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlToc.cs", Libjxl + "toc.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlFrameDecoder.cs", Libjxl + "dec_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlMaTree.cs", Libjxl + "modular/encoding/dec_ma.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlModularDecoder.cs", Libjxl + "modular/encoding/encoding.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlModularFrame.cs", Libjxl + "dec_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlModularImage.cs", Libjxl + "modular/modular_image.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlPalette.cs", Libjxl + "modular/transform/palette.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlRct.cs", Libjxl + "modular/transform/rct.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlSqueeze.cs", Libjxl + "modular/transform/squeeze.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlTransform.cs", Libjxl + "modular/transform/transform.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Modular/JxlWeightedPredictor.cs", Libjxl + "modular/encoding/context_predict.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlImageOutput.cs", Libjxl + "render_pipeline/stage_write.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlAcStrategy.cs", Libjxl + "ac_strategy.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlBlockContextMap.cs", Libjxl + "ac_context.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlCoeffOrder.cs", Libjxl + "coeff_order.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlDct.cs", Libjxl + "dct-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlDctScales.cs", Libjxl + "dct_scales.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlXybStage.cs", Libjxl + "render_pipeline/stage_xyb.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlFromLinearStage.cs", Libjxl + "render_pipeline/stage_from_linear.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlOutputEncoding.cs", Libjxl + "dec_xyb.cc", "libjxl 0.11.2"),
        (
            "Imaging/Codecs/JpegXl/Render/JxlChromaUpsamplingStage.cs",
            Libjxl + "render_pipeline/stage_chroma_upsampling.cc",
            "libjxl 0.11.2"
        ),
        ("Imaging/Codecs/JpegXl/VarDct/JxlColorCorrelation.cs", Libjxl + "chroma_from_luma.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlDcDequant.cs", Libjxl + "compressed_dc.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlFastMath.cs", Libjxl + "base/fast_math-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlQuantizer.cs", Libjxl + "quantizer.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlQuantWeights.cs", Libjxl + "quant_weights.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlTransforms.cs", Libjxl + "dec_transforms-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlVarDctFrame.cs", Libjxl + "dec_cache.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlGroupDecoder.cs", Libjxl + "dec_group.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/VarDct/JxlEpfSigma.cs", Libjxl + "epf.cc", "libjxl 0.11.2"),
        (
            "Imaging/Codecs/JpegXl/Render/JxlStageBorders.cs",
            Libjxl + "render_pipeline/simple_render_pipeline.cc",
            "libjxl 0.11.2"
        ),
        ("Imaging/Codecs/JpegXl/Render/JxlGaborishStage.cs", Libjxl + "render_pipeline/stage_gaborish.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlEpfStage.cs", Libjxl + "render_pipeline/stage_epf.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlYCbCrStage.cs", Libjxl + "render_pipeline/stage_ycbcr.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlUpsamplingStage.cs", Libjxl + "render_pipeline/stage_upsampling.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlNoise.cs", Libjxl + "dec_noise.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlNoiseStage.cs", Libjxl + "render_pipeline/stage_noise.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlBlending.cs", Libjxl + "blending.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlPatches.cs", Libjxl + "dec_patch_dictionary.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Frames/JxlSplines.cs", Libjxl + "splines.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlBlendingStage.cs", Libjxl + "render_pipeline/stage_blending.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Render/JxlSpotStage.cs", Libjxl + "render_pipeline/stage_spot.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Jpeg/JxlJpegData.cs", Libjxl + "jpeg/jpeg_data.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Jpeg/JxlJpegDataReader.cs", Libjxl + "jpeg/dec_jpeg_data.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Jpeg/JxlJpegWriter.cs", Libjxl + "jpeg/dec_jpeg_data_writer.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Jpeg/JxlJpegFrame.cs", Libjxl + "dec_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Jpeg/JxlJpegMetadata.cs", Libjxl + "decode_to_jpeg.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlAnsEncoder.cs", Libjxl + "enc_ans.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlBitWriter.cs", Libjxl + "enc_bit_writer.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlContextMapEncoder.cs", Libjxl + "enc_context_map.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlEntropyEncoder.cs", Libjxl + "enc_ans.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlFieldWriter.cs", Libjxl + "enc_fields.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlHeaderFields.cs", Libjxl + "enc_fields.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlHistogramClustering.cs", Libjxl + "enc_cluster.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlHistogramParameters.cs", Libjxl + "enc_ans_params.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlIccWriter.cs", Libjxl + "enc_icc_codec.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlLz77.cs", Libjxl + "enc_ans.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlPrefixEncoder.cs", Libjxl + "enc_huffman.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegDataFields.cs", Libjxl + "jpeg/jpeg_data.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegFrame.cs", Libjxl + "enc_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegParser.cs", Libjxl + "jpeg/enc_jpeg_data_reader.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegRecompressor.cs", Libjxl + "jpeg/enc_jpeg_data.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegScanReader.cs", Libjxl + "jpeg/enc_jpeg_data_reader.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Jpeg/JxlJpegSegments.cs", Libjxl + "jpeg/enc_jpeg_data.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/JxlEncoderParameters.cs", Libjxl + "enc_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/JxlFileWriter.cs", Libjxl + "encode.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/JxlFrameEncoder.cs", Libjxl + "enc_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/JxlLossyPipeline.cs", Libjxl + "enc_heuristics.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlEncodeImage.cs", Libjxl + "modular/modular_image.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlFixedTrees.cs", Libjxl + "modular/encoding/enc_encoding.cc", "libjxl 0.11.2"),
        (
            "Imaging/Codecs/JpegXl/Encoding/Modular/JxlForwardPalette.cs",
            Libjxl + "modular/transform/enc_palette.cc",
            "libjxl 0.11.2"
        ),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlForwardRct.cs", Libjxl + "modular/transform/enc_rct.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlModularCost.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlModularTransforms.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlModularWriter.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        (
            "Imaging/Codecs/JpegXl/Encoding/Modular/JxlNeighbours.cs",
            Libjxl + "modular/encoding/context_predict.h",
            "libjxl 0.11.2"
        ),
        (
            "Imaging/Codecs/JpegXl/Encoding/Modular/JxlSampleTokenizer.cs",
            Libjxl + "modular/encoding/enc_encoding.cc",
            "libjxl 0.11.2"
        ),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlTreeBuilder.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlTreeLearner.cs", Libjxl + "modular/encoding/enc_ma.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/Modular/JxlTreeSamples.cs", Libjxl + "modular/encoding/enc_ma.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlAcQuantizer.cs", Libjxl + "enc_group.cc", "libjxl 0.11.2"),
        (
            "Imaging/Codecs/JpegXl/Encoding/VarDct/JxlAdaptiveQuantization.cs",
            Libjxl + "enc_adaptive_quantization.cc",
            "libjxl 0.11.2"
        ),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlBlockContextSearch.cs", Libjxl + "enc_heuristics.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlCoefficientOrders.cs", Libjxl + "enc_coeff_order.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlCoefficientTokens.cs", Libjxl + "enc_entropy_coder.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlCorrelationSearch.cs", Libjxl + "enc_chroma_from_luma.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlDcQuantizer.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlDcStreams.cs", Libjxl + "enc_modular.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlForwardDct.cs", Libjxl + "dct-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlForwardTransforms.cs", Libjxl + "enc_transforms-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlFrameQuantizer.cs", Libjxl + "enc_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlInputProfile.cs", Libjxl + "cms/jxl_cms.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlInverseGaborish.cs", Libjxl + "enc_gaborish.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlInverseTransforms.cs", Libjxl + "dec_transforms-inl.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlQuantMasking.cs", Libjxl + "enc_adaptive_quantization.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlQuantTableStreams.cs", Libjxl + "enc_quant_weights.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlSharpnessSearch.cs", Libjxl + "enc_heuristics.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlStrategySearch.cs", Libjxl + "enc_ac_strategy.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlSymmetricFilter.cs", Libjxl + "convolve_symmetric5.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlTileSearch.cs", Libjxl + "enc_ac_strategy.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlVarDctState.cs", Libjxl + "ac_context.h", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlVarDctWriter.cs", Libjxl + "enc_frame.cc", "libjxl 0.11.2"),
        ("Imaging/Codecs/JpegXl/Encoding/VarDct/JxlXybConverter.cs", Libjxl + "enc_xyb.cc", "libjxl 0.11.2"),
        ("Graphics/Rasterization/CoverageRasterizer.cs", FreeType + "smooth/ftgrays.c", "FreeType 2.15.0"),
        ("Graphics/Rasterization/EdgeList.cs", FreeType + "smooth/ftgrays.c", "FreeType 2.15.0"),
        ("Graphics/Stroking/Curves.cs", TinySkiaPath + "path_geometry.rs", "tiny-skia-path 0.12.0"),
        ("Graphics/Stroking/Dasher.cs", TinySkiaPath + "dash.rs", "tiny-skia-path 0.12.0"),
        ("Graphics/Stroking/Stroker.cs", TinySkiaPath + "stroker.rs", "tiny-skia-path 0.12.0"),
        ("Graphics/Svg/Document/SvgFontShorthand.cs", SvgTypes + "font.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Document/SvgNames.cs", Usvg + "parser/svgtree/names.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Document/SvgStyleSheet.cs", SimpleCss + "lib.rs", "simplecss 0.2.2"),
        ("Graphics/Svg/Document/SvgTextTrimmer.cs", Usvg + "parser/svgtree/text.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Document/SvgTreeBuilder.cs", Usvg + "parser/svgtree/parse.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Filters/FilterBlur.cs", Resvg + "filter/iir_blur.rs", "resvg 0.45.1"),
        ("Graphics/Svg/Filters/FilterKernels.cs", Resvg + "filter/lighting.rs", "resvg 0.45.1"),
        ("Graphics/Svg/Filters/FilterNoise.cs", Resvg + "filter/turbulence.rs", "resvg 0.45.1"),
        ("Graphics/Svg/Filters/FilterRunner.cs", Resvg + "filter/mod.rs", "resvg 0.45.1"),
        ("Graphics/Svg/Rendering/SvgRenderer.cs", Resvg + "render.rs", "resvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Clips.cs", Usvg + "parser/clippath.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.FilterSteps.cs", Usvg + "parser/filter.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Filters.cs", Usvg + "parser/filter.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Images.cs", Usvg + "parser/image.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Markers.cs", Usvg + "parser/marker.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Paints.cs", Usvg + "parser/paint_server.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Shapes.cs", Usvg + "parser/shapes.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Text.cs", Usvg + "parser/text.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Units.cs", Usvg + "parser/units.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.Use.cs", Usvg + "parser/use_node.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Scene/SvgConverter.cs", Usvg + "parser/converter.rs", "usvg 0.45.1"),
        ("Graphics/Svg/Syntax/SvgColors.cs", SvgTypes + "color.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Syntax/SvgPaintValue.cs", SvgTypes + "paint.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Syntax/SvgPathData.cs", SvgTypes + "path.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Syntax/SvgReader.cs", SvgTypes + "stream.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Syntax/SvgTransforms.cs", SvgTypes + "transform.rs", "svgtypes 0.15.3"),
        ("Graphics/Svg/Text/SvgTextLayout.cs", Usvg + "text/layout.rs", "usvg 0.45.1"),
        ("IO/Compression/BoolDecoder.cs", Rfc6386, "RFC 6386 (November 2011)"),
        ("IO/Compression/BoolEncoder.cs", Rfc6386, "RFC 6386 (November 2011)"),
        ("IO/Compression/BoolEncoder.LibWebP.cs", LibWebP + "utils/bit_writer_utils.c", "libwebp 1.6.0"),
        ("IO/Compression/HuffmanCodeBuilder.LibWebP.cs", LibWebP + "utils/huffman_encode_utils.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/Png/ApngCompositor.cs", Apngdis, "2.9"),
        ("Imaging/Codecs/Gif/GifWuQuantizer.cs", WuQuantizer, "Wu's quantizer v. 2 (Graphics Gems II, 1991)"),
        ("Imaging/Codecs/Qoi/QoiCodec.cs", Qoi, QoiCommit),
        ("Imaging/Codecs/WebP/Vp8LDecoder.cs", LibWebP + "dec/vp8l_dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LBitWriter.cs", LibWebP + "utils/bit_writer_utils.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LEncoder.cs", LibWebP + "enc/vp8l_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LBackwardRefs.cs", LibWebP + "enc/backward_references_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LHistogram.cs", LibWebP + "enc/histogram_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPSimpleWriter.cs", LibWebP + "enc/vp8l_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LPredictorEncoder.cs", LibWebP + "enc/predictor_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LPredictorEncoder.Vector.cs", LibWebP + "enc/predictor_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LPalette.cs", LibWebP + "utils/palette.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPPicture.cs", LibWebP + "enc/picture_csp_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncContext.cs", LibWebP + "enc/webp_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncIterator.cs", LibWebP + "enc/iterator_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncAnalysis.cs", LibWebP + "enc/analysis_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncQuant.cs", LibWebP + "enc/quant_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncDsp.cs", LibWebP + "dsp/enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncDsp.Vector.cs", LibWebP + "dsp/enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncDsp.Pairs.cs", LibWebP + "dsp/enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncFrame.cs", LibWebP + "enc/frame_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncTokens.cs", LibWebP + "enc/token_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8EncFilter.cs", LibWebP + "enc/filter_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Encoder.cs", LibWebP + "enc/syntax_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPAlphaEncoder.cs", LibWebP + "enc/alpha_enc.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPMuxWriter.cs", LibWebP + "mux/muxedit.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPAnimEncoder.cs", LibWebP + "mux/anim_encode.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LTransforms.cs", LibWebP + "dsp/lossless.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8LTransforms.Vector.cs", LibWebP + "dsp/lossless.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Decoder.cs", LibWebP + "dec/vp8_dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Tables.cs", LibWebP + "dec/tree_dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Dsp.cs", LibWebP + "dsp/dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Dsp.Vector.cs", LibWebP + "dsp/dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Frame.cs", LibWebP + "dec/frame_dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Upsampler.cs", LibWebP + "dsp/upsampling.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/Vp8Upsampler.Vector.cs", LibWebP + "dsp/upsampling.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/Avif/Av1/Bitstream/BitReader.cs", LibAom + "aom_dsp/bitreader_buffer.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Bitstream/ObuReader.cs", LibAom + "av1/common/obu_util.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Bitstream/SequenceHeaderReader.cs", LibAom + "av1/decoder/obu.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Bitstream/FrameHeader.cs", LibAom + "av1/decoder/decodeframe.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Bitstream/FrameHeaderReader.cs", LibAom + "av1/decoder/decodeframe.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Entropy/RangeDecoder.cs", LibAom + "aom_dsp/entdec.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/TileDecoder.cs", LibAom + "av1/decoder/decodeframe.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/ModeInfoReader.cs", LibAom + "av1/decoder/decodemv.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/CoefficientReader.cs", LibAom + "av1/decoder/decodetxb.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/Dequantizer.cs", LibAom + "av1/decoder/decodetxb.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/Dequantizer.Matrices.cs", LibAom + "av1/common/quant_common.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/Av1Decoder.cs", LibAom + "av1/av1_dx_iface.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Filters/FilmGrain.cs", LibAom + "av1/decoder/grain_synthesis.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Simd/FilmGrainSimd.cs", LibAom + "av1/decoder/grain_synthesis.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/IntraBlockCopy.cs", LibAom + "av1/common/reconinter_template.inc", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Decoding/ModeInfoReader.Intrabc.cs", LibAom + "av1/decoder/decodemv.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Filters/LoopRestoration.cs", LibAom + "av1/common/restoration.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Filters/SuperResolution.cs", LibAom + "av1/common/resize.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Avif/Av1/Simd/RestorationSimd.cs", LibAom + "av1/common/restoration.c", "libaom 3.14.1"),
        ("Imaging/Codecs/Heic/Hevc/Transform/HevcInverseTransform.cs", Hm + "TLibCommon/TComTrQuant.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Transform/HevcDequantizer.cs", Hm + "TLibCommon/TComTrQuant.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Transform/HevcScalingFactors.cs", Hm + "TLibCommon/TComTrQuant.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Intra/HevcIntraReferences.cs", Hm + "TLibCommon/TComPattern.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Intra/HevcIntraPredictor.cs", Hm + "TLibCommon/TComPrediction.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Entropy/HevcCabacDecoder.cs", Hm + "TLibDecoder/TDecBinCoderCABAC.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Entropy/HevcContexts.cs", Hm + "TLibCommon/ContextTables.h", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Entropy/HevcBinarization.cs", Hm + "TLibDecoder/TDecSbac.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Syntax/HevcResidualCoding.cs", Hm + "TLibDecoder/TDecSbac.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Syntax/HevcSao.cs", Hm + "TLibDecoder/TDecSbac.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Syntax/HevcPictureDecoder.cs", Hm + "TLibDecoder/TDecCu.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Filters/HevcDeblocking.cs", Hm + "TLibCommon/TComLoopFilter.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Filters/HevcSaoFilter.cs", Hm + "TLibCommon/TComSampleAdaptiveOffset.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Simd/HevcTransformSimd.cs", Hm + "TLibCommon/TComTrQuant.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Simd/HevcIntraSimd.cs", Hm + "TLibCommon/TComPrediction.cpp", "HM-18.0"),
        ("Imaging/Codecs/Heic/Hevc/Simd/HevcSaoSimd.cs", Hm + "TLibCommon/TComSampleAdaptiveOffset.cpp", "HM-18.0"),
        ("Imaging/Codecs/Avif/Av1/Decoding/Av1ItemDecoder.cs", LibAvif + "codec_aom.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Avif/AvifImage.cs", LibAvif + "read.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Avif/Container/AvifReader.cs", LibAvif + "read.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Avif/Container/AvifTrackReader.cs", LibAvif + "read.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/YuvToRgb.cs", LibAvif + "reformat.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/YuvToRgb.Vector.cs", LibAvif + "reformat.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/HeifImageReader.cs", LibAvif + "read.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/HeifImageComposer.cs", LibAvif + "read.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/HeifTransformReader.cs", LibAvif + "avif.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/Writing/HeifBoxWriter.cs", LibAvif + "stream.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/Writing/HeifStill.cs", LibAvif + "write.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/Writing/HeifStillWriter.cs", LibAvif + "write.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heif/Writing/RgbToYuv.cs", LibAvif + "reformat.c", "libavif 1.4.2"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcBitCounter.cs", Kvazaar + "rdo.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcBitWriter.cs", Kvazaar + "bitstream.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcCabacWriter.cs", Kvazaar + "cabac.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcCtuSearch.Units.cs", Kvazaar + "search_intra.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcCtuSearch.cs", Kvazaar + "search.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcCtuSearchModes.cs", Kvazaar + "search_intra.c", "Kvazaar 2.3.1"),
        (
            "Imaging/Codecs/Heic/Hevc/Encoding/HevcDistortion.cs",
            Kvazaar + "strategies/generic/picture-generic.c",
            "Kvazaar 2.3.1"
        ),
        (
            "Imaging/Codecs/Heic/Hevc/Encoding/HevcEncoderSyntax.Residual.cs",
            Kvazaar + "strategies/generic/encode_coding_tree-generic.c",
            "Kvazaar 2.3.1"
        ),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcEncoderSyntax.cs", Kvazaar + "encode_coding_tree.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcEntropyBits.cs", Kvazaar + "rdo.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcLambda.cs", Kvazaar + "rate_control.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcParameterSets.cs", Kvazaar + "encoder_state-bitstream.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcPictureEncoder.cs", Kvazaar + "encoderstate.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcResidualCoder.Rdoq.cs", Kvazaar + "rdo.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcResidualCoder.cs", Kvazaar + "strategies/generic/dct-generic.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcSaoSearch.Deblocking.cs", Kvazaar + "filter.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcSaoSearch.cs", Kvazaar + "sao.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/Heic/Hevc/Encoding/HevcSaoSearchPlane.cs", Kvazaar + "sao.c", "Kvazaar 2.3.1"),
        (
            "Imaging/Codecs/Heic/Hevc/Simd/HevcEncoderSimd.Distortion.cs",
            Kvazaar + "strategies/generic/picture-generic.c",
            "Kvazaar 2.3.1"
        ),
        (
            "Imaging/Codecs/Heic/Hevc/Simd/HevcEncoderSimd.Forward.cs",
            Kvazaar + "strategies/generic/dct-generic.c",
            "Kvazaar 2.3.1"
        ),
        (
            "Imaging/Codecs/Heic/Hevc/Simd/HevcEncoderSimd.Quantization.cs",
            Kvazaar + "strategies/generic/quant-generic.c",
            "Kvazaar 2.3.1"
        ),
        ("Imaging/Codecs/Heic/Hevc/Simd/HevcSaoSearchSimd.cs", Kvazaar + "strategies/generic/sao-generic.c", "Kvazaar 2.3.1"),
        ("Imaging/Codecs/WebP/WebPAlphaDecoder.cs", LibWebP + "dec/alpha_dec.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPCompositor.cs", LibWebP + "demux/anim_decode.c", "libwebp 1.6.0"),
        ("Imaging/Codecs/WebP/WebPMath.cs", OptimizedRoutines + "exp.c", "optimized-routines " + OptimizedRoutinesTag),
        ("Imaging/Codecs/WebP/WebPMathData.cs", OptimizedRoutines + "exp_data.c", "optimized-routines " + OptimizedRoutinesTag),
        ("Imaging/Color/Icc/IccLut.cs", LittleCms + "cmsintrp.c", "Little CMS 2.19.1"),
        ("Imaging/Color/Icc/IccPipeline.cs", LittleCms + "cmslut.c", "Little CMS 2.19.1"),
        ("Imaging/Color/Icc/IccLink.cs", LittleCms + "cmscnvrt.c", "Little CMS 2.19.1"),
        ("Imaging/Color/Icc/IccBlackPoint.cs", LittleCms + "cmssamp.c", "Little CMS 2.19.1"),
        ("Imaging/Color/Icc/IccPcs.cs", LittleCms + "cmspcs.c", "Little CMS 2.19.1"),
        ("Imaging/Formats/Raw/CameraColorBuilder.cs", Dcraw + " (cam_xyz_coeff", "9.28"),
        ("Imaging/Formats/Raw/Cameras/CameraTable.Data.cs", Dcraw + " (adobe_coeff", "9.28"),
        ("Imaging/Formats/Raw/Cameras/CameraTable.Names.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Cameras/JpegFrame.cs", Dcraw + " (ljpeg_start", "9.28"),
        ("Imaging/Formats/Raw/Cameras/MakerNote.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Cameras/MaskedBlack.cs", Dcraw + " (crop_masked_pixels", "9.28"),
        ("Imaging/Formats/Raw/Cameras/PackedSamples.cs", Dcraw + " (packed_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Cameras/RawBitReader.cs", Dcraw + " (getbithuff", "9.28"),
        ("Imaging/Formats/Raw/Cameras/RawHuffmanTable.cs", Dcraw + " (make_decoder_ref", "9.28"),
        ("Imaging/Formats/Raw/Cameras/TwoRowDifferences.cs", Dcraw + " (pentax_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Cameras/VendorTiff.cs", Dcraw + " (parse_tiff", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonCamera.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonCr2Reader.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonCrwDecoder.cs", Dcraw + " (crw_init_tables", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonCrwReader.cs", Dcraw + " (parse_ciff", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonLosslessDecoder.cs", Dcraw + " (lossless_jpeg_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonMargins.cs", Dcraw + " (canon[]", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonModels.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Canon/CanonSmallRawDecoder.cs", Dcraw + " (canon_sraw_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Canon/CiffFile.cs", Dcraw + " (parse_ciff", "9.28"),
        ("Imaging/Formats/Raw/Canon/Cr3File.cs", Dcraw + " (parse_crx", "9.28"),
        ("Imaging/Formats/Raw/Fujifilm/RafDirectory.cs", Dcraw + " (parse_fuji", "9.28"),
        ("Imaging/Formats/Raw/Fujifilm/RafFile.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Fujifilm/RafSensor.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Fujifilm/SuperCcdGrid.cs", Dcraw + " (crop_masked_pixels", "9.28"),
        ("Imaging/Formats/Raw/GoPro/Vc5Bands.cs", Gpr + " (source/lib/vc5_decoder/decoder.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Codebook.cs", Gpr + " (source/lib/vc5_decoder/vlc.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Decoder.cs", Gpr + " (source/lib/vc5_decoder/decoder.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Filter.cs", Gpr + " (source/lib/vc5_decoder/inverse.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Samples.cs", Gpr + " (source/lib/vc5_decoder/raw.c; vc5_common/logcurve.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Stream.cs", Gpr + " (source/lib/vc5_decoder/decoder.c", GprCommit),
        ("Imaging/Formats/Raw/GoPro/Vc5Wavelet.cs", Gpr + " (source/lib/vc5_decoder/inverse.c", GprCommit),
        ("Imaging/Formats/Raw/Legacy/EpsonErfReader.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Legacy/Kodak65000Decoder.cs", Dcraw + " (kodak_65000_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Legacy/KodakDc120Decoder.cs", Dcraw + " (kodak_dc120_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Legacy/KodakDirectory.cs", Dcraw + " (parse_kodak_ifd", "9.28"),
        ("Imaging/Formats/Raw/Legacy/KodakFile.cs", Dcraw + " (parse_tiff_ifd", "9.28"),
        ("Imaging/Formats/Raw/Legacy/KodakReader.cs", Dcraw + " (lossless_jpeg_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Legacy/LeafMosReader.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Legacy/LeafRecords.cs", Dcraw + " (parse_mos", "9.28"),
        ("Imaging/Formats/Raw/Legacy/MinoltaMrwReader.cs", Dcraw + " (parse_minolta", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/CubicSpline.cs", Dcraw + " (cubic_spline", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/HasselbladDecoder.cs", Dcraw + " (hasselblad_load_raw", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/HasselbladFile.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneBlackCorrection.cs", Dcraw + " (phase_one_load_raw_c", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneCorrections.cs", Dcraw + " (phase_one_correct", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneDecoder.cs", Dcraw + " (phase_one_load_raw", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneDefects.cs", Dcraw + " (phase_one_correct", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneDirectory.cs", Dcraw + " (parse_phase_one", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneFlatField.cs", Dcraw + " (phase_one_flat_field", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneLinearity.cs", Dcraw + " (phase_one_correct", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneMultipliers.cs", Dcraw + " (phase_one_correct", "9.28"),
        ("Imaging/Formats/Raw/MediumFormat/PhaseOneReader.cs", Dcraw + " (parse_phase_one", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonArea.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonCurve.cs", Dcraw + " (nikon_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonDecoder.cs", Dcraw + " (nikon_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonGains.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonLevels.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Nikon/NikonStructure.cs", Dcraw + " (apply_tiff", "9.28"),
        ("Imaging/Formats/Raw/Olympus/OlympusDecoder.cs", Dcraw + " (olympus_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Olympus/OlympusForm.cs", Dcraw + " (apply_tiff", "9.28"),
        ("Imaging/Formats/Raw/Olympus/OlympusNote.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Olympus/OlympusOrfReader.cs", Dcraw + " (apply_tiff", "9.28"),
        ("Imaging/Formats/Raw/Panasonic/PanasonicPackets.cs", Dcraw + " (pana_bits", "9.28"),
        ("Imaging/Formats/Raw/Panasonic/PanasonicRw2Reader.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Panasonic/PanasonicSensor.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Pentax/PentaxDecoder.cs", Dcraw + " (pentax_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Pentax/PentaxPefReader.cs", Dcraw + " (parse_makernote", "9.28"),
        ("Imaging/Formats/Raw/Pentax/PentaxSensor.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Samsung/SamsungGroupDecoder.cs", Dcraw + " (samsung3_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Samsung/SamsungHuffmanDecoder.cs", Dcraw + " (samsung2_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Samsung/SamsungRowTableDecoder.cs", Dcraw + " (samsung_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Samsung/SamsungSensor.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Samsung/SamsungSrwReader.cs", Dcraw + " (apply_tiff", "9.28"),
        ("Imaging/Formats/Raw/Sigma/X3fBitReader.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fCamf.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fCodes.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fColor.cs", X3f + " (src/x3f_process.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fDirectory.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fFile.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fPlanes.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fRows.cs", X3f + " (src/x3f_io.c", X3fCommit),
        ("Imaging/Formats/Raw/Sigma/X3fSensor.cs", X3f + " (src/x3f_image.c", X3fCommit),
        ("Imaging/Formats/Raw/Sony/SonyArea.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Sony/SonyDecoder.cs", Dcraw + " (sony_arw_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Sony/SonyMinolta.cs", Dcraw + " (parse_minolta", "9.28"),
        ("Imaging/Formats/Raw/Sony/SonyPrivate.cs", Dcraw + " (sony_decrypt", "9.28"),
        ("Imaging/Formats/Raw/Sony/SonyReader.cs", Dcraw + " (identify", "9.28"),
        ("Imaging/Formats/Raw/Sony/SonyStructure.cs", Dcraw + " (apply_tiff", "9.28"),
        ("Imaging/Formats/Raw/Compression/LosslessJpegReader.cs", Dcraw + " (ljpeg_start", "9.28"),
        ("Imaging/Formats/Raw/Compression/LosslessJpegTable.cs", Dcraw + " (make_decoder_ref", "9.28"),
        ("Imaging/Formats/Raw/Compression/RawSegmentPlacer.cs", Dcraw + " (lossless_dng_load_raw", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/AhdWorker.cs", Dcraw + " (ahd_interpolate", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/BilinearWorker.cs", Dcraw + " (lin_interpolate", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/BorderRule.cs", Dcraw + " (border_interpolate", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/CameraLab.cs", Dcraw + " (cielab", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/PpgWorker.cs", Dcraw + " (ppg_interpolate", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/XTransLayout.cs", Dcraw + " (xtrans_interpolate", "9.28"),
        ("Imaging/Formats/Raw/Demosaic/XTransWorker.cs", Dcraw + " (xtrans_interpolate", "9.28"),
        (
            "Text/Fonts/GlyphList.cs",
            "https://github.com/adobe-type-tools/agl-aglfn/blob/4036a9ca80a62f64f9de4f7321a9a045ad0ecfd6/glyphlist.txt",
            "Adobe Glyph List 2.0"
        ),
        ("Text/Fonts/Cff/CffCharset.cs", TtfParser + "tables/cff/charset.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffDictReader.cs", TtfParser + "tables/cff/dict.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffEncoding.cs", TtfParser + "tables/cff/encoding.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffFont.cs", TtfParser + "tables/cff/cff1.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffFont.Version2.cs", TtfParser + "tables/cff/cff2.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffFontDict.cs", TtfParser + "tables/cff/cff1.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffIndex.cs", TtfParser + "tables/cff/index.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffPrivateDict.cs", TtfParser + "tables/cff/cff1.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/CffStandardStrings.cs", TtfParser + "tables/cff/std_names.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Cff/Type2Program.cs", TtfParser + "tables/cff/charstring.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/ArraySubtable.cs", TtfParser + "tables/cmap/format6.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/CmapSubtable.cs", TtfParser + "tables/cmap/mod.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/CmapTable.cs", TtfParser + "tables/cmap/mod.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/GlyphNames.cs", TtfParser + "tables/post.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/GroupSubtable.cs", TtfParser + "tables/cmap/format12.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/HeadTable.cs", TtfParser + "tables/head.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/HighByteSubtable.cs", TtfParser + "tables/cmap/format2.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/MacintoshGlyphNames.cs", TtfParser + "tables/post.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/MaxpTable.cs", TtfParser + "tables/maxp.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/MetricsHeader.cs", TtfParser + "tables/hhea.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/MetricsTable.cs", TtfParser + "tables/hmtx.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/NameTable.cs", TtfParser + "tables/name.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/Os2Table.cs", TtfParser + "tables/os2.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/PostTable.cs", TtfParser + "tables/post.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/SegmentSubtable.cs", TtfParser + "tables/cmap/format4.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/SfntDirectory.cs", TtfParser + "lib.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/SfntMetrics.cs", TtfParser + "lib.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/VariationSubtable.cs", TtfParser + "tables/cmap/format14.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Sfnt/VorgTable.cs", TtfParser + "tables/vorg.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/TrueType/Hinting/HintInterpreter.Flow.cs", FreeType + "truetype/ttinterp.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintInterpreter.Measuring.cs", FreeType + "truetype/ttinterp.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintInterpreter.Moving.cs", FreeType + "truetype/ttinterp.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintInterpreter.cs", FreeType + "truetype/ttinterp.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintMath.cs", FreeType + "base/ftcalc.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintPrograms.cs", FreeType + "truetype/ttobjs.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintReliantFonts.cs", FreeType + "truetype/ttobjs.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintState.cs", FreeType + "truetype/ttobjs.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintZone.cs", FreeType + "truetype/ttinterp.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/Hinting/HintedGlyphs.cs", FreeType + "truetype/ttgload.c", "FreeType 2.15.0"),
        ("Text/Fonts/TrueType/LocaTable.cs", TtfParser + "tables/loca.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/TrueType/TrueTypeGlyph.cs", TtfParser + "tables/glyf.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/TrueType/TrueTypeOutline.cs", TtfParser + "tables/glyf.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Type1/PostScriptScanner.cs", FontTools + "misc/psLib.py", "fontTools 4.69.1"),
        ("Text/Fonts/Type1/Type1Data.cs", FontTools + "t1Lib/__init__.py", "fontTools 4.69.1"),
        ("Text/Fonts/Type1/Type1Program.cs", FontTools + "misc/psCharStrings.py", "fontTools 4.69.1"),
        ("Text/Fonts/Variations/AvarTable.cs", TtfParser + "tables/avar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/DeltaSetIndexMap.cs", TtfParser + "delta_set.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/FvarTable.cs", TtfParser + "tables/fvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/GvarTable.cs", TtfParser + "tables/gvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/InferredDeltas.cs", TtfParser + "tables/gvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/ItemVariationStore.cs", TtfParser + "var_store.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/MetricsVariations.cs", TtfParser + "tables/hvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/MvarTable.cs", TtfParser + "tables/mvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/TupleVariationReader.cs", TtfParser + "tables/gvar.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Variations/VariationRegion.cs", TtfParser + "var_store.rs", "ttf-parser 0.25.1"),
        ("Text/Fonts/Woff/Woff2Checksum.cs", Woff2 + "woff2_dec.cc", "woff2 1.0.3"),
        ("Text/Fonts/Woff/Woff2Directory.cs", Woff2 + "woff2_dec.cc", "woff2 1.0.3"),
        ("Text/Fonts/Woff/Woff2File.cs", Woff2 + "woff2_dec.cc", "woff2 1.0.3"),
        ("Text/Fonts/Woff/Woff2Glyphs.cs", Woff2 + "woff2_dec.cc", "woff2 1.0.3"),
        ("Text/Fonts/Woff/Woff2Metrics.cs", Woff2 + "woff2_dec.cc", "woff2 1.0.3"),
        ("Text/Unicode/Data/ArabicJoiningTable.g.cs", HarfBuzz + "gen-arabic-table.py", "HarfBuzz 11.4.5"),
        ("Text/Unicode/Data/ArabicShapingData.g.cs", HarfBuzz + "gen-arabic-table.py", "HarfBuzz 11.4.5"),
        ("Text/Unicode/Data/IndicCategories.g.cs", HarfBuzz + "gen-indic-table.py", "HarfBuzz 11.4.5"),
        ("Text/Unicode/Data/IndicCategoryTable.g.cs", HarfBuzz + "gen-indic-table.py", "HarfBuzz 11.4.5"),
        ("Text/Unicode/Data/UseCategoryTable.g.cs", HarfBuzz + "gen-use-table.py", "HarfBuzz 11.4.5"),
        ("Text/Unicode/Data/VowelConstraintTable.g.cs", HarfBuzz + "gen-vowel-constraints.py", "HarfBuzz 11.4.5"),
        ("Text/Shaping/ArabicPuaMap.g.cs", HarfBuzz + "hb-ot-shaper-arabic-pua.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Directions.cs", HarfBuzz + "hb-common.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/FeatureMap.cs", HarfBuzz + "hb-ot-map.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/GlyphInfo.cs", HarfBuzz + "hb-ot-layout.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/GlyphMetrics.cs", HarfBuzz + "hb-ot-font.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/NominalGlyphs.cs", HarfBuzz + "hb-ot-cmap-table.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Normalizer.cs", HarfBuzz + "hb-ot-shape-normalize.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenTypeLanguageTags.g.cs", HarfBuzz + "hb-ot-tag-table.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenTypeTags.cs", HarfBuzz + "hb-ot-tag.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/ShapePlan.cs", HarfBuzz + "hb-ot-shape.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/ShapingBuffer.cs", HarfBuzz + "hb-buffer.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/ShapingFallback.cs", HarfBuzz + "hb-ot-shape-fallback.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/ShapingPipeline.cs", HarfBuzz + "hb-ot-shape.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/UnicodeFunctions.cs", HarfBuzz + "hb-unicode.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/ApplyContext.cs", HarfBuzz + "hb-ot-layout-gsubgpos.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/ClassDefinition.cs", HarfBuzz + "hb-ot-layout-common.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/ContextLookups.cs", HarfBuzz + "hb-ot-layout-gsubgpos.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/Coverage.cs", HarfBuzz + "OT/Layout/Common/Coverage.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/GlyphDefinitionTable.cs", HarfBuzz + "OT/Layout/GDEF/GDEF.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/KernTable.cs", HarfBuzz + "hb-ot-kern-table.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/LayoutTable.cs", HarfBuzz + "hb-ot-layout-common.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/LookupApplier.cs", HarfBuzz + "hb-ot-layout.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/PositioningLookups.cs", HarfBuzz + "OT/Layout/GPOS/GPOS.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/Sanitizer.cs", HarfBuzz + "hb-sanitize.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/SetDigest.cs", HarfBuzz + "hb-set-digest.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/SubstitutionLookups.cs", HarfBuzz + "OT/Layout/GSUB/GSUB.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/OpenType/VariationDeltas.cs", HarfBuzz + "hb-ot-layout-common.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/ArabicFallback.cs", HarfBuzz + "hb-ot-shaper-arabic-fallback.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/ArabicShaper.cs", HarfBuzz + "hb-ot-shaper-arabic.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/ComplexShaper.cs", HarfBuzz + "hb-ot-shaper.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/DefaultShaper.cs", HarfBuzz + "hb-ot-shaper-default.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/HangulShaper.cs", HarfBuzz + "hb-ot-shaper-hangul.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/HebrewShaper.cs", HarfBuzz + "hb-ot-shaper-hebrew.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/IndicMachine.cs", HarfBuzz + "hb-ot-shaper-indic-machine.rl", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/IndicShaper.cs", HarfBuzz + "hb-ot-shaper-indic.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/KhmerMachine.cs", HarfBuzz + "hb-ot-shaper-khmer-machine.rl", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/KhmerShaper.cs", HarfBuzz + "hb-ot-shaper-khmer.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/MyanmarMachine.cs", HarfBuzz + "hb-ot-shaper-myanmar-machine.rl", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/MyanmarShaper.cs", HarfBuzz + "hb-ot-shaper-myanmar.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/ShaperSelection.cs", HarfBuzz + "hb-ot-shaper.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/SyllableMachine.cs", HarfBuzz + "hb-ot-shaper-indic-machine.hh", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/Syllabic.cs", HarfBuzz + "hb-ot-shaper-syllabic.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/ThaiShaper.cs", HarfBuzz + "hb-ot-shaper-thai.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/UseMachine.cs", HarfBuzz + "hb-ot-shaper-use-machine.rl", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/UseShaper.cs", HarfBuzz + "hb-ot-shaper-use.cc", "HarfBuzz 11.4.5"),
        ("Text/Shaping/Shapers/VowelConstraints.cs", HarfBuzz + "hb-ot-shaper-vowel-constraints.cc", "HarfBuzz 11.4.5"),
    ];

    private const string OriginPrefix = "// Origin: ";

    private const string DataPrefix = "src/Darkraise/Data/";

    private const string PortedFromPrefix = "// Ported from";

    private const string AttestationLine4 =
        "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use";

    private const string AttestationLine5 = "// and public NuGet distribution.";

    private static readonly string[] ScanRoots = ["src", "tools", "tests", "samples"];

    private static readonly string[] SourceExtensions = [".cs", ".c", ".cc", ".cpp", ".h"];

    private static readonly string[] Valid =
    [
        "// Origin: https://github.com/Metalnem/libfuzzer-dotnet/blob/main/x.cc",
        "// Version: commit 0, vendored unpatched below this header.",
        "// Licence: MIT (THIRD-PARTY-NOTICES.md).",
        AttestationLine4,
        AttestationLine5,
    ];

    private const string ValidNotices = "[libfuzzer-dotnet](https://github.com/Metalnem/libfuzzer-dotnet) at commit\n";

    private static readonly string[] DataValid =
    [
        "// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs",
        "// Version: Npgsql 10.0.0, adapted for Darkraise.Data.",
        "// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).",
    ];

    private const string DataNotices = "[Npgsql](https://github.com/npgsql/npgsql) 10.0.0\n";

    [Fact]
    public void Every_ported_file_carries_its_origin()
    {
        string repository = Repository();
        string notices = File.ReadAllText(Path.Combine(repository, "THIRD-PARTY-NOTICES.md"));
        var convictions = new List<string>();
        foreach ((string path, string origin, string version) in Ported)
        {
            string[] lines = [.. File.ReadLines(Path.Combine(repository, "src", "Darkraise", path)).Take(5)];
            string? fault =
                lines.Length < 5 ? $"{path}: {lines.Length} lines"
                : !lines[0].StartsWith($"{OriginPrefix}{origin}", StringComparison.Ordinal) ? $"{path}: line 1 is '{lines[0]}'"
                : lines[1] != $"// Version: {version}, ported to C#." ? $"{path}: line 2 is '{lines[1]}'"
                : HeaderFault(path, lines, notices);
            if (fault is not null)
                convictions.Add(fault);
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions));

        string[] headings = [.. File.ReadLines(Path.Combine(repository, "THIRD-PARTY-NOTICES.md"))];
        Assert.Contains("## libjpeg-turbo", headings);
        Assert.Contains("## RFC 6386 reference code", headings);
    }

    // The licences of the ported code ask for their texts beside the binaries.
    [Fact]
    public void Every_package_carries_the_notices()
    {
        var properties = XDocument.Load(Path.Combine(Repository(), "Directory.Build.props"));

        XElement notices = Assert.Single(
            properties.Descendants("None"),
            item => (item.Attribute("Include")?.Value ?? "").EndsWith("THIRD-PARTY-NOTICES.md", StringComparison.Ordinal)
        );
        Assert.Equal("true", notices.Attribute("Pack")?.Value);
        Assert.Null(notices.Attribute("Condition"));
    }

    // The files are in the assembly, and the package has no other notice than this one.
    [Fact]
    public void The_notices_carry_the_licences_of_the_embedded_entity_sets()
    {
        string folder = Path.Combine(Repository(), "src/Darkraise/Documents/Epub/Checking/Entities");
        string section = Words(NoticeSection("XHTML entity sets"));

        string licence = File.ReadAllText(Path.Combine(folder, "W3C-LICENSE.txt"));
        Assert.Contains(Words(licence[licence.IndexOf("This work is being", StringComparison.Ordinal)..]), section);
        string[] sets = Directory.GetFiles(folder, "*.ent");
        Assert.NotEmpty(sets);
        foreach (string set in sets)
        {
            Assert.Contains($"`{Path.GetFileName(set)}`", section);
            string text = File.ReadAllText(set);
            int start = text.IndexOf("Portions (C)", StringComparison.Ordinal);
            string notice = Words(text[start..text.IndexOf("-->", start, StringComparison.Ordinal)]);
            Assert.Contains(notice.Replace("1986:", "1986", StringComparison.Ordinal), section);
        }
    }

    [Fact]
    public void The_HM_section_names_every_file_ported_from_HM()
    {
        string section = NoticeSection("HM");
        string[] ported =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(Repository(), "src/Darkraise/Imaging"), "*.cs", SearchOption.AllDirectories)
                .Where(path =>
                    File.ReadLines(path).FirstOrDefault()?.StartsWith("// Origin: " + Hm, StringComparison.Ordinal) == true
                )
                .Select(path => Path.GetFileName(path)),
        ];

        Assert.NotEmpty(ported);
        Assert.All(ported, file => Assert.Contains($"`{file}`", section, StringComparison.Ordinal));
    }

    private static string NoticeSection(string heading)
    {
        string notices = "\n" + File.ReadAllText(Path.Combine(Repository(), "THIRD-PARTY-NOTICES.md")).ReplaceLineEndings("\n");
        int start = notices.IndexOf($"\n## {heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"THIRD-PARTY-NOTICES.md has no \"{heading}\" section");
        int end = notices.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? notices[start..] : notices[start..end];
    }

    private static string Words(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void Every_origin_header_is_complete_and_noticed()
    {
        string repository = Repository();
        string notices = File.ReadAllText(Path.Combine(repository, "THIRD-PARTY-NOTICES.md"));
        var convictions = new List<string>();
        int scanned = 0;
        foreach (string root in ScanRoots)
        {
            foreach (string file in SourceFiles(Path.Combine(repository, root)))
            {
                string[] lines = [.. File.ReadLines(file).Take(5)];
                if (lines.Length == 0)
                    continue;
                string relativePath = Path.GetRelativePath(repository, file).Replace('\\', '/');
                if (!IsScanned(relativePath, lines[0]))
                    continue;
                scanned++;
                string? fault = HeaderFault(relativePath, lines, notices);
                if (fault is not null)
                    convictions.Add(fault);
            }
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions));
        Assert.True(scanned >= 13, $"{scanned} origin headers scanned");
    }

    public static TheoryData<string, string[], string> Convicted =>
        new()
        {
            { "lines 2 and 3 swapped", [Valid[0], Valid[2], Valid[1], Valid[3], Valid[4]], ValidNotices },
            { "line 5 missing", [.. Valid.Take(4)], ValidNotices },
            {
                "link only a prefix",
                ["// Origin: https://github.com/Metalnem/libfuzzer/blob/main/x.cc", .. Valid.Skip(1)],
                ValidNotices
            },
            { "three lines outside src/Darkraise/Data", [.. DataValid], DataNotices },
        };

    [Theory]
    [MemberData(nameof(Convicted))]
    public void The_header_rules_convict(string reason, string[] lines, string notices)
    {
        Assert.Null(HeaderFault("x/Valid.cs", Valid, ValidNotices));
        string? fault = HeaderFault("x/Ported.cs", lines, notices);
        Assert.NotNull(fault);
        Assert.StartsWith("x/Ported.cs: ", fault, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', fault);
        _ = reason;
    }

    public static TheoryData<string, string[], string, string> DataConvicted =>
        new()
        {
            {
                "line 3 not the Licence line",
                [DataValid[0], DataValid[1], AttestationLine4],
                DataNotices,
                $"line 3 is '{AttestationLine4}'"
            },
            {
                "origin missing from the notices",
                DataValid,
                ValidNotices,
                "THIRD-PARTY-NOTICES.md lacks https://github.com/npgsql/npgsql"
            },
            {
                "one-line Ported from form",
                ["// Ported from Npgsql 10.0.0 (PostgreSQL License): src/Npgsql/Internal/NpgsqlReadBuffer.cs", "", ""],
                DataNotices,
                "line 1 is the one-line '// Ported from' form"
            },
        };

    [Theory]
    [MemberData(nameof(DataConvicted))]
    public void The_data_header_rules_convict(string reason, string[] lines, string notices, string fault)
    {
        Assert.Null(HeaderFault("src/Darkraise/Data/Valid.cs", DataValid, DataNotices));
        Assert.Null(HeaderFault("src/Darkraise/Data/Valid.cs", [.. DataValid, AttestationLine4, AttestationLine5], DataNotices));
        Assert.Equal("src/Darkraise/Data/Ported.cs: " + fault, HeaderFault("src/Darkraise/Data/Ported.cs", lines, notices));
        _ = reason;
    }

    [Theory]
    [InlineData("src/Darkraise/Data/Drivers/X.cs", "// Ported from Npgsql 10.0.0 (PostgreSQL License): x", true)]
    [InlineData("src/Darkraise/Imaging/X.cs", "// Ported from libjpeg-turbo", false)]
    [InlineData("tools/fuzz/x.cc", "// Origin: https://github.com/Metalnem/libfuzzer-dotnet/blob/main/x.cc", true)]
    [InlineData("src/Darkraise/Data/X.cs", "namespace Darkraise.Data;", false)]
    public void The_scan_reads_origin_and_data_ported_headers(string path, string firstLine, bool scanned)
    {
        Assert.Equal(scanned, IsScanned(path, firstLine));
    }

    private static bool IsScanned(string path, string firstLine) =>
        firstLine.StartsWith(OriginPrefix, StringComparison.Ordinal)
        || (
            path.StartsWith(DataPrefix, StringComparison.Ordinal)
            && firstLine.StartsWith(PortedFromPrefix, StringComparison.Ordinal)
        );

    private static string? HeaderFault(string path, string[] lines, string notices)
    {
        bool data = path.StartsWith(DataPrefix, StringComparison.Ordinal);
        string? fault =
            data && lines.Length > 0 && lines[0].StartsWith(PortedFromPrefix, StringComparison.Ordinal)
                ? $"line 1 is the one-line '{PortedFromPrefix}' form"
            : lines.Length < (data ? 3 : 5) ? $"{lines.Length} lines"
            : !lines[0].StartsWith(OriginPrefix, StringComparison.Ordinal) ? $"line 1 is '{lines[0]}'"
            : !lines[1].StartsWith("// Version: ", StringComparison.Ordinal) ? $"line 2 is '{lines[1]}'"
            : !(
                lines[2].StartsWith("// Licence: ", StringComparison.Ordinal)
                && lines[2].EndsWith(" (THIRD-PARTY-NOTICES.md).", StringComparison.Ordinal)
            )
                ? $"line 3 is '{lines[2]}'"
            : !data && lines[3] != AttestationLine4 ? $"line 4 is '{lines[3]}'"
            : !data && lines[4] != AttestationLine5 ? $"line 5 is '{lines[4]}'"
            : NoticesFault(lines[0], notices);
        return fault is null ? null : $"{path}: {fault}";
    }

    private static string? NoticesFault(string originLine, string notices)
    {
        string origin =
            originLine[OriginPrefix.Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        const string GitHub = "https://github.com/";
        string link = origin;
        if (origin.StartsWith(GitHub, StringComparison.Ordinal))
        {
            string[] segments = origin[GitHub.Length..].Split('/');
            link = segments.Length >= 2 ? $"{GitHub}{segments[0]}/{segments[1]}" : origin;
        }

        if (link.Length == 0)
            return "line 1 names no origin";
        for (
            int at = notices.IndexOf(link, StringComparison.Ordinal);
            at >= 0;
            at = notices.IndexOf(link, at + 1, StringComparison.Ordinal)
        )
        {
            int next = at + link.Length;
            if (next == notices.Length || !ContinuesSegment(notices[next]))
                return null;
        }

        return $"THIRD-PARTY-NOTICES.md lacks {link}";
    }

    private static bool ContinuesSegment(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '-';

    private static IEnumerable<string> SourceFiles(string directory)
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (SourceExtensions.Contains(Path.GetExtension(file), StringComparer.Ordinal))
                yield return file;
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is "bin" or "obj")
                continue;
            foreach (string file in SourceFiles(child))
                yield return file;
        }
    }

    private static string Repository() => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
}
