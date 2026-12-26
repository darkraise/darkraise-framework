// Encodes or decodes one image with the libjxl 0.11.2 that tools/conformance/jxl_encode_build.py builds: a fixed AVX2
// target, no fused multiply-add, no approximate reciprocal, the mathematics below and no threads, so two runs write the
// same bytes on every x86-64-v3 host. With DARKRAISE_JXL_TRACE set, the library also writes an encode's stages to that
// file (jxl_encode_patches).
//
//   jxl_trace INPUT OUTPUT.jxl [--distance D] [--effort E] [--icc PROFILE] [--set ID=VALUE]...
//   jxl_trace --decode INPUT.jxl OUTPUT.ppm
//
// INPUT is a binary PGM, PPM or PAM (8 or 16 bits, GRAYSCALE, RGB and their _ALPHA forms), or a JPEG, which is
// recompressed without loss. --distance 0 is lossless. --icc gives the picture's colours; without it they are sRGB.
// The level is the one libjxl finds necessary. --set passes a JxlEncoderFrameSettingId. Patches, dots, noise
// and the streaming mode are off unless --set turns them on, because Darkraise's encoder has none of them.
// --decode writes the colours of an image without a profile of its own as 8-bit RGB.

#include <jxl/decode.h>
#include <jxl/encode.h>

#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>
#include <utility>
#include <vector>

// The single precision functions the library calls, in place of the C library's: glibc's versions differ in the last bit
// (its 2.41 has another log1pf than its 2.39). Rounded from double precision, whose own last bit is far below theirs.
extern "C" {
float cbrtf(float x) noexcept { return static_cast<float>(cbrt(static_cast<double>(x))); }
float hypotf(float x, float y) noexcept { return static_cast<float>(hypot(static_cast<double>(x), static_cast<double>(y))); }
float log1pf(float x) noexcept { return static_cast<float>(log1p(static_cast<double>(x))); }
float log2f(float x) noexcept { return static_cast<float>(log2(static_cast<double>(x))); }
float logf(float x) noexcept { return static_cast<float>(log(static_cast<double>(x))); }
float powf(float x, float y) noexcept { return static_cast<float>(pow(static_cast<double>(x), static_cast<double>(y))); }
}

namespace {

[[noreturn]] void Fail(const std::string& what) {
  std::fprintf(stderr, "jxl_trace: %s\n", what.c_str());
  std::exit(1);
}

void Check(JxlEncoderStatus status, const char* call) {
  if (status != JXL_ENC_SUCCESS) Fail(std::string(call) + " failed");
}

std::vector<uint8_t> ReadFile(const std::string& path) {
  std::ifstream input(path, std::ios::binary);
  return {std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
}

struct Picture {
  uint32_t width = 0, height = 0, channels = 0, bits = 0;
  std::vector<uint8_t> samples;  // Big-endian when bits is over 8.
};

Picture ReadPnm(const std::vector<uint8_t>& file) {
  Picture picture;
  size_t pos = 2;
  uint32_t maxval = 0;
  auto word = [&] {
    while (pos < file.size() && (std::isspace(file[pos]) || file[pos] == '#')) {
      if (file[pos] == '#') {
        while (pos < file.size() && file[pos] != '\n') pos++;
      } else {
        pos++;
      }
    }
    std::string text;
    while (pos < file.size() && !std::isspace(file[pos])) text += static_cast<char>(file[pos++]);
    return text;
  };
  if (file[1] == '7') {
    for (std::string key = word(); key != "ENDHDR"; key = word()) {
      if (key == "WIDTH") picture.width = std::stoul(word());
      else if (key == "HEIGHT") picture.height = std::stoul(word());
      else if (key == "DEPTH") picture.channels = std::stoul(word());
      else if (key == "MAXVAL") maxval = std::stoul(word());
      else if (key == "TUPLTYPE") word();
      else Fail("a PAM header line is unknown: " + key);
    }
  } else {
    picture.channels = file[1] == '5' ? 1 : 3;
    picture.width = std::stoul(word());
    picture.height = std::stoul(word());
    maxval = std::stoul(word());
  }
  pos++;
  if (maxval != 255 && maxval != 65535) Fail("maxval must be 255 or 65535");
  picture.bits = maxval == 255 ? 8 : 16;
  const size_t bytes = size_t{picture.width} * picture.height * picture.channels * (picture.bits / 8);
  if (file.size() < pos + bytes) Fail("the input is cut short");
  picture.samples.assign(file.begin() + pos, file.begin() + pos + bytes);
  return picture;
}

int Decode(const std::string& input, const std::string& output) {
  const std::vector<uint8_t> file = ReadFile(input);
  const JxlPixelFormat format = {3, JXL_TYPE_UINT8, JXL_NATIVE_ENDIAN, 0};
  JxlDecoder* decoder = JxlDecoderCreate(nullptr);
  JxlBasicInfo info;
  std::vector<uint8_t> samples;
  if (JxlDecoderSubscribeEvents(decoder, JXL_DEC_BASIC_INFO | JXL_DEC_FULL_IMAGE) != JXL_DEC_SUCCESS ||
      JxlDecoderSetInput(decoder, file.data(), file.size()) != JXL_DEC_SUCCESS) {
    Fail("the decoder does not start");
  }
  JxlDecoderCloseInput(decoder);
  for (;;) {
    const JxlDecoderStatus status = JxlDecoderProcessInput(decoder);
    if (status == JXL_DEC_FULL_IMAGE) break;
    if (status == JXL_DEC_BASIC_INFO) {
      if (JxlDecoderGetBasicInfo(decoder, &info) != JXL_DEC_SUCCESS) Fail("GetBasicInfo failed");
      samples.resize(size_t{info.xsize} * info.ysize * 3);
    } else if (status != JXL_DEC_NEED_IMAGE_OUT_BUFFER ||
               JxlDecoderSetImageOutBuffer(decoder, &format, samples.data(), samples.size()) != JXL_DEC_SUCCESS) {
      Fail("the file does not decode");
    }
  }
  JxlDecoderDestroy(decoder);
  std::ofstream(output, std::ios::binary)
      << "P6\n" << info.xsize << ' ' << info.ysize << "\n255\n" << std::string(samples.begin(), samples.end());
  return 0;
}

}  // namespace

int main(int argc, char** argv) {
  if (argc == 4 && std::string(argv[1]) == "--decode") return Decode(argv[2], argv[3]);
  if (argc < 3) Fail("usage: jxl_trace INPUT OUTPUT.jxl [--distance D] [--effort E] [--icc PROFILE] [--set ID=VALUE]...");
  float distance = 1.0f;
  int effort = 7;
  std::string profile;
  std::vector<std::pair<int, int64_t>> settings;
  for (int i = 3; i + 1 < argc; i += 2) {
    const std::string option = argv[i];
    if (option == "--distance") distance = std::strtof(argv[i + 1], nullptr);
    else if (option == "--effort") effort = std::atoi(argv[i + 1]);
    else if (option == "--icc") profile = argv[i + 1];
    else if (option == "--set") settings.emplace_back(std::atoi(argv[i + 1]), std::atoll(std::strchr(argv[i + 1], '=') + 1));
    else Fail("unknown option " + option);
  }

  const std::vector<uint8_t> file = ReadFile(argv[1]);
  if (file.size() < 4) Fail("cannot read the input");

  JxlEncoder* encoder = JxlEncoderCreate(nullptr);
  JxlEncoderFrameSettings* frame = JxlEncoderFrameSettingsCreate(encoder, nullptr);
  auto set = [&](int id, int64_t value) {
    Check(JxlEncoderFrameSettingsSetOption(frame, static_cast<JxlEncoderFrameSettingId>(id), value), "SetOption");
  };
  set(JXL_ENC_FRAME_SETTING_EFFORT, effort);
  set(JXL_ENC_FRAME_SETTING_PATCHES, 0);
  set(JXL_ENC_FRAME_SETTING_DOTS, 0);
  set(JXL_ENC_FRAME_SETTING_NOISE, 0);
  set(JXL_ENC_FRAME_SETTING_BUFFERING, 0);
  for (const auto& setting : settings) set(setting.first, setting.second);

  if (file[0] == 0xFF && file[1] == 0xD8) {
    Check(JxlEncoderUseContainer(encoder, JXL_TRUE), "UseContainer");
    Check(JxlEncoderStoreJPEGMetadata(encoder, JXL_TRUE), "StoreJPEGMetadata");
    Check(JxlEncoderAddJPEGFrame(frame, file.data(), file.size()), "AddJPEGFrame");
  } else {
    const Picture picture = ReadPnm(file);
    const bool gray = picture.channels < 3;
    const bool alpha = picture.channels == 2 || picture.channels == 4;
    JxlBasicInfo info;
    JxlEncoderInitBasicInfo(&info);
    info.xsize = picture.width;
    info.ysize = picture.height;
    info.bits_per_sample = picture.bits;
    info.num_color_channels = gray ? 1 : 3;
    info.num_extra_channels = alpha ? 1 : 0;
    info.alpha_bits = alpha ? picture.bits : 0;
    info.uses_original_profile = distance == 0 ? JXL_TRUE : JXL_FALSE;
    Check(JxlEncoderSetBasicInfo(encoder, &info), "SetBasicInfo");
    if (profile.empty()) {
      JxlColorEncoding color;
      JxlColorEncodingSetToSRGB(&color, gray ? JXL_TRUE : JXL_FALSE);
      Check(JxlEncoderSetColorEncoding(encoder, &color), "SetColorEncoding");
    } else {
      const std::vector<uint8_t> icc = ReadFile(profile);
      Check(JxlEncoderSetICCProfile(encoder, icc.data(), icc.size()), "SetICCProfile");
    }
    if (distance == 0) Check(JxlEncoderSetFrameLossless(frame, JXL_TRUE), "SetFrameLossless");
    else Check(JxlEncoderSetFrameDistance(frame, distance), "SetFrameDistance");
    const JxlPixelFormat format = {picture.channels, picture.bits == 8 ? JXL_TYPE_UINT8 : JXL_TYPE_UINT16,
                                   JXL_BIG_ENDIAN, 0};
    Check(JxlEncoderAddImageFrame(frame, &format, picture.samples.data(), picture.samples.size()), "AddImageFrame");
  }
  JxlEncoderCloseInput(encoder);

  std::vector<uint8_t> output(1 << 16);
  size_t used = 0;
  for (;;) {
    uint8_t* next = output.data() + used;
    size_t available = output.size() - used;
    const JxlEncoderStatus status = JxlEncoderProcessOutput(encoder, &next, &available);
    used = next - output.data();
    if (status == JXL_ENC_SUCCESS) break;
    if (status != JXL_ENC_NEED_MORE_OUTPUT) Fail("ProcessOutput failed");
    output.resize(output.size() * 2);
  }
  JxlEncoderDestroy(encoder);
  std::ofstream(argv[2], std::ios::binary).write(reinterpret_cast<const char*>(output.data()), used);
  return 0;
}
