// Four neighbouring columns of a row, for each type that a weight can have. The numbers behind the last column are zeros.
#extension GL_EXT_shader_explicit_arithmetic_types_int8 : require

#if defined(GROUPED)
#include "blocks.glsl"

vec4 read_columns(Words rows, uint row_word, uint read, uint columns) {
    uint sixteen = read / 4, unit = sixteen / (2 * APART) * APART + sixteen % APART, units = columns / 32;
    ivec4 low, high;
    read_unit(rows, row_word, units, unit, low, high);
    vec4 numbers = vec4(unpack8((sixteen / APART % 2 == 0 ? low : high)[read % 4]));
    vec2 factors = read_factors(rows, row_word, units, unit);
    if (FORMAT == Q6_K)
        factors.x *= signed_step_of(read_signed_steps(rows, row_word, unit), sixteen % 16);
    else if (IS_K) {
        uvec4 steps = read_steps(rows, row_word, unit);
        factors *= vec2(step_of(steps.xy, sixteen / 2 % 8), step_of(steps.zw, sixteen / 2 % 8));
    }
    return factors.x * numbers + factors.y;
}
#elif defined(BYTES)
vec4 read_columns(Words rows, uint row_word, uint read, uint columns) { return vec4(unpack8(int(rows.at[row_word + read]))); }
#elif defined(HALVES)
vec4 read_columns(Words rows, uint row_word, uint read, uint columns) {
    uint word = row_word + read * 2;
    return vec4(unpackHalf2x16(rows.at[word]), unpackHalf2x16(rows.at[word + 1]));
}
#elif defined(BRAINS)
// The upper halves of F32.
vec4 read_columns(Words rows, uint row_word, uint read, uint columns) {
    uvec2 words = uvec2(rows.at[row_word + read * 2], rows.at[row_word + read * 2 + 1]);
    return uintBitsToFloat(uvec4(words.x << 16, words.x & 0xFFFF0000u, words.y << 16, words.y & 0xFFFF0000u));
}
#else
vec4 read_columns(Words rows, uint row_word, uint read, uint columns) { return Vectors(rows).at[row_word / 4 + read]; }
#endif
