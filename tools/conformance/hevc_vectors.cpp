// HEVC test vectors from HM's own functions on seeded inputs: hevc_vectors <kernel> prints one JSON document,
// {"kernel": k, "hm": "HM-18.0", "cases": [{"in": {...}, "out": {...}}, ...]}, which hevc_vectors.py writes into
// tests/assets/verification/hevc-vectors/<kernel>.json. Sample and coefficient arrays are hex strings of 16-bit two's
// complement values, four digits each, most significant first; byte arrays are hex strings of bytes.
//
// Built by hevc_build.py against the patched HM (patch 4 makes the members it reads reachable through DrVectors).
// Where HM computes a value inside a function that also walks a picture (the deblocking decisions of
// xEdgeFilterLuma and xEdgeFilterChroma), the lines that compute it are copied here unchanged and call HM's own
// edge functions.

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "TLibCommon/CommonDef.h"
#include "TLibCommon/ContextModel.h"
#include "TLibCommon/ContextModel3DBuffer.h"
#include "TLibCommon/ContextTables.h"
#include "TLibCommon/TComBitStream.h"
#include "TLibCommon/TComChromaFormat.h"
#include "TLibCommon/TComLoopFilter.h"
#include "TLibCommon/TComPrediction.h"
#include "TLibCommon/TComRom.h"
#include "TLibCommon/TComSampleAdaptiveOffset.h"
#include "TLibCommon/TComSlice.h"
#include "TLibCommon/TComTrQuant.h"
#include "TLibDecoder/TDecBinCoderCABAC.h"
#include "TLibDecoder/TDecSbac.h"
#include "TLibEncoder/TEncBinCoderCABAC.h"
#include "TLibEncoder/TEncSbac.h"

// TComTrQuant.cpp's inverse transform of one block (both stages), a free function HM declares only there.
Void xITrMxN(Int bitDepth, TCoeff *coeff, TCoeff *block, Int iWidth, Int iHeight, Bool useDST,
             const Int maxLog2TrDynamicRange);

// TComLoopFilter.cpp line 53 defines it in that file only.
#define DEFAULT_INTRA_TC_OFFSET 2

namespace
{
const int MAX_LOG2_TR_DYNAMIC_RANGE = 15;

struct Random
{
  uint64_t state;
  explicit Random(uint64_t seed) : state(seed) {}
  uint64_t next()
  {
    uint64_t z = (state += 0x9E3779B97F4A7C15ULL);
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ULL;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBULL;
    return z ^ (z >> 31);
  }
  int below(int n) { return (int)(next() % (uint64_t)n); }
  int range(int lo, int hi) { return lo + below(hi - lo + 1); }
  bool chance(int percent) { return below(100) < percent; }
};

std::string hex16(const std::vector<int> &values)
{
  std::string out;
  char buffer[8];
  for (int v : values)
  {
    snprintf(buffer, sizeof buffer, "%04x", (unsigned)(uint16_t)(int16_t)v);
    out += buffer;
  }
  return out;
}

std::string hexBytes(const uint8_t *data, size_t length)
{
  std::string out;
  char buffer[4];
  for (size_t i = 0; i < length; i++)
  {
    snprintf(buffer, sizeof buffer, "%02x", data[i]);
    out += buffer;
  }
  return out;
}

std::string ints(const std::vector<int> &values)
{
  std::string out = "[";
  for (size_t i = 0; i < values.size(); i++)
  {
    out += (i ? ", " : "") + std::to_string(values[i]);
  }
  return out + "]";
}

struct Output
{
  std::vector<std::string> cases;
  void add(const std::string &in, const std::string &out) { cases.push_back("{\"in\": {" + in + "}, \"out\": {" + out + "}}"); }
  void print(const char *kernel)
  {
    printf("{\"kernel\": \"%s\", \"hm\": \"HM-18.0\", \"cases\": [\n", kernel);
    for (size_t i = 0; i < cases.size(); i++)
    {
      printf("%s%s\n", cases[i].c_str(), i + 1 < cases.size() ? "," : "");
    }
    printf("]}\n");
  }
};

std::string field(const char *name, int value) { return std::string("\"") + name + "\": " + std::to_string(value); }
std::string field(const char *name, const std::string &text) { return std::string("\"") + name + "\": \"" + text + "\""; }
std::string jsonList(const char *name, const std::vector<int> &values) { return std::string("\"") + name + "\": " + ints(values); }

[[noreturn]] void fail(const char *what)
{
  fprintf(stderr, "hevc_vectors: %s\n", what);
  exit(1);
}
} // namespace

struct DrVectors
{
  // ---- Inverse transforms: DCT 4 to 32 and the 4x4 DST, both stages, through xITrMxN. ----
  static void transform(Output &output)
  {
    Random random(0x48455643ULL);
    const int sizes[] = {4, 4, 8, 16, 32};
    for (int s = 0; s < 5; s++)
    {
      const int size = sizes[s];
      const bool dst = s == 0;
      for (int depth = 8; depth <= 10; depth += 2)
      {
        const int count = size <= 8 ? 40 : size == 16 ? 24 : 12;
        for (int k = 0; k < count; k++)
        {
          std::vector<int> coefficients(size * size, 0);
          const int kind = k % 5;
          if (kind == 0 && size <= 8)
          {
            coefficients[random.below(size * size)] = random.chance(50) ? 64 : -64;
          }
          else if (kind <= 1)
          {
            for (int n = random.range(1, 6); n > 0; n--)
            {
              const int x = random.below(std::min(size, 8)), y = random.below(std::min(size, 8));
              coefficients[y * size + x] = random.range(-64, 64);
            }
          }
          else if (kind == 2)
          {
            for (int &c : coefficients)
            {
              c = random.chance(40) ? random.range(-1024, 1024) : 0;
            }
          }
          else if (kind == 3)
          {
            for (int &c : coefficients)
            {
              c = random.chance(70) ? random.range(-32768, 32767) : 0;
            }
          }
          else
          {
            for (int &c : coefficients)
            {
              c = random.chance(50) ? (random.chance(50) ? -32768 : 32767) : random.range(-4096, 4096);
            }
          }
          std::vector<TCoeff> in(coefficients.begin(), coefficients.end()), block(size * size);
          xITrMxN(depth, in.data(), block.data(), size, size, dst, MAX_LOG2_TR_DYNAMIC_RANGE);
          std::vector<int> residual(block.begin(), block.end());
          output.add(field("size", size) + ", " + field("dst", dst ? 1 : 0) + ", " + field("depth", depth) + ", " +
                         field("coefficients", hex16(coefficients)),
                     field("residual", hex16(residual)));
        }
      }
    }
  }

  // ---- Dequantization with scaling lists off (flat 16), the default lists and explicit lists. ----
  static void dequant(Output &output)
  {
    Random random(0x44455155ULL);
    TComTrQuant trQuant;
    for (int k = 0; k < 360; k++)
    {
      const int log2Size = 2 + k % 4;
      const int sizeId = log2Size - 2;
      const int depth = (k / 4) % 2 ? 10 : 8;
      const int qpBdOffset = 6 * (depth - 8);
      const int mode = (k / 8) % 3; // 0 scaling lists off, 1 default lists, 2 explicit lists
      int listId = random.below(6);
      if (sizeId == 3)
      {
        listId = random.chance(50) ? 0 : 3;
      }
      const int qp = random.range(0, 51 + qpBdOffset);
      TComScalingList scalingList;
      std::vector<int> matrix;
      int dc = 16;
      if (mode == 1)
      {
        scalingList.setDefaultScalingList();
      }
      if (mode == 2)
      {
        for (int size = 0; size < SCALING_LIST_SIZE_NUM; size++)
        {
          for (int list = 0; list < SCALING_LIST_NUM; list++)
          {
            const int coefficients = std::min(MAX_MATRIX_COEF_NUM, (int)g_scalingListSize[size]);
            Int *address = scalingList.getScalingListAddress(size, list);
            for (int i = 0; i < coefficients; i++)
            {
              address[i] = random.chance(10) ? random.range(1, 255) : random.range(4, 64);
            }
            scalingList.setScalingListDC(size, list, random.range(1, 255));
          }
        }
      }
      if (mode != 0)
      {
        const int coefficients = std::min(MAX_MATRIX_COEF_NUM, (int)g_scalingListSize[sizeId]);
        const Int *address = scalingList.getScalingListAddress(sizeId, listId);
        matrix.assign(address, address + coefficients);
        dc = sizeId >= 2 ? (int)scalingList.getScalingListDC(sizeId, listId) : 0;
        trQuant.setScalingListDec(scalingList);
      }
      const int samples = 1 << (2 * log2Size);
      std::vector<int> levels(samples, 0);
      for (int &level : levels)
      {
        const int pick = random.below(100);
        level = pick < 50 ? 0 : pick < 85 ? random.range(-40, 40) : pick < 95 ? random.range(-32768, 32767)
                                                                              : (random.chance(50) ? -32768 : 32767);
      }
      std::vector<TCoeff> in(levels.begin(), levels.end()), out(samples);
      const QpParam qpParam(qp - qpBdOffset, CHANNEL_TYPE_LUMA, qpBdOffset, 0, CHROMA_420);
      trQuant.xDeQuantBlock(in.data(), out.data(), samples, log2Size, depth, MAX_LOG2_TR_DYNAMIC_RANGE, mode != 0,
                            listId, false, qpParam);
      std::vector<int> scaled(out.begin(), out.end());
      output.add(field("log2Size", log2Size) + ", " + field("depth", depth) + ", " + field("qp", qp) + ", " +
                     field("scaling", mode) + ", " + field("listId", listId) + ", " + jsonList("matrix", matrix) + ", " +
                     field("dc", dc) + ", " + field("levels", hex16(levels)),
                 field("coefficients", hex16(scaled)));
    }
  }

  // ---- Intra prediction: the 35 modes at each size, luma (edge filters on) and chroma, from given references. ----
  static void intra(Output &output)
  {
    Random random(0x494E5452ULL);
    TComPrediction prediction;
    const int sizes[] = {4, 8, 16, 32};
    for (int channel = 0; channel < 2; channel++)
    {
      for (int s = 0; s < (channel ? 3 : 4); s++)
      {
        const int size = sizes[s];
        for (int mode = 0; mode < 35; mode++)
        {
          for (int depth = 8; depth <= 10; depth += 2)
          {
            const int maximum = (1 << depth) - 1;
            // HM's reference buffer: row 0 holds the corner then 2N above; column 0 below it holds 2N left.
            const int stride = 2 * size + 1;
            std::vector<Pel> buffer(stride * stride, 0);
            std::vector<int> above(2 * size), left(2 * size);
            int corner;
            const bool smooth = random.chance(50);
            int base = random.range(0, maximum);
            corner = base;
            for (int i = 0; i < 2 * size; i++)
            {
              above[i] = smooth ? Clip3(0, maximum, base + i * random.range(-2, 2)) : random.range(0, maximum);
              left[i] = smooth ? Clip3(0, maximum, base + i * random.range(-2, 2)) : random.range(0, maximum);
            }
            buffer[0] = corner;
            for (int i = 0; i < 2 * size; i++)
            {
              buffer[1 + i] = above[i];
              buffer[(1 + i) * stride] = left[i];
            }
            std::vector<Pel> predicted(size * size, 0);
            const Pel *source = buffer.data() + stride + 1;
            const ChannelType channelType = channel ? CHANNEL_TYPE_CHROMA : CHANNEL_TYPE_LUMA;
            if (mode == PLANAR_IDX)
            {
              prediction.xPredIntraPlanar(source, stride, predicted.data(), size, size, size);
            }
            else
            {
              prediction.xPredIntraAng(depth, source, stride, predicted.data(), size, size, size, channelType, mode, true);
              if (mode == DC_IDX)
              {
                prediction.xDCPredFiltering(source, stride, predicted.data(), size, size, size, channelType);
              }
            }
            output.add(field("size", size) + ", " + field("chroma", channel) + ", " + field("mode", mode) + ", " +
                           field("depth", depth) + ", " + field("corner", corner) + ", " +
                           field("above", hex16(above)) + ", " + field("left", hex16(left)),
                       field("predicted", hex16(std::vector<int>(predicted.begin(), predicted.end()))));
          }
        }
      }
    }
  }

  // ---- Deblocking of one luma edge segment: four lines of p3..p0 q0..q3, as xEdgeFilterLuma filters them. ----
  static void deblockLuma(Output &output)
  {
    Random random(0x44424C4BULL);
    TComLoopFilter filter;
    for (int k = 0; k < 1200; k++)
    {
      const int depth = k % 2 ? 10 : 8;
      const int maximum = (1 << depth) - 1;
      const int bs = random.chance(50) ? 2 : 1;
      const int qpBdOffset = 6 * (depth - 8);
      const int qpP = random.range(-qpBdOffset, 51), qpQ = random.range(-qpBdOffset, 51);
      const int betaOffsetDiv2 = random.chance(60) ? 0 : random.range(-6, 6);
      const int tcOffsetDiv2 = random.chance(60) ? 0 : random.range(-6, 6);
      const bool noP = random.chance(8), noQ = random.chance(8);
      std::vector<Pel> lines(4 * 8);
      const int base = random.range(0, maximum);
      const int step = random.chance(30) ? 0 : random.range(-(maximum / 8), maximum / 8);
      const int noise = random.chance(50) ? 0 : random.range(0, random.chance(70) ? 2 << (depth - 8) : maximum / 4);
      const int slope = random.range(-3, 3) << (depth - 8);
      for (int line = 0; line < 4; line++)
      {
        for (int i = 0; i < 8; i++)
        {
          lines[line * 8 + i] = Clip3(0, maximum, base + slope * i + (i >= 4 ? step : 0) + random.range(-noise, noise));
        }
      }
      std::vector<int> input(lines.begin(), lines.end());

      // xEdgeFilterLuma, with iOffset 1 across the edge and iSrcStep 8 between lines, q0 at column 4.
      Pel *piTmpSrc = lines.data() + 4;
      const Int iOffset = 1;
      const Int iSrcStep = 8;
      const Int iBitdepthScale = 1 << (depth - 8);
      const Int iQP = (qpP + qpQ + 1) >> 1;
      const UInt uiBs = bs;
      Int iIndexTC = Clip3(0, MAX_QP+DEFAULT_INTRA_TC_OFFSET, Int(iQP + DEFAULT_INTRA_TC_OFFSET*(uiBs-1) + (tcOffsetDiv2 << 1)));
      Int iIndexB = Clip3(0, MAX_QP, iQP + (betaOffsetDiv2 << 1));
      Int iTc =  TComLoopFilter::sm_tcTable[iIndexTC]*iBitdepthScale;
      Int iBeta = TComLoopFilter::sm_betaTable[iIndexB]*iBitdepthScale;
      Int iSideThreshold = (iBeta+(iBeta>>1))>>3;
      Int iThrCut = iTc*10;
      Int dp0 = filter.xCalcDP( piTmpSrc+iSrcStep*0, iOffset);
      Int dq0 = filter.xCalcDQ( piTmpSrc+iSrcStep*0, iOffset);
      Int dp3 = filter.xCalcDP( piTmpSrc+iSrcStep*3, iOffset);
      Int dq3 = filter.xCalcDQ( piTmpSrc+iSrcStep*3, iOffset);
      Int d0 = dp0 + dq0;
      Int d3 = dp3 + dq3;
      Int dp = dp0 + dp3;
      Int dq = dq0 + dq3;
      Int d =  d0 + d3;
      int decision = 0, filterP = 0, filterQ = 0;
      if (d < iBeta)
      {
        Bool bFilterP = (dp < iSideThreshold);
        Bool bFilterQ = (dq < iSideThreshold);
        Bool sw =  filter.xUseStrongFiltering( iOffset, 2*d0, iBeta, iTc, piTmpSrc+iSrcStep*0)
        && filter.xUseStrongFiltering( iOffset, 2*d3, iBeta, iTc, piTmpSrc+iSrcStep*3);
        for ( Int i = 0; i < DEBLOCK_SMALLEST_BLOCK/2; i++)
        {
          filter.xPelFilterLuma( piTmpSrc+iSrcStep*i, iOffset, iTc, sw, noP, noQ, iThrCut, bFilterP, bFilterQ, depth);
        }
        decision = sw ? 2 : 1;
        filterP = bFilterP;
        filterQ = bFilterQ;
      }
      output.add(field("depth", depth) + ", " + field("bs", bs) + ", " + field("qpP", qpP) + ", " +
                     field("qpQ", qpQ) + ", " + field("betaOffsetDiv2", betaOffsetDiv2) + ", " +
                     field("tcOffsetDiv2", tcOffsetDiv2) + ", " + field("noFilterP", noP) + ", " +
                     field("noFilterQ", noQ) + ", " + field("samples", hex16(input)),
                 field("beta", iBeta) + ", " + field("tc", iTc) + ", " + field("decision", decision) + ", " +
                     field("filterP", filterP) + ", " + field("filterQ", filterQ) + ", " +
                     field("samples", hex16(std::vector<int>(lines.begin(), lines.end()))));
    }
  }

  // ---- Deblocking of one chroma edge segment (4:2:0, bS 2): four lines of p1 p0 q0 q1, as xEdgeFilterChroma. ----
  static void deblockChroma(Output &output)
  {
    Random random(0x4442434DULL);
    TComLoopFilter filter;
    for (int k = 0; k < 600; k++)
    {
      const int depth = k % 2 ? 10 : 8;
      const int maximum = (1 << depth) - 1;
      const int qpBdOffset = 6 * (depth - 8);
      const int qpP = random.range(-qpBdOffset, 51), qpQ = random.range(-qpBdOffset, 51);
      const int chromaQPOffset = random.chance(50) ? 0 : random.range(-12, 12);
      const int tcOffsetDiv2 = random.chance(60) ? 0 : random.range(-6, 6);
      const bool noP = random.chance(8), noQ = random.chance(8);
      std::vector<Pel> lines(4 * 4);
      const int base = random.range(0, maximum);
      const int step = random.range(-(maximum / 6), maximum / 6);
      const int noise = random.chance(50) ? 0 : random.range(0, maximum / 16);
      for (int line = 0; line < 4; line++)
      {
        for (int i = 0; i < 4; i++)
        {
          lines[line * 4 + i] = Clip3(0, maximum, base + (i >= 2 ? step : 0) + random.range(-noise, noise));
        }
      }
      std::vector<int> input(lines.begin(), lines.end());

      // xEdgeFilterChroma's QP and tc derivation for 4:2:0, then xPelFilterChroma on each line.
      const UChar ucBS = 2;
      Int iQP = ((qpP + qpQ + 1) >> 1) + chromaQPOffset;
      if (iQP >= chromaQPMappingTableSize)
      {
        iQP -=6;
      }
      else if (iQP >= 0 )
      {
        iQP = getScaledChromaQP(iQP, CHROMA_420);
      }
      const Int iBitdepthScale = 1 << (depth - 8);
      Int iIndexTC = Clip3(0, MAX_QP+DEFAULT_INTRA_TC_OFFSET, iQP + DEFAULT_INTRA_TC_OFFSET*(ucBS - 1) + (tcOffsetDiv2 << 1));
      Int iTc =  TComLoopFilter::sm_tcTable[iIndexTC]*iBitdepthScale;
      for (Int line = 0; line < 4; line++)
      {
        filter.xPelFilterChroma(lines.data() + line * 4 + 2, 1, iTc, noP, noQ, depth);
      }
      output.add(field("depth", depth) + ", " + field("qpP", qpP) + ", " + field("qpQ", qpQ) + ", " +
                     field("chromaQpOffset", chromaQPOffset) + ", " + field("tcOffsetDiv2", tcOffsetDiv2) + ", " +
                     field("noFilterP", noP) + ", " + field("noFilterQ", noQ) + ", " + field("samples", hex16(input)),
                 field("qpC", iQP) + ", " + field("tc", iTc) + ", " +
                     field("samples", hex16(std::vector<int>(lines.begin(), lines.end()))));
    }
  }

  // ---- SAO on one block: edge offset classes 0-3 and band offset, with each neighbour's availability. ----
  static void sao(Output &output)
  {
    Random random(0x53414F00ULL);
    TComSampleAdaptiveOffset filter;
    filter.create(64, 64, CHROMA_420, 64, 64, 4, 0, 0);
    for (int k = 0; k < 400; k++)
    {
      const int depth = k % 2 ? 10 : 8;
      const int maximum = (1 << depth) - 1;
      const int width = random.chance(50) ? 16 : random.range(4, 24);
      const int height = random.chance(50) ? 16 : random.range(4, 24);
      const int type = random.below(5); // SAO_TYPE_EO_0..SAO_TYPE_EO_135, then SAO_TYPE_BO
      const int bound = (1 << (std::min(depth, 10) - 5)) - 1;
      Int offsets[MAX_NUM_SAO_CLASSES] = {0};
      int bandPosition = 0;
      if (type == SAO_TYPE_BO)
      {
        bandPosition = random.below(32);
        for (int i = 0; i < 4; i++)
        {
          offsets[(bandPosition + i) % NUM_SAO_BO_CLASSES] = random.range(-bound, bound);
        }
      }
      else
      {
        offsets[SAO_CLASS_EO_FULL_VALLEY] = random.range(0, bound);
        offsets[SAO_CLASS_EO_HALF_VALLEY] = random.range(0, bound);
        offsets[SAO_CLASS_EO_HALF_PEAK] = -random.range(0, bound);
        offsets[SAO_CLASS_EO_FULL_PEAK] = -random.range(0, bound);
      }
      Bool available[8];
      for (Bool &a : available)
      {
        a = random.chance(70);
      }
      // The block with a one-sample border: rows and columns 0 and width+1 are the neighbours.
      const int stride = width + 2;
      std::vector<Pel> source(stride * (height + 2)), result(stride * (height + 2));
      const bool flat = random.chance(40);
      const int base = random.range(0, maximum);
      for (Pel &sample : source)
      {
        sample = flat ? Clip3(0, maximum, base + random.range(-3, 3)) : random.range(0, maximum);
      }
      result = source;
      filter.offsetBlock(depth, type, offsets, source.data() + stride + 1, result.data() + stride + 1, stride, stride,
                         width, height, available[0], available[1], available[2], available[3], available[4],
                         available[5], available[6], available[7]);
      std::vector<int> inner;
      for (int y = 0; y < height; y++)
      {
        for (int x = 0; x < width; x++)
        {
          inner.push_back(result[(y + 1) * stride + x + 1]);
        }
      }
      std::vector<int> offsetList(offsets, offsets + (type == SAO_TYPE_BO ? NUM_SAO_BO_CLASSES : NUM_SAO_EO_CLASSES));
      std::vector<int> availableList(available, available + 8);
      output.add(field("depth", depth) + ", " + field("width", width) + ", " + field("height", height) + ", " +
                     field("type", type) + ", " + field("bandPosition", bandPosition) + ", " +
                     jsonList("offsets", offsetList) + ", " + jsonList("available", availableList) + ", " +
                     field("samples", hex16(std::vector<int>(source.begin(), source.end()))),
                 field("samples", hex16(inner)));
    }
  }

  // ---- CABAC context initialization: each initValue at each slice QP from -12 to 51 (HM clips to 0..51). ----
  static void cabacInit(Output &output)
  {
    for (int initValue = 0; initValue < 256; initValue++)
    {
      std::vector<uint8_t> states;
      for (int qp = -12; qp <= 51; qp++)
      {
        ContextModel context;
        context.init(qp, initValue);
        states.push_back((uint8_t)(context.getState() << 1 | context.getMps()));
      }
      output.add(field("initValue", initValue) + ", " + field("qpFrom", -12),
                 field("states", hexBytes(states.data(), states.size())));
    }
  }

  // The bytes of a slice's data after the encoder's last bin: finish, then rbsp_slice_segment_trailing_bits.
  static std::vector<uint8_t> finish(TEncBinCABAC &encoder, TComOutputBitstream &bitstream)
  {
    encoder.finish();
    bitstream.writeByteAlignment();
    return std::vector<uint8_t>(bitstream.getByteStream(), bitstream.getByteStream() + bitstream.getByteStreamLength());
  }

  // ---- The CABAC engine: regular bins on up to eight contexts, bypass bins and terminating bins. ----
  static void cabac(Output &output)
  {
    Random random(0x43414241ULL);
    for (int k = 0; k < 160; k++)
    {
      const int contexts = random.range(1, 8);
      const int qp = random.range(0, 51);
      std::vector<int> initValues;
      std::vector<ContextModel> encoding(contexts), decoding(contexts);
      for (int c = 0; c < contexts; c++)
      {
        initValues.push_back(random.chance(20) ? random.range(0, 255) : 154 + random.range(-60, 60));
        encoding[c].init(qp, initValues[c]);
        decoding[c].init(qp, initValues[c]);
      }
      const int count = k < 20 ? random.range(1, 40) : random.range(200, 4000);
      // ops: one byte per bin, 0-7 a regular bin of that context, 8 a bypass bin, 9 a terminating bin; the last is a
      // terminating bin of value 1.
      std::vector<uint8_t> ops;
      std::string bins;
      TComOutputBitstream bitstream;
      TEncBinCABAC encoder;
      encoder.init(&bitstream);
      encoder.start();
      const int bypassShare = random.range(0, 60);
      for (int i = 0; i < count; i++)
      {
        int op;
        UInt bin;
        const int pick = random.below(100);
        if (i == count - 1)
        {
          op = 9;
          bin = 1;
          encoder.encodeBinTrm(bin);
        }
        else if (pick < 2)
        {
          op = 9;
          bin = 0;
          encoder.encodeBinTrm(bin);
        }
        else if (pick < 2 + bypassShare)
        {
          op = 8;
          bin = random.below(2);
          encoder.encodeBinEP(bin);
        }
        else
        {
          op = random.below(contexts);
          // Draw the bin near the context's own probability, so long runs of the likely symbol occur.
          const int state = encoding[op].getState();
          bin = random.below(64) < state ? encoding[op].getMps() : (random.chance(50) ? 1 : 0);
          encoder.encodeBin(bin, encoding[op]);
        }
        ops.push_back((uint8_t)op);
        bins += bin ? '1' : '0';
      }
      const std::vector<uint8_t> bytes = finish(encoder, bitstream);

      TComInputBitstream input;
      input.getFifo() = bytes;
      input.resetToStart();
      TDecBinCABAC decoder;
      decoder.init(&input);
      decoder.start();
      for (size_t i = 0; i < ops.size(); i++)
      {
        UInt bin;
        if (ops[i] == 9)
        {
          decoder.decodeBinTrm(bin);
        }
        else if (ops[i] == 8)
        {
          decoder.decodeBinEP(bin);
        }
        else
        {
          decoder.decodeBin(bin, decoding[ops[i]]);
        }
        if ((char)('0' + bin) != bins[i])
        {
          fail("cabac: HM's decoder does not read back the bins its encoder wrote");
        }
      }
      std::vector<uint8_t> states;
      for (ContextModel &context : decoding)
      {
        states.push_back((uint8_t)(context.getState() << 1 | context.getMps()));
      }
      output.add(field("qp", qp) + ", " + jsonList("initValues", initValues) + ", " +
                     field("ops", hexBytes(ops.data(), ops.size())) + ", " + field("bytes", hexBytes(bytes.data(), bytes.size())),
                 field("bins", bins) + ", " + field("states", hexBytes(states.data(), states.size())));
    }
  }

  // ---- Binarizations, each written by TEncSbac and read back by TDecSbac: truncated unary on contexts (as
  // cu_qp_delta_abs's prefix), k-th order Exp-Golomb bypass (its suffix), coeff_abs_level_remaining and the last
  // significant position. Each case is a run of values followed by a terminating bin of value 1. ----
  static void binarization(Output &output)
  {
    Random random(0x42494E41ULL);
    const char *kinds[] = {"unary-max", "exp-golomb", "coeff-remain", "last-position"};
    for (int k = 0; k < 240; k++)
    {
      const int kind = k % 4;
      const int qp = random.range(0, 51);
      TComOutputBitstream bitstream;
      TEncBinCABAC encoderBins;
      encoderBins.init(&bitstream);
      encoderBins.start();
      TEncSbac encoder;
      encoder.init(&encoderBins);
      std::vector<int> values;
      std::string parameters;
      // unary-max: the cu_qp_delta_abs contexts, offset 1, a maximum from 1 to 8
      ContextModel unaryEncoding[2], unaryDecoding[2];
      const int unaryInit[2] = {random.range(0, 255), random.range(0, 255)};
      const int maximum = random.range(1, 8);
      const int order = random.range(0, 4);
      const int rice = random.range(0, 4);
      const int log2Size = random.range(2, 5);
      const int chroma = log2Size < 5 && random.chance(40) ? 1 : 0;
      const int scan = log2Size <= 3 ? random.below(3) : 0;
      const ComponentID component = chroma ? COMPONENT_Cb : COMPONENT_Y;
      for (int c = 0; c < 2; c++)
      {
        unaryEncoding[c].init(qp, unaryInit[c]);
        unaryDecoding[c].init(qp, unaryInit[c]);
      }
      encoder.m_cCuCtxLastX.initBuffer(I_SLICE, qp, (UChar *)INIT_LAST);
      encoder.m_cCuCtxLastY.initBuffer(I_SLICE, qp, (UChar *)INIT_LAST);
      const int count = random.range(1, 300);
      for (int i = 0; i < count; i++)
      {
        if (kind == 0)
        {
          const int value = random.range(0, maximum);
          encoder.xWriteUnaryMaxSymbol(value, unaryEncoding, 1, maximum);
          values.push_back(value);
        }
        else if (kind == 1)
        {
          const int value = random.chance(80) ? random.range(0, 40) : random.range(0, 1 << 16);
          encoder.xWriteEpExGolomb(value, order);
          values.push_back(value);
        }
        else if (kind == 2)
        {
          const int value = random.chance(70) ? random.range(0, 3 << rice) : random.chance(80) ? random.range(0, 4096)
                                                                                               : random.range(0, 32767);
          UInt parameter = rice;
          encoder.xWriteCoefRemainExGolomb(value, parameter, false, MAX_LOG2_TR_DYNAMIC_RANGE);
          values.push_back(value);
        }
        else
        {
          const int size = 1 << log2Size;
          const int x = random.below(size), y = random.below(size);
          encoder.codeLastSignificantXY(x, y, size, size, component, scan);
          values.push_back(x);
          values.push_back(y);
        }
      }
      encoderBins.encodeBinTrm(1);
      const std::vector<uint8_t> bytes = finish(encoderBins, bitstream);

      TComInputBitstream input;
      input.getFifo() = bytes;
      input.resetToStart();
      TDecBinCABAC decoderBins;
      decoderBins.init(&input);
      decoderBins.start();
      TDecSbac decoder;
      decoder.init(&decoderBins);
      decoder.m_cCuCtxLastX.initBuffer(I_SLICE, qp, (UChar *)INIT_LAST);
      decoder.m_cCuCtxLastY.initBuffer(I_SLICE, qp, (UChar *)INIT_LAST);
      std::vector<int> read;
      for (int i = 0; i < count; i++)
      {
        UInt value = 0, second = 0;
        if (kind == 0)
        {
          decoder.xReadUnaryMaxSymbol(value, unaryDecoding, 1, maximum);
        }
        else if (kind == 1)
        {
          decoder.xReadEpExGolomb(value, order);
        }
        else if (kind == 2)
        {
          UInt parameter = rice;
          decoder.xReadCoefRemainExGolomb(value, parameter, false, MAX_LOG2_TR_DYNAMIC_RANGE);
        }
        else
        {
          decoder.parseLastSignificantXY(value, second, 1 << log2Size, 1 << log2Size, component, scan);
        }
        read.push_back((int)value);
        if (kind == 3)
        {
          read.push_back((int)second);
        }
      }
      UInt last;
      decoderBins.decodeBinTrm(last);
      if (read != values || last != 1)
      {
        fail("binarization: HM's decoder does not read back the values its encoder wrote");
      }
      if (kind == 0)
      {
        parameters = jsonList("initValues", std::vector<int>(unaryInit, unaryInit + 2)) + ", " + field("maximum", maximum);
      }
      else if (kind == 1)
      {
        parameters = field("order", order);
      }
      else if (kind == 2)
      {
        parameters = field("rice", rice);
      }
      else
      {
        parameters = field("log2Size", log2Size) + ", " + field("chroma", chroma) + ", " + field("scan", scan);
      }
      output.add(field("kind", std::string(kinds[kind])) + ", " + field("qp", qp) + ", " + parameters + ", " +
                     field("bytes", hexBytes(bytes.data(), bytes.size())),
                 jsonList("values", values));
    }
  }
};

int main(int argc, char **argv)
{
  if (argc != 2)
  {
    fail("usage: hevc_vectors <kernel>");
  }
  initROM();
  const std::string kernel = argv[1];
  Output output;
  if (kernel == "transform")
  {
    DrVectors::transform(output);
  }
  else if (kernel == "dequant")
  {
    DrVectors::dequant(output);
  }
  else if (kernel == "intra")
  {
    DrVectors::intra(output);
  }
  else if (kernel == "deblock-luma")
  {
    DrVectors::deblockLuma(output);
  }
  else if (kernel == "deblock-chroma")
  {
    DrVectors::deblockChroma(output);
  }
  else if (kernel == "sao")
  {
    DrVectors::sao(output);
  }
  else if (kernel == "cabac-init")
  {
    DrVectors::cabacInit(output);
  }
  else if (kernel == "cabac")
  {
    DrVectors::cabac(output);
  }
  else if (kernel == "binarization")
  {
    DrVectors::binarization(output);
  }
  else
  {
    fail(("unknown kernel " + kernel).c_str());
  }
  output.print(kernel.c_str());
  destroyROM();
  return 0;
}
