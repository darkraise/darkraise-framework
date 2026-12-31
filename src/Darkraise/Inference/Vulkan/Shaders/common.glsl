// What every shader starts with. Buffers are reached by their address, never through descriptors.
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_scalar_block_layout : require

layout(local_size_x_id = 0) in;

layout(buffer_reference, scalar, buffer_reference_align = 4) readonly buffer FloatsIn { float at[]; };
layout(buffer_reference, scalar, buffer_reference_align = 4) writeonly buffer FloatsOut { float at[]; };
