// What both products share: y = activation(x * weightᵀ + bias), for a block of rows and outputs in each group.
#extension GL_KHR_shader_subgroup_arithmetic : require
#include "common.glsl"
#include "weights.glsl"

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

const uint RELU = 1, SWISH = 2, GELU = 3;
const uint INFINITY_BITS = 0x7F800000u;

vec4 activate(vec4 v) {
    switch (ACTIVATION) {
    case RELU:
        return max(v, 0);
    case SWISH:
        return v / (1 + exp(-v));
    case GELU:
        // Abramowitz and Stegun, 7.1.26.
        vec4 z = abs(v) * 0.70710678, t = 1 / (1 + 0.3275911 * z);
        vec4 series = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
        return max(v, 0) - 0.5 * series * exp(-z * z) * abs(v);
    default:
        return v;
    }
}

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

// Writes four outputs of a row, the first of which is a multiple of four.
void write_y(uint row, uint first_output, vec4 sums) {
    if (HAS_BIAS)
        sums += bias.at[first_output / 4];
    y.at[(row * y_words + first_output) / 4] = activate(sums);
}
