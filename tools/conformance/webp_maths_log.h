/*
 * webp_maths_log.h: force-included (cc -include) into the src/enc, src/mux, src/utils and src/dsp compiles of
 * webp_encode_reference's libwebp, so each libm call there can be logged with its site.
 *
 * <math.h> is included first, so its own declarations are seen before the macros exist and its include guard keeps
 * a later #include <math.h> of a libwebp source from redeclaring them. Each wrapper calls the real function through
 * its parenthesised name, which a function-like macro does not expand. While webp_maths_log_file is open (the tool's
 * --log-maths), every call appends one line:
 *
 *   <fn> <site> <arg-hex> [<arg2-hex>] <result-hex>
 *
 * <site> is __FILE__:__LINE__, __FILE__ relative to the libwebp tree (the recipe's -ffile-prefix-map), and each value
 * is its IEEE 754 bits as 16 lowercase hex digits. The wrapped functions are exp, log and pow, the ones whose results
 * reach the output and WebPMath ports. The other libm calls of the logged trees are recorded in webp_encode_files.json:
 * fabs is exact, the log10 of frame_enc.c's GetPSNR is reached but its value feeds only the size and PSNR search,
 * which Ruling 12's configuration never runs, and the rest are not reached.
 */
#ifndef WEBP_MATHS_LOG_H
#define WEBP_MATHS_LOG_H

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

extern FILE *webp_maths_log_file;

static inline uint64_t webp_maths_log_bits(double value)
{
    uint64_t bits;
    memcpy(&bits, &value, sizeof bits);
    return bits;
}

static inline void webp_maths_log_line(const char *fn, const char *file, int line, int args, double a, double b,
                                       double result)
{
    if (webp_maths_log_file == NULL)
        return;
    fprintf(webp_maths_log_file, "%s %s:%d %016llx", fn, file, line, (unsigned long long)webp_maths_log_bits(a));
    if (args == 2)
        fprintf(webp_maths_log_file, " %016llx", (unsigned long long)webp_maths_log_bits(b));
    fprintf(webp_maths_log_file, " %016llx\n", (unsigned long long)webp_maths_log_bits(result));
}

static inline double webp_maths_log_exp(double x, const char *file, int line)
{
    const double r = (exp)(x);
    webp_maths_log_line("exp", file, line, 1, x, 0, r);
    return r;
}

static inline double webp_maths_log_log(double x, const char *file, int line)
{
    const double r = (log)(x);
    webp_maths_log_line("log", file, line, 1, x, 0, r);
    return r;
}

static inline double webp_maths_log_pow(double x, double y, const char *file, int line)
{
    const double r = (pow)(x, y);
    webp_maths_log_line("pow", file, line, 2, x, y, r);
    return r;
}

#define exp(x) webp_maths_log_exp((x), __FILE__, __LINE__)
#define log(x) webp_maths_log_log((x), __FILE__, __LINE__)
#define pow(x, y) webp_maths_log_pow((x), (y), __FILE__, __LINE__)

#endif
