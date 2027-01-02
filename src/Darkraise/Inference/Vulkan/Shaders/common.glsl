// What every shader starts with. Buffers are reached by their address, never through descriptors. Rows lie a number of 32-bit
// words apart that is a multiple of four, so that four of them can be read at once.
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_control_flow_attributes : require
#extension GL_EXT_scalar_block_layout : require

layout(local_size_x_id = 0) in;

layout(buffer_reference, scalar, buffer_reference_align = 4) buffer Floats { float at[]; };
layout(buffer_reference, scalar, buffer_reference_align = 16) buffer Vectors { vec4 at[]; };
layout(buffer_reference, scalar, buffer_reference_align = 4) buffer Words { uint at[]; };
layout(buffer_reference, scalar, buffer_reference_align = 16) readonly buffer Fours { uvec4 at[]; };
layout(buffer_reference, scalar, buffer_reference_align = 4) readonly buffer Integers { int at[]; };
