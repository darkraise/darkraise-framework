using System.Reflection;
using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Testing.Trx;

namespace Darkraise.Tests.Aot;

public sealed class CheckIsolationTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] FileSystemTypes =
    [
        typeof(File),
        typeof(FileStream),
        typeof(Directory),
        typeof(FileInfo),
        typeof(DirectoryInfo),
    ];

    [Fact]
    public void No_check_reaches_the_file_system_or_the_network()
    {
        string[] allowed =
        [
            nameof(TrxReport) + ".*",
            nameof(Program) + ".*",
            nameof(CheckContext) + "." + nameof(CheckContext.CreateTempDirectory),
            nameof(CheckContext) + "." + nameof(CheckContext.Dispose),
        ];
        MethodInfo create = typeof(EngineRuntime).GetMethod(nameof(EngineRuntime.Create))!;
        List<string> problems = [];
        HashSet<string> creators = [];

        foreach ((string owner, MethodBase method) in Methods())
        {
            foreach (MemberInfo member in IlTypeReferences.Members(method))
            {
                Type? type = member as Type ?? member.DeclaringType;
                bool reaches =
                    type is not null
                    && (
                        FileSystemTypes.Contains(type)
                        || (type.Namespace ?? "").StartsWith("System.Net", StringComparison.Ordinal)
                    );
                string ownerType = owner.Split('.')[0];
                if (reaches && !allowed.Contains(owner) && !allowed.Contains(ownerType + ".*"))
                    problems.Add($"{owner} references {type!.FullName}.{member.Name}");
                if (member is MethodInfo called && called == create)
                    creators.Add(owner);
            }
        }

        Assert.Empty(problems);
        Assert.Equal([nameof(EngineChecks) + "." + nameof(EngineChecks.CreateRuntime)], creators);
    }

    [Fact]
    public async Task The_engine_runtime_lives_in_the_check_directory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-aot-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            EngineOptions options = EngineChecks.OptionsFor(directory);
            Assert.StartsWith(directory + Path.DirectorySeparatorChar, options.ScratchDirectory, StringComparison.Ordinal);
            Assert.StartsWith(
                directory + Path.DirectorySeparatorChar,
                options.Recovery.RecoveryDirectory,
                StringComparison.Ordinal
            );
            Assert.Equal("darkraise-aot", options.ApplicationName);

            EngineRuntime runtime = EngineChecks.CreateRuntime(directory);
            await runtime.DisposeAsync();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static IEnumerable<(string Owner, MethodBase Method)> Methods()
    {
        foreach (Type type in typeof(Darkraise.AotTests.Program).Assembly.GetTypes())
        {
            Type outermost = type;
            while (outermost.DeclaringType is { } declaring)
                outermost = declaring;

            IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
            foreach (MethodBase method in methods)
                yield return (outermost.Name + "." + SourceName(type, method), method);
        }
    }

    private static string SourceName(Type type, MethodBase method)
    {
        if (Generated(method.Name) is { } fromMethod)
            return fromMethod;
        for (Type? t = type; t?.DeclaringType is not null; t = t.DeclaringType)
        {
            if (Generated(t.Name) is { } fromType)
                return fromType;
        }

        return method.Name;
    }

    private static string? Generated(string name)
    {
        int open = name.IndexOf('<', StringComparison.Ordinal);
        int close = name.IndexOf('>', StringComparison.Ordinal);
        return open == 0 && close > 1 ? name[1..close] : null;
    }
}
