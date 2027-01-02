// Parts of a row of F32 that are all equally wide, such as its heads. Where they are no whole number of reads, they do not start
// where four numbers can be read at once.
layout(constant_id = 1) const uint WIDTH = 64;

const uint READS = (WIDTH + 3) / 4;
const bool ONE_BY_ONE = WIDTH % 4 != 0;

// Four columns of a part, with zeros behind its last one.
vec4 read_part(Vectors rows, uint word, uint read) {
    if (!ONE_BY_ONE)
        return rows.at[word / 4 + read];
    vec4 numbers = vec4(0);
    [[unroll]] for (uint i = 0; i < 4; i++) {
        if (read * 4 + i < WIDTH)
            numbers[i] = Floats(rows).at[word + read * 4 + i];
    }
    return numbers;
}

void write_part(Vectors rows, uint word, uint read, vec4 numbers) {
    if (!ONE_BY_ONE) {
        rows.at[word / 4 + read] = numbers;
        return;
    }
    [[unroll]] for (uint i = 0; i < 4; i++) {
        if (read * 4 + i < WIDTH)
            Floats(rows).at[word + read * 4 + i] = numbers[i];
    }
}
