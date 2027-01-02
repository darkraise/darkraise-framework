// The block types of GGUF files. In each of them a number of a weight is scale * n + offset: n has 4 to 8 bits, and 32
// neighbouring columns, or 16 of Q6_K, share the scale and the offset. VulkanRows says how a row lies on the card.
layout(constant_id = 7) const uint FORMAT = 4;

const uint Q4_0 = 0, Q5_0 = 1, Q5_1 = 2, Q8_0 = 3, Q4_K = 4, Q5_K = 5, Q6_K = 6;

// In these types 256 columns have one scale and one offset, which whole numbers of each group are multiplied with.
const bool IS_K = FORMAT >= Q4_K;
const uint BLOCK_FOURS = FORMAT == Q4_K ? 9 : FORMAT == Q5_K ? 11 : FORMAT == Q6_K ? 13 : FORMAT == Q8_0 ? 2 : 1;
const uint BLOCK_UNITS = IS_K ? 8 : 1;

// A unit is 32 columns that are read together: two sixteens, whose numbers lie in the same words, so many sixteens apart.
const uint APART = FORMAT == Q6_K ? 4 : IS_K ? 2 : 1;

uint first_sixteen(uint unit) { return unit / APART * APART * 2 + unit % APART; }

// Four bytes at once, each of them less so much. None of them has its highest bit.
uvec4 lower_by(uvec4 bytes, uint less) { return ((bytes | 0x80808080u) - less) ^ 0x80808080u; }

// One bit for each of 16 numbers, as the fifth bit of its byte.
uvec4 fifth_bits(uint bits) { return ((uvec4(bits, bits >> 4, bits >> 8, bits >> 12) & 15) * 0x00204081u & 0x01010101u) << 4; }

// The small numbers of a unit, as signed bytes.
void read_unit(Words weight, uint row_word, uint units, uint unit, out ivec4 first, out ivec4 second) {
    Fours rows = Fours(weight);
    uint block = row_word / 4 + unit / BLOCK_UNITS * BLOCK_FOURS, part = unit % BLOCK_UNITS;
    if (FORMAT == Q8_0) {
        first = ivec4(rows.at[block]);
        second = ivec4(rows.at[block + 1]);
        return;
    }
    uvec4 words = rows.at[block + part + (FORMAT == Q4_K ? 1 : FORMAT == Q5_K ? 3 : 0)];
    uvec4 low = words & 0x0F0F0F0Fu, high = words >> 4 & 0x0F0F0F0Fu;
    if (FORMAT == Q5_K) {
        uvec4 upper = rows.at[block + 1 + part % 2];
        uint shift = part / 2 * 2;
        low |= (upper >> shift & 0x01010101u) << 4;
        high |= (upper >> shift + 1 & 0x01010101u) << 4;
    }
    if (FORMAT == Q6_K) {
        uvec4 upper = rows.at[block + 8 + part / 4 * 2 + part % 2];
        uint shift = part % 4 / 2 * 2;
        low = lower_by(low | (upper >> shift & 0x03030303u) << 4, 0x20202020u);
        high = lower_by(high | (upper >> shift + 4 & 0x03030303u) << 4, 0x20202020u);
    }
    if (FORMAT == Q5_0 || FORMAT == Q5_1) {
        uint bits = weight.at[row_word + units * 4 + unit];
        low |= fifth_bits(bits);
        high |= fifth_bits(bits >> 16);
    }
    if (FORMAT == Q4_0 || FORMAT == Q5_0) {
        uint less = FORMAT == Q4_0 ? 0x08080808u : 0x10101010u;
        low = lower_by(low, less);
        high = lower_by(high, less);
    }
    first = ivec4(low);
    second = ivec4(high);
}

// The scale and the offset that belong to a unit, or to the whole block that it lies in.
vec2 read_factors(Words weight, uint row_word, uint units, uint unit) {
    if (FORMAT == Q4_K || FORMAT == Q5_K) {
        vec2 factors = unpackHalf2x16(weight.at[row_word + unit / 8 * BLOCK_FOURS * 4]);
        return vec2(factors.x, -factors.y);
    }
    uint start = row_word + units / BLOCK_UNITS * BLOCK_FOURS * 4;
    if (FORMAT == Q5_0 || FORMAT == Q5_1)
        start += units;
    if (FORMAT == Q5_1)
        return unpackHalf2x16(weight.at[start + unit]);
    uint number = unit / BLOCK_UNITS;
    return vec2(unpackHalf2x16(weight.at[start + number / 2])[number % 2], 0);
}

// The whole numbers of a block of Q4_K or Q5_K that the scale and the offset are multiplied with: 6 bits for each group of 32
// columns, in the bytes of two words for the scale and of two for the offset.
uvec4 read_steps(Words weight, uint row_word, uint unit) {
    uvec4 head = Fours(weight).at[row_word / 4 + unit / 8 * BLOCK_FOURS];
    return uvec4(
        head.y & 0x3F3F3F3Fu,
        (head.w & 0x0F0F0F0Fu) | (head.y >> 6 & 0x03030303u) << 4,
        head.z & 0x3F3F3F3Fu,
        (head.w >> 4 & 0x0F0F0F0Fu) | (head.z >> 6 & 0x03030303u) << 4
    );
}

// The signed bytes of a block of Q6_K that the scale is multiplied with, one for each sixteen.
ivec4 read_signed_steps(Words weight, uint row_word, uint unit) {
    return ivec4(Fours(weight).at[row_word / 4 + unit / 8 * BLOCK_FOURS + 12]);
}

// The byte of a group of 32 columns in two words of four bytes.
int step_of(uvec2 steps, uint group) { return int(steps[group / 4] >> group % 4 * 8 & 0xFF); }

int signed_step_of(ivec4 steps, uint sixteen) { return bitfieldExtract(steps[sixteen / 4], int(sixteen % 4 * 8), 8); }
