/* The fonts corpus's cross-check: FreeType's reading of every glyph's outline in a CFF, CFF2 or Type1 face.

     font_reference --version
     font_reference <font> <face index> <out> [scaled=<pixels per em>]

   writes one line per glyph, in glyph index order: the index (the CID for a bare CID-keyed CFF, whose glyph indices
   FreeType takes to be CIDs; CIDs the font lacks are left out), the glyph name ("-" when the face has none), the
   advance and the outline, as the segments FT_Outline_Decompose reports: "M x y", "L x y", "Q cx cy x y",
   "C c1x c1y c2x c2y x y", each contour ending in "Z". FreeType closes every contour with a line back to its start;
   the tool drops that line only when it has zero length.

   By default glyphs load with FT_LOAD_NO_SCALE | FT_LOAD_NO_HINTING: integer font units, except that a CID-keyed CFF
   whose FDs carry a FontMatrix comes out in the top matrix's units. "scaled=N" loads them unhinted at N pixels per
   em instead and prints the 26.6 coordinates divided by 64: with N the units per em the caller reads the face with,
   they are in the caller's units whatever units FreeType chose for the face.
   Exits 2 with FreeType's error when it refuses the face or a glyph. */
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_OUTLINE_H

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    FILE *out;
    FT_Vector start;
    FT_Vector last;
    int open;
    int scaled;
} Writer;

static void point(Writer *w, const FT_Vector *v) {
    if (w->scaled)
        fprintf(w->out, " %.6f %.6f", v->x / 64.0, v->y / 64.0);
    else
        fprintf(w->out, " %ld %ld", (long)v->x, (long)v->y);
}

static void close_contour(Writer *w) {
    if (w->open) {
        fputs(" Z", w->out);
        w->open = 0;
    }
}

static int move_to(const FT_Vector *to, void *user) {
    Writer *w = user;
    close_contour(w);
    fputs(" M", w->out);
    point(w, to);
    w->start = *to;
    w->last = *to;
    w->open = 1;
    return 0;
}

static int line_to(const FT_Vector *to, void *user) {
    Writer *w = user;
    /* FT_Outline_Decompose's closing line, from the contour's last point to its start. */
    if (to->x == w->start.x && to->y == w->start.y && to->x == w->last.x && to->y == w->last.y) return 0;
    fputs(" L", w->out);
    point(w, to);
    w->last = *to;
    return 0;
}

static int conic_to(const FT_Vector *control, const FT_Vector *to, void *user) {
    Writer *w = user;
    fputs(" Q", w->out);
    point(w, control);
    point(w, to);
    w->last = *to;
    return 0;
}

static int cubic_to(const FT_Vector *c1, const FT_Vector *c2, const FT_Vector *to, void *user) {
    Writer *w = user;
    fputs(" C", w->out);
    point(w, c1);
    point(w, c2);
    point(w, to);
    w->last = *to;
    return 0;
}

int main(int argc, char **argv) {
    FT_Library library;
    if (FT_Init_FreeType(&library)) {
        fputs("FT_Init_FreeType failed\n", stderr);
        return 1;
    }
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        FT_Int major, minor, patch;
        FT_Library_Version(library, &major, &minor, &patch);
        printf("%d.%d.%d\n", major, minor, patch);
        return 0;
    }
    long ppem = 0;
    int scaled = argc == 5 && strncmp(argv[4], "scaled=", 7) == 0 && (ppem = strtol(argv[4] + 7, NULL, 10)) > 0;
    if (argc != 4 && !scaled) {
        fputs("usage: font_reference <font> <face index> <out> [scaled=<pixels per em>] | --version\n", stderr);
        return 1;
    }

    FT_Face face;
    FT_Error error = FT_New_Face(library, argv[1], strtol(argv[2], NULL, 10), &face);
    if (error) {
        fprintf(stderr, "FT_New_Face: %s (%d)\n", FT_Error_String(error) ? FT_Error_String(error) : "error", error);
        return 2;
    }
    FILE *out = fopen(argv[3], "w");
    if (!out) {
        perror(argv[3]);
        return 1;
    }

    FT_Int32 flags = FT_LOAD_NO_HINTING | FT_LOAD_NO_BITMAP;
    if (scaled) {
        error = FT_Set_Pixel_Sizes(face, 0, (FT_UInt)ppem);
        if (error) {
            fprintf(stderr, "FT_Set_Pixel_Sizes: %d\n", error);
            return 2;
        }
    } else {
        flags |= FT_LOAD_NO_SCALE;
    }
    FT_Outline_Funcs funcs = {move_to, line_to, conic_to, cubic_to, 0, 0};
    int by_cid = FT_IS_CID_KEYED(face) && !FT_IS_SFNT(face);
    for (FT_Long gid = 0; gid < face->num_glyphs; gid++) {
        error = FT_Load_Glyph(face, (FT_UInt)gid, flags);
        if (error == FT_Err_Invalid_Argument && by_cid) continue;
        if (error) {
            fprintf(stderr, "FT_Load_Glyph %ld: %s (%d)\n", (long)gid,
                    FT_Error_String(error) ? FT_Error_String(error) : "error", error);
            return 2;
        }
        char name[256] = "-";
        if (FT_HAS_GLYPH_NAMES(face) && FT_Get_Glyph_Name(face, (FT_UInt)gid, name, sizeof name)) strcpy(name, "-");
        if (scaled)
            fprintf(out, "%ld\t%s\t%.6f\t", (long)gid, name, face->glyph->metrics.horiAdvance / 64.0);
        else
            fprintf(out, "%ld\t%s\t%ld\t", (long)gid, name, (long)face->glyph->metrics.horiAdvance);
        Writer w = {out, {0, 0}, {0, 0}, 0, scaled};
        if (face->glyph->format == FT_GLYPH_FORMAT_OUTLINE) {
            error = FT_Outline_Decompose(&face->glyph->outline, &funcs, &w);
            if (error) {
                fprintf(stderr, "FT_Outline_Decompose %ld: %d\n", (long)gid, error);
                return 2;
            }
            close_contour(&w);
        }
        fputc('\n', out);
    }
    fclose(out);
    FT_Done_Face(face);
    FT_Done_FreeType(library);
    return 0;
}
