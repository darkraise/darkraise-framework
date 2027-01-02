using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Vulkan.Device;

/// <summary>
/// A graphics card in use, with one queue. Whoever calls a member holds <see cref="Gate"/>, because neither the queue nor the
/// command buffers may be used by two threads.
/// </summary>
internal sealed unsafe class VulkanDevice : IDisposable
{
    private const ulong WaitNanoseconds = 10_000_000_000;

    private readonly VulkanInstance _instance;
    private readonly nint _queue;
    private readonly ulong _timeline;
    private readonly ulong _commandPool;
    private ulong _submitted;
    private ulong _finished;
    private string? _whyLost;
    private bool _mayStillRun;

    private VulkanDevice(VulkanInstance instance, VulkanPhysicalDevice physical)
    {
        _instance = instance;
        Physical = physical;
        Handle = CreateHandle(instance, physical);
        nint handle = Handle;
        try
        {
            Functions = new(Find);
        }
        catch
        {
            if (Find("vkDestroyDevice") is var destroy and not 0)
                ((delegate* unmanaged<nint, void*, void>)destroy)(handle, null);
            throw;
        }

        try
        {
            nint queue;
            Functions.vkGetDeviceQueue(handle, physical.QueueFamily, 0, &queue);
            _queue = queue;

            VkSemaphoreTypeCreateInfo timeline = new() { semaphoreType = VkSemaphoreType.Timeline };
            VkSemaphoreCreateInfo semaphore = new() { pNext = &timeline };
            fixed (ulong* created = &_timeline)
                VulkanLoader.Check(Functions.vkCreateSemaphore(handle, &semaphore, null, created), "vkCreateSemaphore");
            VkCommandPoolCreateInfo pool = new()
            {
                flags = VkCommandPoolCreateFlags.ResetCommandBuffer,
                queueFamilyIndex = physical.QueueFamily,
            };
            fixed (ulong* created = &_commandPool)
                VulkanLoader.Check(Functions.vkCreateCommandPool(handle, &pool, null, created), "vkCreateCommandPool");
            Memory = new VulkanMemory(this);
        }
        catch
        {
            Destroy();
            throw;
        }

        nint Find(string name)
        {
            fixed (byte* text = VulkanLoader.NullTerminated(name))
                return instance.Functions.vkGetDeviceProcAddr(handle, text);
        }
    }

    internal VulkanPhysicalDevice Physical { get; }

    internal nint Handle { get; }

    internal VulkanDeviceFunctions Functions { get; }

    internal VulkanMemory Memory { get; }

    internal Lock Gate { get; } = new();

    internal bool IsDisposed { get; private set; }

    /// <summary>Whether the card failed. It never comes back; a new object of this class may work again.</summary>
    internal bool IsLost => _whyLost is not null;

    /// <summary>Opens the best card, or the one with the name. The failure of this result says why there is none.</summary>
    /// <param name="loader">The library of the system.</param>
    /// <param name="name"><see cref="ModelLoadOptions.GpuName"/>.</param>
    internal static OperationResult<VulkanDevice> Open(VulkanLoader loader, string? name)
    {
        OperationResult<VulkanInstance> connected = VulkanInstance.Open(loader);
        if (connected is not { Success: true, Data: { } instance })
            return OperationResult.Fail<VulkanDevice>(connected.Message!);

        VulkanDevice? device = null;
        try
        {
            OperationResult<VulkanPhysicalDevice> chosen = instance.Choose(name);
            if (chosen is not { Success: true, Data: { } physical })
                return OperationResult.Fail<VulkanDevice>(chosen.Message!);
            device = new VulkanDevice(instance, physical);
            return OperationResult.Ok(device);
        }
        catch (ComputeDeviceException e)
        {
            return OperationResult.Fail<VulkanDevice>(e.Message);
        }
        finally
        {
            if (device is null)
                instance.Dispose();
        }
    }

    internal nint CreateCommands()
    {
        VkCommandBufferAllocateInfo allocate = new()
        {
            commandPool = _commandPool,
            level = VkCommandBufferLevel.Primary,
            commandBufferCount = 1,
        };
        nint commands;
        Check(Functions.vkAllocateCommandBuffers(Handle, &allocate, &commands), "vkAllocateCommandBuffers");
        return commands;
    }

    /// <summary>Gives up commands that do not run any more.</summary>
    internal void FreeCommands(nint commands) => Functions.vkFreeCommandBuffers(Handle, _commandPool, 1, &commands);

    /// <summary>Starts to record. What the buffer held before is forgotten, so it must not be running.</summary>
    internal void Begin(nint commands, VkCommandBufferUsageFlags usage = 0)
    {
        VkCommandBufferBeginInfo begin = new() { flags = usage };
        Check(Functions.vkBeginCommandBuffer(commands, &begin), "vkBeginCommandBuffer");
    }

    internal void End(nint commands) => Check(Functions.vkEndCommandBuffer(commands), "vkEndCommandBuffer");

    /// <summary>
    /// Everything that shaders and copies wrote before is there for the shaders, copies and indirect dispatches after it, and
    /// for the host once the submission has ended.
    /// </summary>
    internal void Barrier(nint commands)
    {
        VkMemoryBarrier2 barrier = new()
        {
            srcStageMask = VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.Copy | VkPipelineStageFlags2.Clear,
            srcAccessMask = VkAccessFlags2.ShaderWrite | VkAccessFlags2.TransferWrite,
            dstStageMask =
                VkPipelineStageFlags2.ComputeShader
                | VkPipelineStageFlags2.Copy
                | VkPipelineStageFlags2.Clear
                | VkPipelineStageFlags2.DrawIndirect
                | VkPipelineStageFlags2.Host,
            dstAccessMask =
                VkAccessFlags2.ShaderRead
                | VkAccessFlags2.ShaderWrite
                | VkAccessFlags2.TransferRead
                | VkAccessFlags2.TransferWrite
                | VkAccessFlags2.IndirectCommandRead
                | VkAccessFlags2.HostRead,
        };
        VkDependencyInfo dependency = new() { memoryBarrierCount = 1, pMemoryBarriers = &barrier };
        Functions.vkCmdPipelineBarrier2(commands, &dependency);
    }

    /// <summary>The same between two calls of shaders, which the card passes sooner.</summary>
    internal void ShaderBarrier(nint commands)
    {
        VkMemoryBarrier2 barrier = new()
        {
            srcStageMask = VkPipelineStageFlags2.ComputeShader,
            srcAccessMask = VkAccessFlags2.ShaderWrite,
            dstStageMask = VkPipelineStageFlags2.ComputeShader,
            dstAccessMask = VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite,
        };
        VkDependencyInfo dependency = new() { memoryBarrierCount = 1, pMemoryBarriers = &barrier };
        Functions.vkCmdPipelineBarrier2(commands, &dependency);
    }

    /// <summary>Hands recorded commands to the card and returns at once.</summary>
    /// <returns>The number that <see cref="Wait"/> takes.</returns>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal ulong Submit(nint commands)
    {
        RequireUsable();
        VkCommandBufferSubmitInfo buffer = new() { commandBuffer = commands };
        VkSemaphoreSubmitInfo signal = new()
        {
            semaphore = _timeline,
            value = _submitted + 1,
            stageMask = VkPipelineStageFlags2.AllCommands,
        };
        VkSubmitInfo2 submit = new()
        {
            commandBufferInfoCount = 1,
            pCommandBufferInfos = &buffer,
            signalSemaphoreInfoCount = 1,
            pSignalSemaphoreInfos = &signal,
        };
        Check(Functions.vkQueueSubmit2(_queue, 1, &submit, 0), "vkQueueSubmit2");
        return ++_submitted;
    }

    /// <summary>
    /// Waits until a submission has ended. A card that ends none within ten seconds counts as lost, because the wait for one
    /// that hangs would never end.
    /// </summary>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void Wait(ulong submission)
    {
        RequireUsable();
        while (_finished < submission)
        {
            VkResult result = WaitOnce(submission);
            Check(result, "vkWaitSemaphores");
            if (result != VkResult.VK_TIMEOUT)
            {
                _finished = submission;
                return;
            }

            ulong finished;
            Check(Functions.vkGetSemaphoreCounterValue(Handle, _timeline, &finished), "vkGetSemaphoreCounterValue");
            if (finished <= _finished)
            {
                _mayStillRun = true;
                _whyLost = $"{Physical.Name} is lost: it did not end its work within {WaitNanoseconds / 1_000_000_000} seconds.";
                throw new ComputeDeviceException(_whyLost);
            }

            _finished = finished;
        }
    }

    /// <summary>
    /// Whether nothing runs any more, after a wait. Only then may memory be freed. A loss that the driver reported ends
    /// everything too.
    /// </summary>
    internal bool TryFinish()
    {
        if (!IsLost)
        {
            try
            {
                Wait(_submitted);
            }
            catch (ComputeDeviceException) { }
        }

        return _finished == _submitted || (IsLost && !_mayStillRun);
    }

    /// <exception cref="ComputeDeviceException">The result is an error. The loss of the card is remembered.</exception>
    internal void Check(VkResult result, string function)
    {
        if (result == VkResult.VK_ERROR_DEVICE_LOST)
        {
            _whyLost = $"{Physical.Name} is lost: {function} gave {result}.";
            throw new ComputeDeviceException(_whyLost);
        }

        VulkanLoader.Check(result, function);
    }

    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void RequireUsable()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_whyLost is not null)
            throw new ComputeDeviceException(_whyLost);
    }

    public void Dispose() => Dispose(null);

    /// <summary>Gives everything back once nothing runs any more.</summary>
    /// <param name="freeRest">Frees what others made on the card, before the card goes. It is not called when the card hangs.</param>
    internal void Dispose(Action? freeRest)
    {
        lock (Gate)
        {
            if (IsDisposed)
                return;
            // Freeing what a hanging card still uses would end the process, so it keeps everything.
            bool isIdle = TryFinish() || WaitOnce(_submitted) is VkResult.VK_SUCCESS or VkResult.VK_ERROR_DEVICE_LOST;
            IsDisposed = true;
            if (!isIdle)
                return;
            freeRest?.Invoke();
            Memory.Dispose();
            Destroy();
            _instance.Dispose();
        }
    }

    private VkResult WaitOnce(ulong submission)
    {
        fixed (ulong* timeline = &_timeline)
        {
            VkSemaphoreWaitInfo wait = new()
            {
                semaphoreCount = 1,
                pSemaphores = timeline,
                pValues = &submission,
            };
            return Functions.vkWaitSemaphores(Handle, &wait, WaitNanoseconds);
        }
    }

    private void Destroy()
    {
        Functions.vkDestroyCommandPool(Handle, _commandPool, null);
        Functions.vkDestroySemaphore(Handle, _timeline, null);
        Functions.vkDestroyDevice(Handle, null);
    }

    private static nint CreateHandle(VulkanInstance instance, VulkanPhysicalDevice physical)
    {
        float priority = 1;
        VkDeviceQueueCreateInfo queue = new()
        {
            queueFamilyIndex = physical.QueueFamily,
            queueCount = 1,
            pQueuePriorities = &priority,
        };
        uint float16 = physical.HasFloat16 ? 1u : 0;
        VkPhysicalDeviceVulkan13Features features13 = new()
        {
            synchronization2 = 1,
            maintenance4 = 1,
            shaderIntegerDotProduct = physical.HasIntegerDots ? 1u : 0,
        };
        VkPhysicalDeviceVulkan12Features features12 = new()
        {
            pNext = &features13,
            bufferDeviceAddress = 1,
            timelineSemaphore = 1,
            scalarBlockLayout = 1,
            shaderInt8 = 1,
            shaderFloat16 = float16,
        };
        VkPhysicalDeviceVulkan11Features features11 = new() { pNext = &features12, storageBuffer16BitAccess = float16 };
        VkPhysicalDeviceFeatures2 features = new() { pNext = &features11 };
        VkDeviceCreateInfo create = new()
        {
            pNext = &features,
            queueCreateInfoCount = 1,
            pQueueCreateInfos = &queue,
        };
        nint handle;
        VulkanLoader.Check(instance.Functions.vkCreateDevice(physical.Handle, &create, null, &handle), "vkCreateDevice");
        return handle;
    }
}
