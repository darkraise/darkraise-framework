// The camera raw reference over LibRaw (built by raw_build.py).
//
//   raw_reference facts FILE                          the colour and layout facts, one JSON object on stdout
//   raw_reference samples FILE OUT                    the unprocessed samples of the whole sensor area
//   raw_reference demosaic FILE METHOD GAINS OUT      the camera-space picture after interpolation
//   raw_reference time FILE METHOD RUNS               milliseconds of unpack and of interpolation, per run
//
// OUT starts with one text line, "U16|F32 width height channels", and holds little-endian samples row by row. METHOD is
// linear, vng, ppg, ahd (Bayer), xtrans1 or xtrans3. GAINS is "unity" or "shot": the white balance the samples are
// scaled by before interpolation, divided by its largest value so that nothing clips. Exit 3: LibRaw cannot read it.
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "libraw/libraw.h"

namespace {

using Clock = std::chrono::steady_clock;

Clock::time_point interpolation_start;
double interpolation_ms;
std::vector<ushort> picture;
int picture_width, picture_height;

double since(Clock::time_point start) {
  return std::chrono::duration<double, std::milli>(Clock::now() - start).count();
}

void before_interpolation(void *) { interpolation_start = Clock::now(); }

void after_interpolation(void *context) {
  interpolation_ms = since(interpolation_start);
  LibRaw *raw = static_cast<LibRaw *>(context);
  picture_width = raw->imgdata.sizes.iwidth;
  picture_height = raw->imgdata.sizes.iheight;
  picture.resize(size_t(picture_width) * picture_height * 3);
  for (size_t i = 0; i < size_t(picture_width) * picture_height; i++)
    for (int c = 0; c < 3; c++) picture[i * 3 + c] = raw->imgdata.image[i][c];
}

// The interpolation callbacks are LibRaw's protected members.
struct Interpolator : LibRaw {
  Interpolator() {
    callbacks.pre_interpolate_cb = before_interpolation;
    callbacks.post_interpolate_cb = after_interpolation;
  }
};

[[noreturn]] void fail(const char *step, int code) {
  fprintf(stderr, "%s: %s\n", step, libraw_strerror(code));
  exit(3);
}

void open(LibRaw &raw, const char *path) {
  if (int code = raw.open_file(path)) fail("open", code);
}

void write(const char *path, const char *type, int width, int height, int channels, const void *data, size_t bytes) {
  FILE *out = fopen(path, "wb");
  if (!out) { perror(path); exit(2); }
  fprintf(out, "%s %d %d %d\n", type, width, height, channels);
  if (fwrite(data, 1, bytes, out) != bytes || fclose(out)) { perror(path); exit(2); }
}

template <typename T> void list(const char *name, const T *values, int count, bool last = false) {
  printf("\"%s\":[", name);
  for (int i = 0; i < count; i++) printf(i ? ",%.9g" : "%.9g", double(values[i]));
  printf(last ? "]" : "],");
}

int facts(const char *path) {
  LibRaw raw;
  open(raw, path);
  if (int code = raw.unpack()) fail("unpack", code);
  const libraw_data_t &d = raw.imgdata;
  printf("{\"make\":\"%s\",\"model\":\"%s\",", d.idata.make, d.idata.model);
  printf("\"rawWidth\":%d,\"rawHeight\":%d,\"left\":%d,\"top\":%d,\"width\":%d,\"height\":%d,", d.sizes.raw_width,
         d.sizes.raw_height, d.sizes.left_margin, d.sizes.top_margin, d.sizes.width, d.sizes.height);
  printf("\"flip\":%d,\"filters\":%u,\"colors\":%d,\"cdesc\":\"%s\",", d.sizes.flip, d.idata.filters, d.idata.colors,
         d.idata.cdesc);
  printf("\"black\":%u,\"maximum\":%u,\"decoder\":\"", d.color.black, d.color.maximum);
  libraw_decoder_info_t decoder;
  raw.get_decoder_info(&decoder);
  printf("%s\",", decoder.decoder_name);
  int blacks = 6 + int(d.color.cblack[4] * d.color.cblack[5]);
  list("cblack", d.color.cblack, blacks > 6 + 64 ? 6 + 64 : blacks);
  list("camMul", d.color.cam_mul, 4);
  list("preMul", d.color.pre_mul, 4);
  list("rgbCam", &d.color.rgb_cam[0][0], 12);
  list("camXyz", &d.color.cam_xyz[0][0], 12, true);
  if (d.idata.filters == LIBRAW_XTRANS) {
    printf(",");
    list("xtrans", &d.idata.xtrans[0][0], 36, true);
  }
  printf("}\n");
  return 0;
}

int samples(const char *path, const char *out) {
  LibRaw raw;
  raw.imgdata.rawparams.options &= ~LIBRAW_RAWOPTIONS_CONVERTFLOAT_TO_INT;
  open(raw, path);
  if (int code = raw.unpack()) fail("unpack", code);
  const libraw_rawdata_t &d = raw.imgdata.rawdata;
  int width = d.sizes.raw_width, height = d.sizes.raw_height;
  const void *data = nullptr;
  int channels = 1, bytes = 2, pitch = d.sizes.raw_pitch;
  const char *type = "U16";
  std::vector<unsigned char> packed;
  if (d.raw_image) data = d.raw_image;
  else if (d.color3_image) data = d.color3_image, channels = 3;
  else if (d.color4_image) data = d.color4_image, channels = 4;
  else if (d.float_image) data = d.float_image, type = "F32", bytes = 4;
  else if (d.float3_image) data = d.float3_image, type = "F32", bytes = 4, channels = 3;
  else if (d.float4_image) data = d.float4_image, type = "F32", bytes = 4, channels = 4;
  else { fprintf(stderr, "no samples\n"); return 3; }
  // LibRaw stores three-colour linear samples in four-sample cells; the fourth holds nothing.
  int kept = channels == 4 && raw.imgdata.idata.colors == 3 ? 3 : channels;
  size_t row = size_t(width) * kept * bytes, stored = size_t(width) * channels * bytes;
  if (size_t(pitch) < stored) pitch = int(stored);
  packed.resize(row * height);
  for (int y = 0; y < height; y++) {
    const unsigned char *line = static_cast<const unsigned char *>(data) + size_t(y) * pitch;
    for (int x = 0; x < width; x++) memcpy(&packed[y * row + size_t(x) * kept * bytes], line + size_t(x) * channels * bytes, size_t(kept) * bytes);
  }
  write(out, type, width, height, kept, packed.data(), packed.size());
  return 0;
}

double interpolate(const char *path, const char *method, bool shot, double *unpack_ms) {
  static const char *names[] = {"linear", "vng", "ppg", "ahd"};
  int quality = -1;
  for (int i = 0; i < 4; i++)
    if (!strcmp(method, names[i])) quality = i;
  if (!strcmp(method, "xtrans1")) quality = 2;
  if (!strcmp(method, "xtrans3")) quality = 3;
  if (quality < 0) { fprintf(stderr, "unknown method %s\n", method); exit(2); }
  Interpolator raw;
  libraw_output_params_t &p = raw.imgdata.params;
  p.user_qual = quality;
  p.output_color = 0;
  p.output_bps = 16;
  p.no_auto_bright = 1;
  p.adjust_maximum_thr = 0;
  p.highlight = 1;
  p.user_flip = 0;
  if (shot) p.use_camera_wb = 1;
  else p.user_mul[0] = p.user_mul[1] = p.user_mul[2] = p.user_mul[3] = 1;
  open(raw, path);
  Clock::time_point start = Clock::now();
  if (int code = raw.unpack()) fail("unpack", code);
  if (unpack_ms) *unpack_ms = since(start);
  if (int code = raw.dcraw_process()) fail("process", code);
  return interpolation_ms;
}

}  // namespace

int main(int argc, char **argv) {
  if (argc == 3 && !strcmp(argv[1], "facts")) return facts(argv[2]);
  if (argc == 4 && !strcmp(argv[1], "samples")) return samples(argv[2], argv[3]);
  if (argc == 6 && !strcmp(argv[1], "demosaic")) {
    interpolate(argv[2], argv[3], !strcmp(argv[4], "shot"), nullptr);
    write(argv[5], "U16", picture_width, picture_height, 3, picture.data(), picture.size() * 2);
    return 0;
  }
  if (argc == 5 && !strcmp(argv[1], "time")) {
    for (int run = 0; run < atoi(argv[4]); run++) {
      double unpack_ms = 0, ms = interpolate(argv[2], argv[3], true, &unpack_ms);
      printf("%s unpack %.1f ms, %s %.1f ms\n", argv[2], unpack_ms, argv[3], ms);
    }
    return 0;
  }
  fprintf(stderr, "usage: see the head of raw_reference.cpp\n");
  return 2;
}
