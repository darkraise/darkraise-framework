/* Decodes one PBM, PGM, PPM or PAM with libnetpbm's libpam into canonical RGBA16 PAM.
 *
 * pnm_reference <in> <out.pam> | --version
 *
 * Each sample v of maxval M is first scaled to the delivered depth D (255 when M <= 255, else 65535) with
 * (v * D + M / 2) / M, then an 8-bit result is widened as v * 257. libpam delivers PBM with 0 for black and 1 for white
 * (maxval 1). Depth 1 gives (v, v, v, D), depth 2 (v, v, v, a), depth 3 (r, g, b, D), depth 4 (r, g, b, a).
 *
 * Exit 0: the PAM is written (TUPLTYPE RGB_ALPHA, MAXVAL 65535).
 * Exit 3: libnetpbm refused the file (its pm_error message on stderr); a PFM ("PF" or "Pf"), which libnetpbm has no
 *   reader for, with the message "PFM is read by pfmtopam"; or a PAM depth other than 1 to 4. No output file.
 * Exit 2: usage. Any other status is a tool failure, never a verdict on the file.
 */
#include <pam.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef REFERENCE_VERSION
#define REFERENCE_VERSION "Netpbm"
#endif

#define MAX_PIXELS (1u << 26)

static unsigned scale(sample v, sample maxval, unsigned full)
{
    uint64_t scaled = ((uint64_t)v * full + maxval / 2) / maxval;
    return full == 255 ? (unsigned)scaled * 257 : (unsigned)scaled;
}

int main(int argc, char **argv)
{
    pm_init("pnm_reference", 0);
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("%s\n", REFERENCE_VERSION);
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: pnm_reference <in> <out.pam> | --version\n");
        return 2;
    }
    FILE *in = fopen(argv[1], "rb");
    if (in == NULL) {
        perror(argv[1]);
        return 66;
    }
    int first = getc(in), second = getc(in);
    if (first == 'P' && (second == 'F' || second == 'f')) {
        fprintf(stderr, "PFM is read by pfmtopam\n");
        fclose(in);
        return 3;
    }
    rewind(in);

    struct pam pam;
    tuple *volatile row = NULL;
    uint16_t *volatile pixels = NULL;
    jmp_buf jump;
    if (setjmp(jump) != 0) {
        /* pm_error has written its message to stderr. */
        if (row != NULL)
            pnm_freepamrow(row);
        free(pixels);
        fclose(in);
        return 3;
    }
    pm_setjmpbuf(&jump);
    pnm_readpaminit(in, &pam, PAM_STRUCT_SIZE(tuple_type));
    if (pam.depth < 1 || pam.depth > 4) {
        fprintf(stderr, "depth %u is not delivered (pnm_reference reads depths 1 to 4)\n", pam.depth);
        fclose(in);
        return 3;
    }
    if ((uint64_t)pam.width * (uint64_t)pam.height > MAX_PIXELS) {
        fprintf(stderr, "%dx%d is beyond the tool's pixel limit\n", pam.width, pam.height);
        fclose(in);
        return 3;
    }
    unsigned full = pam.maxval <= 255 ? 255 : 65535;
    pixels = malloc((size_t)pam.width * (size_t)pam.height * 4 * sizeof(uint16_t));
    row = pnm_allocpamrow(&pam);
    if (pixels == NULL) {
        fprintf(stderr, "cannot allocate the pixels\n");
        return 70;
    }
    for (int y = 0; y < pam.height; y++) {
        pnm_readpamrow(&pam, row);
        for (int x = 0; x < pam.width; x++) {
            uint16_t *out = pixels + ((size_t)y * pam.width + x) * 4;
            const sample *t = row[x];
            switch (pam.depth) {
            case 1:
                out[0] = out[1] = out[2] = (uint16_t)scale(t[0], pam.maxval, full);
                out[3] = 65535;
                break;
            case 2:
                out[0] = out[1] = out[2] = (uint16_t)scale(t[0], pam.maxval, full);
                out[3] = (uint16_t)scale(t[1], pam.maxval, full);
                break;
            case 3:
                for (int c = 0; c < 3; c++)
                    out[c] = (uint16_t)scale(t[c], pam.maxval, full);
                out[3] = 65535;
                break;
            default:
                for (int c = 0; c < 4; c++)
                    out[c] = (uint16_t)scale(t[c], pam.maxval, full);
                break;
            }
        }
    }
    pm_setjmpbuf(NULL);
    pnm_freepamrow(row);
    fclose(in);

    FILE *out = fopen(argv[2], "wb");
    if (out == NULL) {
        perror(argv[2]);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", pam.width, pam.height);
    size_t count = (size_t)pam.width * (size_t)pam.height * 4;
    int failed = 0;
    for (size_t i = 0; i < count && !failed; i++) {
        /* PAM samples are big-endian. */
        unsigned char sample_bytes[2] = {(unsigned char)(pixels[i] >> 8), (unsigned char)(pixels[i] & 0xff)};
        failed = fwrite(sample_bytes, 1, 2, out) != 2;
    }
    free(pixels);
    if (fclose(out) != 0 || failed) {
        perror(argv[2]);
        return 74;
    }
    return 0;
}
