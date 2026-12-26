// The vendor raw reference over LibRaw and GoPro's VC-5 decoder (built by raw_vendor_build.py).
//
//   raw_vendor_reference facts FILE                              one JSON object: layout, levels, colour, crop
//   raw_vendor_reference samples FILE OUT                        the unprocessed samples of the whole sensor area; of a
//                                                                Quattro, whose two lower planes have half the columns
//                                                                and rows, these repeated over two by two places
//   raw_vendor_reference corrected FILE OUT                      a Phase One's samples less their black, and corrected
//   raw_vendor_reference time FILE RUNS                          milliseconds of unpacking alone, per run
//   raw_vendor_reference vc5 FILE OFFSET LENGTH W H FORMAT OUT   one VC-5 image; FORMAT is rggb14 or gbrg12
//
// OUT starts with one text line, "U16|F32 width height channels", and holds little-endian samples row by row. Exit 3:
// the library cannot read the file.
#define main raw_reference_main
#include "raw_reference.cpp"
#undef main

#include "internal/x3f_tools.h"
#include "vc5_decoder.h"

namespace {

// What LibRaw keeps to its subclasses.
struct VendorRaw : LibRaw {
  using LibRaw::is_phaseone_compressed;

  int fuji_width() const { return libraw_internal_data.internal_output_params.fuji_width; }
  int fuji_layout() const { return libraw_internal_data.unpacker_data.fuji_layout; }

  // The black of the file and of its tables taken off, then the sensor's corrections. dcraw and LibRaw do so between
  // unpacking and the picture; the samples stay in rawdata.raw_image.
  int correct_phase_one() {
    phase_one_allocate_tempbuffer();
    int code = phase_one_subtract_black(static_cast<ushort *>(imgdata.rawdata.raw_alloc), imgdata.rawdata.raw_image);
    return code ? code : phase_one_correct();
  }

  void forget_corrected() { phase_one_free_tempbuffer(); }

  const x3f_quattro_t *quattro() {
    x3f_directory_entry_t *entry = _x3f_data ? x3f_get_raw(static_cast<x3f_t *>(_x3f_data)) : nullptr;
    return entry ? entry->header.data_subsection.image_data.quattro : nullptr;
  }
};

int vendor_facts(const char *path) {
  VendorRaw raw;
  raw.imgdata.rawparams.options &= ~LIBRAW_RAWOPTIONS_CONVERTFLOAT_TO_INT;
  open(raw, path);
  libraw_decoder_info_t decoder;
  raw.get_decoder_info(&decoder);
  int unpacked = raw.unpack();
  const libraw_data_t &d = raw.imgdata;
  const libraw_image_sizes_t &s = d.sizes;
  const libraw_raw_inset_crop_t &crop = s.raw_inset_crops[0];
  bool has_crop = crop.cleft != 0xffff && crop.ctop != 0xffff && crop.cwidth && crop.cheight;
  printf("{\"make\":\"%s\",\"model\":\"%s\",\"decoder\":\"%s\",\"unpack\":%d,\"frames\":%u,", d.idata.make, d.idata.model,
         decoder.decoder_name, unpacked, d.idata.raw_count);
  printf("\"rawSize\":[%d,%d],\"area\":[%d,%d,%d,%d],", s.raw_width, s.raw_height, s.left_margin, s.top_margin, s.width,
         s.height);
  if (has_crop) printf("\"crop\":[%d,%d,%d,%d],", crop.cleft, crop.ctop, crop.cwidth, crop.cheight);
  if (raw.fuji_width()) printf("\"superCcd\":[%d,%d],", raw.fuji_width(), raw.fuji_layout());
  const ph1_t &back = d.color.phase_one_data;
  if (!strcmp(d.idata.make, "Phase One") || back.format)
    printf("\"phaseOne\":{\"format\":%d,\"black\":%d,\"splitColumn\":%d,\"splitRow\":%d,\"tables\":%s},", back.format,
           back.t_black, back.split_col, back.split_row, d.rawdata.ph1_cblack ? "true" : "false");
  printf("\"flip\":%d,\"filters\":%u,\"colors\":%d,\"cdesc\":\"%s\",\"bits\":%u,", s.flip, d.idata.filters, d.idata.colors,
         d.idata.cdesc, d.color.raw_bps);
  printf("\"black\":%u,\"white\":%u,", d.color.black, d.color.maximum);
  int blacks = 6 + int(d.color.cblack[4] * d.color.cblack[5]);
  list("cblack", d.color.cblack, blacks > 6 + 64 ? 6 + 64 : blacks);
  list("camMul", d.color.cam_mul, 4);
  list("preMul", d.color.pre_mul, 4);
  list("rgbCam", &d.color.rgb_cam[0][0], 12);
  if (d.idata.filters == LIBRAW_XTRANS) list("xtrans", &d.idata.xtrans[0][0], 36);
  list("camXyz", &d.color.cam_xyz[0][0], 9, true);
  printf("}\n");
  return unpacked ? 3 : 0;
}

// LibRaw fills the places between a Quattro's small planes, and those of the sensor that focus, from their neighbours.
// Told not to, it leaves the former unset.
int vendor_samples(const char *path, const char *out) {
  VendorRaw raw;
  raw.imgdata.rawparams.specials |= LIBRAW_RAWSPECIAL_NODP2Q_INTERPOLATERG | LIBRAW_RAWSPECIAL_NODP2Q_INTERPOLATEAF;
  open(raw, path);
  if (int code = raw.unpack()) fail("unpack", code);
  const x3f_quattro_t *quattro = raw.quattro();
  if (!quattro) return samples(path, out);
  const libraw_image_sizes_t &s = raw.imgdata.sizes;
  ushort (*image)[3] = raw.imgdata.rawdata.color3_image;
  for (int y = 0; quattro->quattro_layout && y < s.raw_height; y++)
    for (int x = 0; x < s.raw_width; x++)
      for (int c = 0; c < 2; c++) image[y * s.raw_width + x][c] = image[(y & ~1) * s.raw_width + (x & ~1)][c];
  write(out, "U16", s.raw_width, s.raw_height, 3, image, size_t(s.raw_width) * s.raw_height * 6);
  return 0;
}

int corrected(const char *path, const char *out) {
  VendorRaw raw;
  open(raw, path);
  if (int code = raw.unpack()) fail("unpack", code);
  if (!raw.is_phaseone_compressed()) { fprintf(stderr, "not a Phase One file\n"); return 3; }
  if (int code = raw.correct_phase_one()) fail("correct", code);
  const libraw_image_sizes_t &s = raw.imgdata.sizes;
  write(out, "U16", s.raw_width, s.raw_height, 1, raw.imgdata.rawdata.raw_image, size_t(s.raw_width) * s.raw_height * 2);
  raw.forget_corrected();
  return 0;
}

int time_unpack(const char *path, int runs) {
  for (int run = 0; run < runs; run++) {
    LibRaw raw;
    open(raw, path);
    Clock::time_point start = Clock::now();
    if (int code = raw.unpack()) fail("unpack", code);
    printf("%.1f\n", since(start));
  }
  return 0;
}

int vc5(char **argv) {
  long offset = atol(argv[3]), length = atol(argv[4]);
  int width = atoi(argv[5]), height = atoi(argv[6]);
  std::vector<unsigned char> stream(length);
  FILE *in = fopen(argv[2], "rb");
  if (!in || fseek(in, offset, SEEK_SET) || fread(stream.data(), 1, length, in) != size_t(length)) { perror(argv[2]); return 2; }
  fclose(in);
  vc5_decoder_parameters parameters;
  vc5_decoder_parameters_set_default(&parameters);
  parameters.mem_alloc = malloc;
  parameters.mem_free = free;
  parameters.pixel_format = strcmp(argv[7], "rggb14") ? VC5_DECODER_PIXEL_FORMAT_GBRG_12 : VC5_DECODER_PIXEL_FORMAT_RGGB_14;
  gpr_buffer source = {stream.data(), stream.size()}, target = {nullptr, 0};
  if (vc5_decoder_process(&parameters, &source, &target, nullptr) != CODEC_ERROR_OKAY) return 3;
  if (target.size != size_t(width) * height * 2) { fprintf(stderr, "%zu bytes\n", size_t(target.size)); return 3; }
  write(argv[8], "U16", width, height, 1, target.buffer, target.size);
  return 0;
}

}  // namespace

int main(int argc, char **argv) {
  if (argc == 3 && !strcmp(argv[1], "facts")) return vendor_facts(argv[2]);
  if (argc == 4 && !strcmp(argv[1], "samples")) return vendor_samples(argv[2], argv[3]);
  if (argc == 4 && !strcmp(argv[1], "corrected")) return corrected(argv[2], argv[3]);
  if (argc == 4 && !strcmp(argv[1], "time")) return time_unpack(argv[2], atoi(argv[3]));
  if (argc == 9 && !strcmp(argv[1], "vc5")) return vc5(argv);
  fprintf(stderr, "usage: see the head of raw_vendor_reference.cpp\n");
  return 2;
}
