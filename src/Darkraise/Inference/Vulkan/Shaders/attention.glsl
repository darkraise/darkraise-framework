// Attention with one softmax over the keys so far, whose largest score weighs 1. The keys of a row are taken in parts of 16
// from its first one, or from where its text begins: then those before its first one weigh nothing. The sums of a part are
// added to those of the parts before it, which are made smaller when the part has a larger score. Both shaders do this with
// the same steps in the same order, so a row had the same bits in both on the cards that were tried. Nothing guarantees it,
// because a card may round an fma once or twice.
#include "common.glsl"

layout(constant_id = 1) const uint WIDTH = 64;
layout(constant_id = 2) const bool FROM_HALVES = false;
layout(constant_id = 5) const bool HAS_ORIGINS = false;

layout(push_constant, scalar) uniform Push {
    Words q;
    Words keys;
    Words values;
    Integers ranges;
    Integers table;
    Integers origins;
    Words y;
    Integers count;
    uint first;
    uint q_words;
    uint key_words;
    uint value_words;
    uint y_words;
    uint heads_per_key;
    float scale;
};

const uint READS = (WIDTH + 3) / 4;
const uint PART_KEYS = 16;
const float LEAST = -3.4e38;

float add_up(vec4 v) {
    precise float sum = (v.x + v.y) + (v.z + v.w);
    return sum;
}
