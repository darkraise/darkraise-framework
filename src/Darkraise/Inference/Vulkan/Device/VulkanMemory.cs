using System.Buffers;
using System.Globalization;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Vulkan.Device;

/// <summary>
/// The card's own memory, and the ways into and out of it. Small regions share blocks, because a driver allows only a few
/// thousand allocations; a large one has a block of its own, so that little is left over.
/// </summary>
internal sealed unsafe class VulkanMemory(VulkanDevice device) : IDisposable
{
    internal const int Alignment = 64;
    internal const int StagingBytes = 32 << 20;
    private const int StagingBuffers = 3;
    private const long SharedBlockBytes = 64L << 20;
    private const long LargeRegionBytes = 8L << 20;
    private const double UsableShareOfFreeMemory = 0.95;

    private readonly List<Block> _blocks = [];
    private readonly List<Staging> _uploads = [];
    private Staging? _readback;
    private int _nextUpload;

    /// <summary>The lock of the card.</summary>
    internal Lock Gate => device.Gate;

    /// <summary>Null when so many bytes fit into the memory that is free now, else the reason with both numbers.</summary>
    internal string? WhyTooLarge(Int128 bytes)
    {
        VulkanPhysicalDevice card = device.Physical;
        long usable = (long)(card.ReadFreeMemory() * UsableShareOfFreeMemory);
        return bytes <= usable
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"The model needs {Gibibytes((double)bytes):F1} GiB of memory, but may use {Gibibytes(usable):F1} of the {Gibibytes(card.MemoryBytes):F1} GiB of {card.Name}."
            );
    }

    /// <summary>Takes memory on the card. What it holds is undefined.</summary>
    /// <param name="bytes">The size, which is filled up to a multiple of <see cref="Alignment"/>.</param>
    /// <param name="purpose">What it is for, for the message when there is no memory.</param>
    /// <exception cref="ComputeDeviceException">There is not so much memory.</exception>
    internal VulkanRegion Allocate(Int128 bytes, string purpose)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        lock (device.Gate)
        {
            device.RequireUsable();
            Int128 filled = (bytes + Alignment - 1) / Alignment * Alignment;
            Block? block = null;
            if (filled <= LargeRegionBytes)
                block = _blocks.Find(b => b.IsShared && b.Buffer.Bytes - b.Used >= filled);
            if (block is null)
            {
                bool isShared = filled <= LargeRegionBytes;
                VulkanBuffer buffer = new(device, isShared ? SharedBlockBytes : filled, VulkanMemoryKind.Card, purpose);
                block = new Block(buffer, isShared);
                _blocks.Add(block);
            }

            VulkanRegion region = new(this, block, block.Used, (long)bytes);
            block.Used += (long)filled;
            block.Regions++;
            return region;
        }
    }

    /// <summary>
    /// Writes a whole region, in pieces that are ready on the host while the card still copies the ones before. It returns
    /// before the last piece has arrived; what is submitted later sees all of it.
    /// </summary>
    /// <param name="target">The region.</param>
    /// <param name="unit">The bytes that must stay together, such as a row; every piece is a multiple of them.</param>
    /// <param name="fill">Gets the place of a piece and its first byte in the region.</param>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void Upload(VulkanRegion target, int unit, SpanAction<byte, long> fill)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(unit, StagingBytes);
        lock (device.Gate)
        {
            RequireOwn(target);
            if (target.Bytes % unit != 0)
                throw new ArgumentException($"The region has {target.Bytes} bytes, which is no multiple of {unit}.");
            int largest = StagingBytes / unit * unit;
            for (long offset = 0; offset < target.Bytes; )
            {
                Staging staging = NextUpload();
                device.Wait(staging.Submission);
                int bytes = (int)Math.Min(largest, target.Bytes - offset);
                fill(new Span<byte>(staging.Buffer.Start, bytes), offset);
                VkBufferCopy copy = new() { dstOffset = (ulong)(target.Offset + offset), size = (ulong)bytes };
                staging.Submission = Copy(staging.Commands, staging.Buffer, target.Block.Buffer, copy);
                offset += bytes;
            }
        }
    }

    /// <summary>Reads a part of a region, after everything that was submitted before.</summary>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void Read(VulkanRegion source, long offset, Span<byte> target)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(target.Length, source.Bytes - offset);
        lock (device.Gate)
        {
            RequireOwn(source);
            _readback ??= CreateStaging(VulkanMemoryKind.Readback);
            while (!target.IsEmpty)
            {
                int bytes = Math.Min(target.Length, StagingBytes);
                VkBufferCopy copy = new() { srcOffset = (ulong)(source.Offset + offset), size = (ulong)bytes };
                device.Wait(Copy(_readback.Commands, source.Block.Buffer, _readback.Buffer, copy));
                new ReadOnlySpan<byte>(_readback.Buffer.Start, bytes).CopyTo(target);
                target = target[bytes..];
                offset += bytes;
            }
        }
    }

    /// <summary>Fills a region with zeros. What is submitted later sees them.</summary>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void Clear(VulkanRegion target)
    {
        lock (device.Gate)
        {
            RequireOwn(target);
            Staging staging = NextUpload();
            device.Wait(staging.Submission);
            ulong filled = (ulong)((target.Bytes + Alignment - 1) / Alignment * Alignment);
            device.Begin(staging.Commands, VkCommandBufferUsageFlags.OneTimeSubmit);
            device.Barrier(staging.Commands);
            device.Functions.vkCmdFillBuffer(staging.Commands, target.Block.Buffer.Handle, (ulong)target.Offset, filled, 0);
            device.Barrier(staging.Commands);
            device.End(staging.Commands);
            staging.Submission = device.Submit(staging.Commands);
        }
    }

    /// <summary>Copies bytes inside a region, one part after the other. A part may overlap the place it goes to.</summary>
    /// <param name="region">The region.</param>
    /// <param name="parts">Where each part is, where it goes and how long it is; all inside the region.</param>
    /// <exception cref="ComputeDeviceException">The card is lost.</exception>
    internal void Move(VulkanRegion region, ReadOnlySpan<(long Source, long Target, long Bytes)> parts)
    {
        lock (device.Gate)
        {
            RequireOwn(region);
            foreach ((long source, long target, long bytes) in parts)
            {
                if (Math.Abs(source - target) >= bytes)
                {
                    Staging staging = NextUpload();
                    device.Wait(staging.Submission);
                    staging.Submission = Copy(
                        staging.Commands,
                        region.Block.Buffer,
                        region.Block.Buffer,
                        Place(source, target, bytes)
                    );
                    continue;
                }

                // The pieces go through other memory, in the order in which none overwrites a later one.
                for (long done = 0; done < bytes; )
                {
                    long piece = Math.Min(StagingBytes, bytes - done);
                    long start = target < source ? done : bytes - done - piece;
                    Staging staging = NextUpload();
                    device.Wait(staging.Submission);
                    VkBufferCopy away = new() { srcOffset = (ulong)(region.Offset + source + start), size = (ulong)piece };
                    VkBufferCopy back = new() { dstOffset = (ulong)(region.Offset + target + start), size = (ulong)piece };
                    device.Begin(staging.Commands, VkCommandBufferUsageFlags.OneTimeSubmit);
                    AddCopy(staging.Commands, region.Block.Buffer, staging.Buffer, away);
                    AddCopy(staging.Commands, staging.Buffer, region.Block.Buffer, back);
                    device.End(staging.Commands);
                    staging.Submission = device.Submit(staging.Commands);
                    done += piece;
                }
            }
        }

        VkBufferCopy Place(long source, long target, long bytes) =>
            new()
            {
                srcOffset = (ulong)(region.Offset + source),
                dstOffset = (ulong)(region.Offset + target),
                size = (ulong)bytes,
            };
    }

    /// <summary>Frees everything. Nothing runs on the card any more.</summary>
    public void Dispose()
    {
        foreach (Block block in _blocks)
            block.Buffer.Free();
        foreach (Staging staging in _uploads)
            staging.Buffer.Free();
        _readback?.Buffer.Free();
        _blocks.Clear();
        _uploads.Clear();
        _readback = null;
    }

    internal void Release(VulkanRegion region)
    {
        lock (device.Gate)
        {
            if (region.IsDisposed)
                return;
            region.IsDisposed = true;
            Block block = region.Block;
            if (--block.Regions > 0 || device.IsDisposed || !device.TryFinish())
                return;
            _blocks.Remove(block);
            block.Buffer.Free();
        }
    }

    private ulong Copy(nint commands, VulkanBuffer source, VulkanBuffer target, VkBufferCopy copy)
    {
        device.Begin(commands, VkCommandBufferUsageFlags.OneTimeSubmit);
        AddCopy(commands, source, target, copy);
        device.End(commands);
        return device.Submit(commands);
    }

    private void AddCopy(nint commands, VulkanBuffer source, VulkanBuffer target, VkBufferCopy copy)
    {
        device.Barrier(commands);
        device.Functions.vkCmdCopyBuffer(commands, source.Handle, target.Handle, 1, &copy);
        device.Barrier(commands);
    }

    private Staging NextUpload()
    {
        if (_uploads.Count < StagingBuffers)
        {
            _uploads.Add(CreateStaging(VulkanMemoryKind.Upload));
            return _uploads[^1];
        }

        Staging next = _uploads[_nextUpload];
        _nextUpload = (_nextUpload + 1) % StagingBuffers;
        return next;
    }

    private Staging CreateStaging(VulkanMemoryKind kind) =>
        new(device.CreateCommands(), new VulkanBuffer(device, StagingBytes, kind, "the room for copies"));

    private void RequireOwn(VulkanRegion region)
    {
        device.RequireUsable();
        ObjectDisposedException.ThrowIf(region.IsDisposed, region);
        if (!_blocks.Contains(region.Block))
            throw new ArgumentException("The region belongs to another card.");
    }

    private static double Gibibytes(double bytes) => bytes / (1L << 30);

    internal sealed class Block(VulkanBuffer buffer, bool isShared)
    {
        internal VulkanBuffer Buffer { get; } = buffer;

        internal bool IsShared { get; } = isShared;

        internal long Used { get; set; }

        internal int Regions { get; set; }
    }

    private sealed class Staging(nint commands, VulkanBuffer buffer)
    {
        internal nint Commands { get; } = commands;

        internal VulkanBuffer Buffer { get; } = buffer;

        internal ulong Submission { get; set; }
    }
}

/// <summary>A piece of the card's memory that belongs to one weight, state or plan.</summary>
internal sealed class VulkanRegion(VulkanMemory memory, VulkanMemory.Block block, long offset, long bytes) : IDisposable
{
    internal VulkanMemory.Block Block { get; } = block;

    /// <summary>Where it starts in the buffer of its block.</summary>
    internal long Offset { get; } = offset;

    internal long Bytes { get; } = bytes;

    /// <summary>Where shaders find it.</summary>
    internal ulong Address => Block.Buffer.Address + (ulong)Offset;

    internal bool IsDisposed { get; set; }

    /// <summary>Gives the memory back, after everything that runs has ended.</summary>
    public void Dispose() => memory.Release(this);
}
