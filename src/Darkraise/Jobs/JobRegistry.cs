using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Darkraise.Serialization;

namespace Darkraise.Jobs;

internal sealed class JobRegistryEntry(
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)]
        Type jobType,
    string storedName,
    Type? argsType,
    Func<IJob, string?, JsonSerializerOptions, JobContext, CancellationToken, Task> invoke
)
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)]
    public Type JobType { get; } = jobType;

    public string StoredName { get; } = storedName;

    public Type? ArgsType { get; } = argsType;

    public string? ArgsStoredName { get; } = argsType is null ? null : JobTypeResolver.GetTypeName(argsType);

    public Func<IJob, string?, JsonSerializerOptions, JobContext, CancellationToken, Task> Invoke { get; } = invoke;
}

internal sealed class JobRegistry
{
    private static readonly string[] VersionParts = [", Version=", ", Culture=", ", PublicKeyToken="];

    private readonly ConcurrentDictionary<Type, JobRegistryEntry> _byType = new();
    private readonly ConcurrentDictionary<string, JobRegistryEntry> _byName = new(StringComparer.Ordinal);

    public static string Normalize(string typeName)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        var result = new StringBuilder(typeName.Length);
        var i = 0;
        while (i < typeName.Length)
        {
            var partLength = VersionPartAt(typeName.AsSpan(i));
            if (partLength == 0)
            {
                result.Append(typeName[i++]);
                continue;
            }

            i += partLength;
            while (i < typeName.Length && typeName[i] is not (',' or ']'))
            {
                i++;
            }
        }

        return result.ToString();
    }

    private static int VersionPartAt(ReadOnlySpan<char> text)
    {
        foreach (var part in VersionParts)
        {
            if (text.StartsWith(part, StringComparison.Ordinal))
                return part.Length;
        }

        return 0;
    }

    public static string UnregisteredMessage(string storedJobName) =>
        $"Cannot resolve job type: {storedJobName}; register it with AddJob";

    public bool TryGet(string storedJobName, [MaybeNullWhen(false)] out JobRegistryEntry entry) =>
        _byName.TryGetValue(Normalize(storedJobName), out entry);

    public bool Contains(Type jobType) => _byType.ContainsKey(jobType);

    public bool TryGet(Type jobType, [MaybeNullWhen(false)] out JobRegistryEntry entry) =>
        _byType.TryGetValue(jobType, out entry);

    public void Add<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TJob
    >()
        where TJob : class, IJob
    {
        if (typeof(TJob).GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJob<>)))
        {
            throw new InvalidOperationException(
                $"{typeof(TJob).FullName} implements IJob<TArgs>; register it with AddJob<TJob, TArgs>()"
            );
        }

        Add(
            new JobRegistryEntry(
                typeof(TJob),
                JobTypeResolver.GetTypeName<TJob>(),
                null,
                static (job, _, _, context, ct) => job.ExecuteAsync(context, ct)
            )
        );
    }

    public void Add<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TJob,
        TArgs
    >()
        where TJob : class, IJob<TArgs>
    {
        Add(new JobRegistryEntry(typeof(TJob), JobTypeResolver.GetTypeName<TJob>(), typeof(TArgs), InvokeTyped<TArgs>));
    }

    private static Task InvokeTyped<TArgs>(
        IJob job,
        string? serializedArgs,
        JsonSerializerOptions options,
        JobContext context,
        CancellationToken cancellationToken
    )
    {
        if (
            serializedArgs is not null
            && JsonSerializer.Deserialize(serializedArgs, JsonResolution.For<TArgs>(options)) is { } args
        )
        {
            return ((IJob<TArgs>)job).ExecuteAsync(args, context, cancellationToken);
        }

        return job.ExecuteAsync(context, cancellationToken);
    }

    internal void Add(JobRegistryEntry entry)
    {
        var name = Normalize(entry.StoredName);
        if (_byName.TryGetValue(name, out var named) && named.JobType != entry.JobType)
        {
            throw new InvalidOperationException(
                $"Job type {entry.JobType.AssemblyQualifiedName} has the stored name {entry.StoredName}, "
                    + $"which is already registered for {named.JobType.AssemblyQualifiedName}"
            );
        }

        var existing = _byType.GetOrAdd(entry.JobType, entry);
        if (existing.ArgsType != entry.ArgsType)
        {
            throw new InvalidOperationException(
                $"Job type {entry.JobType.FullName} is already registered with arguments {existing.ArgsType?.FullName}; "
                    + $"cannot register {entry.ArgsType?.FullName}"
            );
        }

        _byName.TryAdd(name, existing);
    }
}
