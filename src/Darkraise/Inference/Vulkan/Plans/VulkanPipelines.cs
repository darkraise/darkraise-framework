using System.Reflection;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Inference.Vulkan.Shaders;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>A shader with the numbers that are compiled into it.</summary>
/// <param name="module">The module's name in <see cref="ShaderModules"/>.</param>
/// <param name="constants">The values of the specialization constants 0, 1 and so on. The first is the size of a group.</param>
internal sealed class ShaderVariant(string module, params uint[] constants) : IEquatable<ShaderVariant>
{
    internal string Module { get; } = module;

    internal uint[] Constants { get; } = constants;

    public bool Equals(ShaderVariant? other) =>
        other is not null && Module == other.Module && Constants.AsSpan().SequenceEqual(other.Constants);

    public override bool Equals(object? obj) => Equals(obj as ShaderVariant);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Module);
        foreach (uint constant in Constants)
            hash.Add(constant);
        return hash.ToHashCode();
    }

    public override string ToString() => $"{Module}({string.Join(", ", Constants)})";
}

/// <summary>The shaders that were compiled for a card, each once. Whoever calls a member holds the lock of the card.</summary>
internal sealed unsafe class VulkanPipelines
{
    private static readonly Lazy<ShaderModules> Modules = new(ReadModules);

    private readonly VulkanDevice _device;
    private readonly Dictionary<ShaderVariant, ulong> _pipelines = [];

    /// <exception cref="ComputeDeviceException">The driver failed.</exception>
    internal VulkanPipelines(VulkanDevice device)
    {
        _device = device;
        VkPushConstantRange range = new() { stageFlags = VkShaderStageFlags.Compute, size = PushConstants.MaxBytes };
        VkPipelineLayoutCreateInfo create = new() { pushConstantRangeCount = 1, pPushConstantRanges = &range };
        ulong layout;
        device.Check(device.Functions.vkCreatePipelineLayout(device.Handle, &create, null, &layout), "vkCreatePipelineLayout");
        Layout = layout;
    }

    /// <summary>The layout of every pipeline: one block of constants, and no descriptors.</summary>
    internal ulong Layout { get; }

    internal ulong this[ShaderVariant variant] => _pipelines[variant];

    /// <summary>
    /// Compiles those that are missing, on several threads, because a driver without them in its cache takes about 20 ms for one.
    /// </summary>
    /// <exception cref="ComputeDeviceException">The driver failed.</exception>
    internal void Require(IEnumerable<ShaderVariant> variants)
    {
        ShaderVariant[] missing = [.. variants.Distinct().Where(variant => !_pipelines.ContainsKey(variant))];
        ulong[] created = new ulong[missing.Length];
        int next = -1;
        Exception? failure = null;
        Thread[] helpers = new Thread[Math.Max(0, Math.Min(Environment.ProcessorCount, missing.Length) - 1)];
        for (int i = 0; i < helpers.Length; i++)
        {
            helpers[i] = new Thread(Work) { IsBackground = true, Name = "Darkraise inference shaders" };
            helpers[i].Start();
        }

        Work();
        foreach (Thread helper in helpers)
            helper.Join();
        for (int i = 0; i < missing.Length; i++)
        {
            if (created[i] != 0)
                _pipelines.Add(missing[i], created[i]);
        }

        if (failure is not null)
            throw new ComputeDeviceException(failure.Message, failure);

        void Work()
        {
            for (int i = Interlocked.Increment(ref next); i < missing.Length; i = Interlocked.Increment(ref next))
            {
                try
                {
                    created[i] = Create(missing[i]);
                }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref failure, e, null);
                }
            }
        }
    }

    /// <summary>Gives everything back. Nothing runs on the card any more.</summary>
    internal void Free()
    {
        foreach (ulong pipeline in _pipelines.Values)
            _device.Functions.vkDestroyPipeline(_device.Handle, pipeline, null);
        _pipelines.Clear();
        _device.Functions.vkDestroyPipelineLayout(_device.Handle, Layout, null);
    }

    private ulong Create(ShaderVariant variant)
    {
        VulkanDeviceFunctions functions = _device.Functions;
        uint[] words = Modules.Value.Words[variant.Module];
        ulong module;
        fixed (uint* code = words)
        {
            VkShaderModuleCreateInfo create = new() { codeSize = (nuint)words.Length * sizeof(uint), pCode = code };
            _device.Check(functions.vkCreateShaderModule(_device.Handle, &create, null, &module), "vkCreateShaderModule");
        }

        var entries = new VkSpecializationMapEntry[variant.Constants.Length];
        for (int i = 0; i < entries.Length; i++)
            entries[i] = new()
            {
                constantID = (uint)i,
                offset = (uint)i * sizeof(uint),
                size = sizeof(uint),
            };
        try
        {
            fixed (byte* main = "main\0"u8)
            fixed (uint* constants = variant.Constants)
            fixed (VkSpecializationMapEntry* map = entries)
            {
                VkSpecializationInfo values = new()
                {
                    mapEntryCount = (uint)entries.Length,
                    pMapEntries = map,
                    dataSize = (nuint)entries.Length * sizeof(uint),
                    pData = constants,
                };
                VkComputePipelineCreateInfo create = new()
                {
                    layout = Layout,
                    stage = new()
                    {
                        stage = VkShaderStageFlags.Compute,
                        module = module,
                        pName = main,
                        pSpecializationInfo = &values,
                    },
                };
                ulong pipeline;
                _device.Check(
                    functions.vkCreateComputePipelines(_device.Handle, 0, 1, &create, null, &pipeline),
                    "vkCreateComputePipelines"
                );
                return pipeline;
            }
        }
        finally
        {
            functions.vkDestroyShaderModule(_device.Handle, module, null);
        }
    }

    private static ShaderModules ReadModules()
    {
        using Stream file = typeof(VulkanPipelines).Assembly.GetManifestResourceStream("Darkraise.Inference.Vulkan.shaders.bin")!;
        return ShaderModules.Read(file);
    }
}
