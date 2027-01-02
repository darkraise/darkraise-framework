// The sum of what the invocations of a group have.
#extension GL_KHR_shader_subgroup_arithmetic : require

shared float parts[gl_WorkGroupSize.x];

float sum_of_group(float part) {
    float sum = subgroupAdd(part);
    if (subgroupElect())
        parts[gl_SubgroupID] = sum;
    barrier();
    sum = 0;
    for (uint i = 0; i < gl_NumSubgroups; i++)
        sum += parts[i];
    barrier();
    return sum;
}
