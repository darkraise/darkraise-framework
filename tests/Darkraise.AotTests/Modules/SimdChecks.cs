namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    // An entry stands only where its check's method reaches the helper in core's IL call graph (SimdGuardTests).
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Helpers { get; } =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["simd ChaCha20.Xor"] =
            [
                "ChaCha20.ExchangeHalves",
                "ChaCha20.ExchangeWords",
                "ChaCha20.QuarterRound",
                "ChaCha20.Transpose",
                "ChaCha20.XorBlock",
            ],
            ["simd CoefficientMap.SampleRow"] = ["CoefficientMap.Bilinear", "CoefficientMap.Lerp", "ColorRows.Store"],
            ["simd ColorRows.Decode"] = ["ColorRows.Transfer"],
            ["simd ColorRows.Encode"] = ["ColorRows.Transfer"],
            ["simd ColorRows.Max"] = ["ColorRows.SignBit"],
            ["simd ColorRows.Min"] = ["ColorRows.SignBit"],
            ["simd CompiledDevelopPlan.BackRow"] =
            [
                "ColorRows.Load",
                "ColorRows.Load128",
                "ColorRows.SignBit",
                "ColorRows.Store",
                "ColorRows.Transfer",
                "CompiledDevelopPlan.BackLanes",
                "CompiledDevelopPlan.DecodeLanes",
                "CompiledDevelopPlan.EncodeLanes",
                "CompiledDevelopPlan.EncodeToDisplayLanes",
                "CompiledDevelopPlan.Luma601",
                "CompiledDevelopPlan.PerPixel",
                "CompiledDevelopPlan.PresenceLanes",
                "CompiledDevelopPlan.Reload",
                "CompiledDevelopPlan.Spill",
                "CompiledDevelopPlan.ToneLanes",
                "CompiledDevelopPlan.VignetteLanes",
            ],
            ["simd CompiledDevelopPlan.FrontRow"] =
            [
                "ColorRows.Load",
                "ColorRows.Load128",
                "ColorRows.SignBit",
                "ColorRows.Store",
                "ColorRows.Transfer",
                "CompiledDevelopPlan.DecodeLanes",
                "CompiledDevelopPlan.FrontLanes",
                "CompiledDevelopPlan.PerPixel",
                "CompiledDevelopPlan.Reload",
                "CompiledDevelopPlan.Spill",
            ],
            ["simd CompositeKernels.OverNormal16"] =
            [
                "CompositeKernels.Blend4",
                "CompositeKernels.BlendOne",
                "CompositeKernels.Over",
                "CompositeKernels.Scale",
            ],
            ["simd CompositeKernels.OverNormal8"] =
            [
                "CompositeKernels.Blend4",
                "CompositeKernels.BlendOne",
                "CompositeKernels.Over",
                "CompositeKernels.Scale",
            ],
            ["simd CompositeKernels.OverNormalUniform"] = ["CompositeKernels.Over"],
            ["simd CompositeKernels.Quantize"] =
            [
                "CompositeKernels.Quantize16",
                "CompositeKernels.Quantize8",
                "CompositeKernels.Round",
            ],
            ["simd DehazeOp.ApplyRow"] =
            [
                "ColorRows.Load",
                "ColorRows.Load128",
                "ColorRows.SignBit",
                "ColorRows.Store",
                "ColorRows.Transfer",
            ],
            ["simd WaveletTransform.Lift"] = ["WaveletTransform.Load", "WaveletTransform.Store", "WaveletTransform.Weigh"],
            ["simd Vp8FrameDecoder.TryDecode"] = ["Vp8Motion.Filter", "Vp8Motion.Load", "Vp8Motion.Mix", "Vp8Motion.Store"],
            ["simd H264EdgeFilter.Smooth"] =
            [
                "H264EdgeFilter.Choose",
                "H264EdgeFilter.IsNear",
                "H264EdgeFilter.Limit",
                "H264EdgeFilter.Move",
                "H264EdgeFilter.SmoothAcross",
                "H264EdgeFilter.SmoothBrightness",
                "H264EdgeFilter.SmoothColors",
                "H264EdgeFilter.SmoothDown",
                "H264EdgeFilter.SmoothSide",
                "H264EdgeFilter.StepOf",
            ],
            ["simd H264SliceDecoder.Decode"] =
            [
                "H264Interpolation.Copy",
                "H264Interpolation.Limit",
                "H264Interpolation.Load",
                "H264Interpolation.Mean",
                "H264Interpolation.Middle",
                "H264Interpolation.Mix",
                "H264Interpolation.PutMean",
                "H264Interpolation.PutWeighted",
                "H264Interpolation.Store",
                "H264Interpolation.Take",
                "H264Interpolation.TakeBrightness",
                "H264Interpolation.TakeColor",
                "H264Interpolation.Weigh",
            ],
            ["simd Vp9FrameDecoder.Decode"] =
            [
                "SampleVectors.Transpose",
                "Vp9EdgeFilter.Apart",
                "Vp9EdgeFilter.Filter",
                "Vp9EdgeFilter.FilterAcross",
                "Vp9EdgeFilter.FilterDown",
                "Vp9EdgeFilter.Mean",
                "Vp9EdgeFilter.SmoothNarrow",
                "Vp9Motion.Copy",
                "Vp9Within.MakeSlope",
            ],
            ["simd MotionSimd.Filter"] =
            [
                "MotionSimd.Finish",
                "MotionSimd.Load",
                "MotionSimd.Store",
                "SimdOps.NarrowHalves",
                "SimdOps.ZipLower",
                "SimdOps.ZipUpper",
            ],
            ["simd Vp9Motion.Filter"] =
            [
                "SampleVectors.ZipLower",
                "SampleVectors.ZipUpper",
                "Vp9Motion.Add",
                "Vp9Motion.AddWide",
                "Vp9Motion.FilterWide",
                "Vp9Motion.Limit",
                "Vp9Motion.Mean",
                "Vp9Motion.Pair",
            ],
            ["simd SampleMatch.Differences"] = ["SampleMatch.DifferencesOfRow", "SampleMatch.LoadRow"],
            ["simd SampleMatch.Patterns"] =
            [
                "SampleMatch.LoadRow",
                "SampleMatch.PatternsOf16",
                "SampleMatch.PatternsOf4",
                "SampleMatch.PatternsOf8",
                "SampleMatch.RowV128",
                "SampleMatch.RowV256",
                "SampleMatch.TwoRows",
            ],
            ["simd Vp9ForwardTransforms.Transform"] =
            [
                "Vp9ForwardTransforms.Multiply",
                "Vp9ForwardTransforms.MultiplyOdd",
                "Vp9ForwardTransforms.Ones",
                "Vp9ForwardTransforms.Pass",
                "Vp9ForwardTransforms.Pass4",
                "Vp9ForwardTransforms.Transform4",
                "Vp9ForwardTransforms.Transpose",
                "Vp9ForwardTransforms.Twos",
            ],
            ["simd Av1ForwardTransforms.Transform"] =
            [
                "Av1ForwardTransforms.Flat",
                "Av1ForwardTransforms.Load",
                "Av1ForwardTransforms.Upright",
            ],
            ["simd Vp9Transforms.Add"] = ["Vp9Transforms.AddMean"],
            ["simd HevcEncoderSimd.Satd"] =
            [
                "HevcEncoderSimd.Satd8x8V128",
                "HevcEncoderSimd.Satd8x8V256",
                "HevcEncoderSimd.DifferenceV128",
                "HevcEncoderSimd.DifferenceV256",
                "HevcEncoderSimd.HalfStage",
                "HevcEncoderSimd.PairStage",
                "HevcEncoderSimd.LargerOfPairs",
                "HevcEncoderSimd.Rows4",
            ],
            ["simd FastTable8.Transform"] =
            [
                "CurveLevels8.At",
                "CurveTables.Held",
                "FastTable8.Cube",
                "FastTable8.Curved",
                "FastTable8.Hypercube",
                "FastTable8.Tetrahedron",
            ],
            ["simd GridTable16.Build"] = ["GridTable16..ctor"],
            ["simd GridTable16.Transform"] = ["CurveTables.Held", "CurveValues.At", "GridTable16.Linear"],
            ["simd HevcEncoderSimd.Forward"] =
            [
                "HevcEncoderSimd.Forward4V128",
                "HevcEncoderSimd.WeightedSum",
                "HevcEncoderSimd.PackPairs",
                "HevcEncoderSimd.RowsV128",
                "HevcEncoderSimd.RowsV256",
                "HevcEncoderSimd.FoldRow",
                "HevcEncoderSimd.ColumnsV128",
                "HevcEncoderSimd.ColumnsV256",
                "HevcEncoderSimd.PairRows",
            ],
            ["simd HevcEncoderSimd.ScaleGroup"] = ["HevcEncoderSimd.Row4", "HevcEncoderSimd.ToDouble"],
            ["simd HevcMotionSimd.Filter"] = ["HevcMotionSimd.FilterV128", "HevcMotionSimd.FilterV256"],
            ["simd HevcMotionSimd.Store"] = ["HevcMotionSimd.Keep"],
            ["simd HevcTransformSimd.Pass"] =
            [
                "HevcTransformSimd.TryPass4V128",
                "HevcTransformSimd.TryPairV128",
                "HevcTransformSimd.TryPairV256",
                "HevcTransformSimd.Excess",
                "HevcTransformSimd.Pair",
            ],
            ["simd IntraSimd.Interpolate"] = ["IntraSimd.Widen"],
            ["simd JpegColor.RgbToYCbCr"] =
            [
                "JpegColor.Chroma",
                "JpegColor.Greens",
                "JpegColor.Load128",
                "JpegColor.Load256",
                "JpegColor.Luma",
                "JpegColor.Pair128",
                "JpegColor.Pair256",
                "JpegColor.Store128",
                "JpegColor.Store256",
            ],
            ["simd JpegColor.YCbCrToRgb"] = ["JpegColor.Bytes", "JpegColor.Half", "JpegColor.Widen128", "JpegColor.Widen256"],
            ["simd HuffmanScanEncoder.NonZeroAc"] = ["HuffmanScanEncoder.NonZero"],
            ["simd Crc32.Update"] = ["Crc32.Fold", "Crc32.Load", "Crc32.UpdateIsa", "Crc32.get_CanFold"],
            ["simd PngFilters.Unfilter"] = ["PngFilters.Load", "PngFilters.Paeth", "PngFilters.Store"],
            ["simd JpegFdct.Transform"] = ["JpegFdct.Butterfly", "JpegFdct.Line", "JpegFdct.Quantize"],
            ["simd JpegIdct.Islow4x4"] =
            [
                "JpegIdct.Clamp",
                "JpegIdct.Dequantize",
                "JpegIdct.Fits",
                "JpegIdct.Reduce",
                "JpegIdct.TryIslow4x4V128",
            ],
            ["simd JpegIdct.Islow8x8"] =
            [
                "JpegIdct.Butterfly",
                "JpegIdct.Dequantize",
                "JpegIdct.Fill",
                "JpegIdct.IsFlat",
                "JpegIdct.Samples",
                "JpegIdct.StoreRows",
                "JpegDctLanes.Descale",
                "JpegDctLanes.Odd",
                "JpegDctLanes.Sum",
                "LaneBlocks.Transpose",
                "LaneBlocks.Turn",
            ],
            ["simd JxlDct.ScaledDct"] = ["JxlDct.Dct1D", "JxlDct.Transpose", "JxlDct.Transpose4x4", "JxlDct.Transpose8x8"],
            ["simd JxlDct.ScaledIdct"] = ["JxlDct.Idct1D"],
            ["simd JxlImageOutput.WriteBytes"] = ["JxlImageOutput.RoundedLanes"],
            ["simd JxlForwardTransforms.FromPixels"] =
            [
                "JxlForwardDct.Load",
                "JxlForwardDct.Store",
                "JxlForwardDct.Transpose4X4",
                "JxlForwardDct.ZipHigh",
                "JxlForwardDct.ZipLow",
            ],
            ["simd JxlTreeLearner.Learn"] =
            [
                "JxlTreeLearner.Bits",
                "JxlTreeLearner.EstimateBits",
                "JxlTreeLearner.Extent",
                "JxlTreeLearner.Move",
                "JxlTreeLearner.Sum",
            ],
            ["simd JpegResample.DownsampleH2V2"] = ["JpegResample.PairSums128", "JpegResample.PairSums256"],
            ["simd JpegResample.UpsampleH2V1Fancy"] = ["JpegResample.H2V1Pair"],
            ["simd JpegResample.UpsampleH2V2Fancy"] =
            [
                "JpegResample.ColumnSums128",
                "JpegResample.ColumnSums256",
                "JpegResample.H2V2Pair",
            ],
            ["simd TargetSurface.Composite"] = ["TargetSurface.FromPixel", "TargetSurface.ToPixel"],
            ["simd MatrixTable8.Transform"] = ["CurveLevels8.At", "CurveTables.Held"],
            ["simd NoiseReduction.Apply"] =
            [
                "NoiseReduction.AccumulateLuma",
                "NoiseReduction.AccumulateShrunk",
                "NoiseReduction.AddInto",
                "NoiseReduction.Load",
                "NoiseReduction.Load128",
                "NoiseReduction.SoftThreshold",
                "NoiseReduction.Store",
                "SpatialKernels.Load",
                "SpatialKernels.Load128",
                "SpatialKernels.Store",
            ],
            ["simd PixelConverter.ConvertRows"] =
            [
                "PixelConverter.Narrow128",
                "PixelConverter.Narrow256",
                "PixelConverter.Reduce",
                "PixelConverter.Shuffle128",
                "PixelConverter.Shuffle256",
                "PixelConverter.ShufflePattern",
                "PixelConverter.ShuffleTail",
                "PixelConverter.Widen128",
                "PixelConverter.Widen256",
                "SimdOps.ShuffleIsa",
                "SimdOps.ShufflePortable",
            ],
            ["simd PixelPack.Bgra8"] = ["ColorRows.Load", "ColorRows.Load128", "PixelPack.Channel"],
            ["simd Poly1305.Blocks"] = ["Poly1305.Multiply"],
            ["simd PyramidMath.Downsample2x2"] =
            [
                "PyramidMath.Box",
                "PyramidMath.Downsample8Bgra",
                "PyramidMath.Downsample8Bgra128",
            ],
            ["simd ResamplePasses.Horizontal"] =
            [
                "ResamplePasses.Finish",
                "ResamplePasses.HorizontalOne",
                "ResamplePasses.Lanes",
                "ResamplePasses.Pair",
                "ResamplePasses.Store",
            ],
            ["simd ResampleRows.ToBytes"] = ["ResampleRows.LevelsV128", "ResampleRows.LevelsV256"],
            ["simd RestorationSimd.SelfGuided"] =
            [
                "RestorationSimd.CoefficientsV128",
                "RestorationSimd.CoefficientsV256",
                "RestorationSimd.GuidedV128",
                "RestorationSimd.GuidedV256",
                "RestorationSimd.LoadV128",
                "RestorationSimd.LoadV256",
                "RestorationSimd.ProjectV128",
                "RestorationSimd.ProjectV256",
                "RestorationSimd.StoreV128",
                "RestorationSimd.StoreV256",
                "RestorationSimd.WeighV128",
                "RestorationSimd.WeighV256",
            ],
            ["simd RestorationSimd.Wiener"] =
            [
                "RestorationSimd.LoadV128",
                "RestorationSimd.LoadV256",
                "RestorationSimd.StoreV128",
                "RestorationSimd.StoreV256",
                "RestorationSimd.WienerHorizontalV128",
                "RestorationSimd.WienerHorizontalV256",
                "RestorationSimd.WienerVerticalV128",
                "RestorationSimd.WienerVerticalV256",
            ],
            ["simd Sharpening.Apply"] =
            [
                "ColorRows.Load",
                "ColorRows.Load128",
                "ColorRows.Store",
                "ColorRows.Transfer",
                "Sharpening.SmoothStep",
                "SpatialKernels.Load",
                "SpatialKernels.Load128",
                "SpatialKernels.Store",
            ],
            ["simd SimdOps.MultiplyAddAdjacent"] = ["SimdOps.MultiplyAddAdjacentIsa", "SimdOps.MultiplyAddAdjacentPortable"],
            ["simd SimdOps.MultiplyEvenShift"] = ["SimdOps.MultiplyEvenShiftIsa", "SimdOps.MultiplyEvenShiftPortable"],
            ["simd SimdOps.MultiplyHigh"] = ["SimdOps.MultiplyHighIsa", "SimdOps.MultiplyHighPortable"],
            ["simd SimdOps.Shuffle"] = ["SimdOps.ShuffleIsa", "SimdOps.ShufflePortable"],
            ["simd SpatialKernels.B3Smooth"] = ["SpatialKernels.Load", "SpatialKernels.Load128", "SpatialKernels.Store"],
            ["simd SpatialKernels.Gaussian"] = ["SpatialKernels.Load", "SpatialKernels.Load128", "SpatialKernels.Store"],
            ["simd SpatialKernels.Range3x3"] = ["SpatialKernels.Load", "SpatialKernels.Load128", "SpatialKernels.Store"],
            ["simd Vp8Dsp.FilterLoop24"] = ["Vp8Dsp.FilterColumns", "Vp8Dsp.FilterEdge", "Vp8Dsp.FilterRowsV128", "Vp8Dsp.Turn"],
            ["simd Vp8Dsp.FilterLoop26"] = ["Vp8Dsp.FilterColumns", "Vp8Dsp.FilterEdge", "Vp8Dsp.FilterRowsV128", "Vp8Dsp.Turn"],
            ["simd Vp8EncDsp.FTransform"] = ["Vp8EncDsp.InPairs", "Vp8EncDsp.get_Counter", "Vp8EncDsp.get_Rotation"],
            ["simd Vp8EncDsp.GetSSE"] = ["Vp8EncDsp.Load4x4", "Vp8EncDsp.Squares"],
            ["simd Vp8EncDsp.ITransform"] = ["Vp8EncDsp.ITransformOneV128", "Vp8EncDsp.Inverse"],
            ["simd Vp8EncDsp.QuantizeBlock"] = ["SimdOps.MultiplyHigh", "Vp8EncDsp.Level"],
            ["simd Vp8EncDsp.TDisto4x4"] = ["Vp8EncDsp.Hadamard", "Vp8EncDsp.LoadBoth", "Vp8EncDsp.Weigh"],
            ["simd Vp8EncDsp.FTransform2"] =
            [
                "Vp8EncDsp.EightOf",
                "Vp8EncDsp.Forward",
                "Vp8EncDsp.Lowers",
                "Vp8EncDsp.Rotated",
                "Vp8EncDsp.Store",
                "Vp8EncDsp.Turn",
                "Vp8EncDsp.Uppers",
            ],
            ["simd Vp8EncDsp.ITransform2"] =
            [
                "Vp8EncDsp.Backward",
                "Vp8EncDsp.BackwardPass",
                "Vp8EncDsp.Clipped",
                "Vp8EncDsp.PutEight",
            ],
            ["simd Vp8EncDsp.TryPair"] = ["Vp8EncDsp.Square", "Vp8EncDsp.Textures", "Vp8EncDsp.TwoRows", "Vp8EncDsp.Weighted"],
            ["simd Vp8LEntropy.CombinedShannonEntropy"] = ["Vp8LEntropy.MaskOf16", "Vp8LEntropy.NonzerosOf16"],
            ["simd Vp8LEntropy.GetEntropyUnrefined"] = ["Vp8LEntropy.ChangesOf16"],
            ["simd Vp8LPredictorEncoder.PredictorSub"] =
            [
                "Vp8LPredictorEncoder.AddSubtract",
                "Vp8LPredictorEncoder.AddSubtractHalf",
                "Vp8LPredictorEncoder.Average",
                "Vp8LPredictorEncoder.Clip",
                "Vp8LPredictorEncoder.Distances",
                "Vp8LPredictorEncoder.Load",
                "Vp8LPredictorEncoder.Select",
            ],
            ["simd Vp8LTransforms.PredictRun"] =
            [
                "Vp8LTransforms.Average",
                "Vp8LTransforms.Clamp",
                "Vp8LTransforms.FromLeftV128",
                "Vp8LTransforms.Half",
                "Vp8LTransforms.LoadPixels",
                "Vp8LTransforms.Nearer",
                "Vp8LTransforms.Predict",
                "Vp8LTransforms.SumV128",
                "Vp8LTransforms.Widen",
            ],
            ["simd Vp8Dsp.SimpleVFilter16"] = ["Vp8Dsp.ClampLanes", "Vp8Dsp.Filter2Lanes", "Vp8Dsp.SimpleLanes"],
            ["simd Vp8Dsp.Transform"] =
            [
                "Vp8Dsp.AddToRow",
                "Vp8Dsp.LoadRow",
                "Vp8Dsp.StoreRow",
                "Vp8Dsp.Mul1Lanes",
                "Vp8Dsp.Mul2Lanes",
                "Vp8Dsp.Transpose",
            ],
            ["simd Vp8Upsampler.UpsampleLinePair"] =
            [
                "Vp8Upsampler.Chroma",
                "Vp8Upsampler.Clip8Lanes",
                "Vp8Upsampler.ByTurns",
                "Vp8Upsampler.LoadEight",
                "Vp8Upsampler.Rgba8",
                "Vp8Upsampler.SixteenPixels",
            ],
            ["simd YCbCrMatrix.Convert"] =
            [
                "YCbCrMatrix.Pixels",
                "YCbCrMatrix.Round",
                "YCbCrMatrix.Vector128Path",
                "YCbCrMatrix.Vector256Path",
            ],
            ["simd CoefficientWriter.InitLevels"] = ["CoefficientWriter.InitLevelsV128"],
            ["simd Quantizer.Quantize"] = ["Quantizer.QuantizeFpV128", "Quantizer.QuantizeFpV256"],
            ["simd Distortion.Hadamard"] =
            [
                "DistortionSimd.Hadamard8x8V128",
                "DistortionSimd.HadamardColumns",
                "DistortionSimd.Turn8x8",
            ],
            ["simd IntraCnnPartition.Predict"] = ["IntraCnnPartition.ConvolveV128", "IntraCnnPartition.ConvolveV256"],
            ["simd CdefSimd.FilterBlock"] =
            [
                "CdefSimd.Constrain",
                "CdefSimd.LoadRows128",
                "CdefSimd.LoadRows256",
                "CdefSimd.StoreRows128",
                "CdefSimd.StoreRows256",
                "CdefSimd.Visible",
            ],
            ["simd YuvToRgb.LoadSamples"] = ["YuvToRgb.Unorm"],
            ["simd YuvToRgb.MatrixRow"] =
            [
                "YuvToRgb.PixelsV128",
                "YuvToRgb.PixelsV256",
                "YuvToRgb.QuantiseV128",
                "YuvToRgb.QuantiseV256",
            ],
            ["simd BlockMath.Quantize"] = ["BlockMath.SumNumbersV128"],
            ["simd ByteKernels.FinishSums"] =
            [
                "KernelMath.ActivateV128",
                "KernelMath.ActivateV256",
                "KernelMath.ActivateV512",
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.GateV128",
                "KernelMath.GateV256",
                "KernelMath.GateV512",
                "KernelMath.GeluTanhV128",
                "KernelMath.GeluTanhV256",
                "KernelMath.GeluTanhV512",
                "KernelMath.GeluV128",
                "KernelMath.GeluV256",
                "KernelMath.GeluV512",
                "KernelMath.SwishV128",
                "KernelMath.SwishV256",
                "KernelMath.SwishV512",
            ],
            ["simd ByteKernels.MultiplyFourRows"] =
            [
                "ByteKernels.MultiplyPanelV128",
                "ByteKernels.SumOfNegativesV128",
                "ByteKernels.SumOfNegativesV256",
                "ByteKernels.SumOfNegativesV512",
            ],
            ["simd ByteKernels.MultiplyRow"] =
            [
                "ByteKernels.MultiplyPanelV128",
                "ByteKernels.SumOfNegativesV128",
                "ByteKernels.SumOfNegativesV256",
                "ByteKernels.SumOfNegativesV512",
            ],
            ["simd FloatKernels.FinishSums"] =
            [
                "KernelMath.ActivateV128",
                "KernelMath.ActivateV256",
                "KernelMath.ActivateV512",
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.GateV128",
                "KernelMath.GateV256",
                "KernelMath.GateV512",
                "KernelMath.GeluTanhV128",
                "KernelMath.GeluTanhV256",
                "KernelMath.GeluTanhV512",
                "KernelMath.GeluV128",
                "KernelMath.GeluV256",
                "KernelMath.GeluV512",
                "KernelMath.SwishV128",
                "KernelMath.SwishV256",
                "KernelMath.SwishV512",
            ],
            ["simd G8Kernels.MultiplyFourRows"] =
            [
                "G8Kernels.MultiplyPanelV128",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "G8Kernels.AddLineV128",
                "G8Kernels.AddLineV256",
                "G8Kernels.AddLineV512",
                "G8Kernels.FinishGroupV128",
                "G8Kernels.FinishGroupV256",
                "G8Kernels.FinishGroupV512",
            ],
            ["simd G8Kernels.MultiplyRow"] =
            [
                "G8Kernels.MultiplyPanelV128",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "G8Kernels.AddLineV128",
                "G8Kernels.AddLineV256",
                "G8Kernels.AddLineV512",
                "G8Kernels.FinishGroupV128",
                "G8Kernels.FinishGroupV256",
                "G8Kernels.FinishGroupV512",
            ],
            ["simd K4Kernels.MultiplyFourRows"] =
            [
                "K4Kernels.MultiplyPanelV128",
                "K4Kernels.AddLineV128",
                "K4Kernels.AddLineV512",
                "K4Kernels.AddTotalV128",
                "K4Kernels.AddTotalV256",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "K4Kernels.FinishBlockV128",
                "K4Kernels.FinishBlockV256",
                "K4Kernels.FinishBlockV512",
                "BlockMath.PairV128",
                "BlockMath.PairV256",
                "BlockMath.PairV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
            ],
            ["simd K4Kernels.MultiplyRow"] =
            [
                "K4Kernels.MultiplyPanelV128",
                "K4Kernels.AddLineV128",
                "K4Kernels.AddLineV512",
                "K4Kernels.AddTotalV128",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "K4Kernels.FinishBlockV128",
                "K4Kernels.FinishBlockV256",
                "K4Kernels.FinishBlockV512",
                "BlockMath.PairV128",
                "BlockMath.PairV256",
                "BlockMath.PairV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
            ],
            ["simd K6Kernels.MultiplyFourRows"] =
            [
                "K6Kernels.MultiplyPanelV128",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "K6Kernels.AddGroupV128",
                "K6Kernels.AddGroupV256",
                "K6Kernels.AddGroupV512",
                "K6Kernels.FinishBlockV128",
                "K6Kernels.FinishBlockV256",
                "K6Kernels.FinishBlockV512",
                "K6Kernels.JoinV128",
                "K6Kernels.JoinV256",
                "K6Kernels.JoinV512",
                "BlockMath.PairV128",
                "BlockMath.PairV256",
                "BlockMath.PairV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
            ],
            ["simd K6Kernels.MultiplyRow"] =
            [
                "K6Kernels.MultiplyPanelV128",
                "BlockMath.MultiplyBytesV128",
                "BlockMath.MultiplyShortsV128",
                "K6Kernels.AddGroupV128",
                "K6Kernels.AddGroupV256",
                "K6Kernels.AddGroupV512",
                "K6Kernels.FinishBlockV128",
                "K6Kernels.FinishBlockV256",
                "K6Kernels.FinishBlockV512",
                "K6Kernels.JoinV128",
                "K6Kernels.JoinV256",
                "K6Kernels.JoinV512",
                "BlockMath.PairV128",
                "BlockMath.PairV256",
                "BlockMath.PairV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
            ],
            ["simd RowKernels.Apply"] =
            [
                "RowKernels.ApplyV128",
                "RowKernels.ApplyV256",
                "RowKernels.ApplyV512",
                "KernelMath.ActivateV128",
                "KernelMath.ActivateV256",
                "KernelMath.ActivateV512",
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.GateV128",
                "KernelMath.GateV256",
                "KernelMath.GateV512",
                "KernelMath.GeluTanhV128",
                "KernelMath.GeluTanhV256",
                "KernelMath.GeluTanhV512",
                "KernelMath.GeluV128",
                "KernelMath.GeluV256",
                "KernelMath.GeluV512",
                "KernelMath.SwishV128",
                "KernelMath.SwishV256",
                "KernelMath.SwishV512",
                "KernelMath.TanhV128",
                "KernelMath.TanhV256",
                "KernelMath.TanhV512",
            ],
            ["simd RowKernels.Normalize"] = ["KernelMath.SumV128", "KernelMath.SumV256", "KernelMath.SumV512"],
            ["simd RowKernels.AddNormalize"] = ["KernelMath.SumV128", "KernelMath.SumV256", "KernelMath.SumV512"],
            ["simd RowKernels.ToHalves"] =
            [
                "KernelMath.StoreQuarterV256",
                "RowKernels.HalfBitsV128",
                "RowKernels.HalfBitsV256",
                "RowKernels.HalfBitsV512",
            ],
            ["simd AttentionKernels.Attend"] =
            [
                "AttentionKernels.AttendRowsV128",
                "AttentionKernels.AttendRowsV256",
                "AttentionKernels.AttendRowsV512",
                "AttentionKernels.LoadV128",
                "AttentionKernels.LoadV256",
                "AttentionKernels.LoadV512",
                "AttentionKernels.SoftmaxV128",
                "AttentionKernels.SoftmaxV256",
                "AttentionKernels.SoftmaxV512",
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
                "KernelMath.StoreQuarterV256",
                "KernelMath.StoreQuarterV512",
                "KernelMath.SumEachV128",
                "KernelMath.SumEachV256",
                "KernelMath.SumEachV512",
                "KernelMath.SumV128",
                "KernelMath.SumV256",
                "KernelMath.SumV512",
            ],
            ["simd AttentionKernels.AttendHalves"] =
            [
                "AttentionKernels.AttendRowsV128",
                "AttentionKernels.AttendRowsV256",
                "AttentionKernels.AttendRowsV512",
                "AttentionKernels.LoadV128",
                "AttentionKernels.LoadV256",
                "AttentionKernels.LoadV512",
                "AttentionKernels.SoftmaxV128",
                "AttentionKernels.SoftmaxV256",
                "AttentionKernels.SoftmaxV512",
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.LoadHalvesV128",
                "KernelMath.LoadHalvesV256",
                "KernelMath.LoadHalvesV512",
                "KernelMath.StoreQuarterV256",
                "KernelMath.StoreQuarterV512",
                "KernelMath.SumEachV128",
                "KernelMath.SumEachV256",
                "KernelMath.SumEachV512",
                "KernelMath.SumV128",
                "KernelMath.SumV256",
                "KernelMath.SumV512",
            ],
            ["simd LogitKernels.LogSum"] =
            [
                "KernelMath.ExpV128",
                "KernelMath.ExpV256",
                "KernelMath.ExpV512",
                "KernelMath.SumV128",
                "KernelMath.SumV256",
                "KernelMath.SumV512",
            ],
        };

    internal static void Register(List<Check> checks)
    {
        RegisterPrimitives(checks);
        RegisterWebP(checks);
        RegisterColorRows(checks);
        RegisterCompositing(checks);
        RegisterDevelopRows(checks);
        RegisterSpatial(checks);
        RegisterDetail(checks);
        RegisterCoarse(checks);
        RegisterResampling(checks);
        RegisterColorTables(checks);
        RegisterAvif(checks);
        RegisterHeif(checks);
        RegisterHevc(checks);
        RegisterHevcEncoder(checks);
        RegisterHevcSaoSearch(checks);
        RegisterDjvu(checks);
        RegisterSelections(checks);
        RegisterVideo(checks);
        RegisterOcr(checks);
        RegisterJpegXl(checks);
        RegisterRaw(checks);
        RegisterJpeg2000(checks);
        RegisterJpegXlEncode(checks);
        RegisterCryptography(checks);
        RegisterInference(checks);
    }
}
