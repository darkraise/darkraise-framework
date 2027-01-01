// What both products share: y = activation(x * weightᵀ + bias), for a block of rows and outputs in each group.
#extension GL_KHR_shader_subgroup_arithmetic : require
#include "common.glsl"
#include "weights.glsl"
#include "functions.glsl"

layout(constant_id = 1) const uint ROWS = 4;
layout(constant_id = 2) const uint OUTPUTS = 4;
layout(constant_id = 3) const uint ACTIVATION = 0;
layout(constant_id = 4) const bool HAS_BIAS = false;

layout(push_constant, scalar) uniform Push {
    Vectors x;
    Words weight;
    Floats scales;
    Vectors bias;
    Vectors y;
    Words status;
    Integers count;
    uint first;
    uint node;
    uint columns;
    uint outputs;
    uint x_words;
    uint weight_words;
    uint y_words;
};

const uint INFINITY_BITS = 0x7F800000u;

// Four columns of a row of x. The first group of the row tells the host of a number that is not finite.
vec4 read_x(uint row, uint read) {
    vec4 v = x.at[row * x_words / 4 + read];
    // What fills up a row is no number of it, and may be anything.
    if (read * 4 + 4 > columns)
        v = mix(vec4(0), v, lessThan(read * 4 + uvec4(0, 1, 2, 3), uvec4(columns)));
    if (gl_WorkGroupID.x == 0 && any(greaterThanEqual(floatBitsToUint(abs(v)), uvec4(INFINITY_BITS))))
        atomicMin(status.at[0], node);
    return v;
}

// The bits of the largest number that the invocation has written, without signs. One that is not finite has the largest ones.
uint largest_bits = 0;

// Writes four outputs of a row, the first of which is a multiple of four.
void write_y(uint row, uint first_output, vec4 sums) {
    if (HAS_BIAS)
        sums += bias.at[first_output / 4];
    vec4 result = apply(ACTIVATION, sums);
    uvec4 bits = mix(uvec4(0), floatBitsToUint(abs(result)), lessThan(first_output + uvec4(0, 1, 2, 3), uvec4(outputs)));
    largest_bits = max(largest_bits, max(max(bits.x, bits.y), max(bits.z, bits.w)));
    y.at[(row * y_words + first_output) / 4] = result;
}

// Tells the host of an output that is not finite. Each shader ends with it, because asking at every write is slower.
void report_y() {
    if (largest_bits >= INFINITY_BITS)
        atomicMin(status.at[1], node);
}
