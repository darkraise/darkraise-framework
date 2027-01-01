// Four neighbouring columns of a row, for each type that a weight can have. The numbers behind the last column are zeros.
#extension GL_EXT_shader_explicit_arithmetic_types_int8 : require

#if defined(BYTES)
const uint WORDS_PER_READ = 1;
vec4 read_columns(Words rows, uint word) { return vec4(unpack8(int(rows.at[word]))); }
#elif defined(HALVES)
const uint WORDS_PER_READ = 2;
vec4 read_columns(Words rows, uint word) { return vec4(unpackHalf2x16(rows.at[word]), unpackHalf2x16(rows.at[word + 1])); }
#else
const uint WORDS_PER_READ = 4;
vec4 read_columns(Words rows, uint word) { return Vectors(rows).at[word / 4]; }
#endif
