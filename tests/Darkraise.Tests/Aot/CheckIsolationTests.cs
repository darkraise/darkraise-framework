using System.Reflection;
using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging;
using Darkraise.Imaging.Tests.Architecture;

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
            nameof(Program) + ".*",
            nameof(CheckContext) + "." + nameof(CheckContext.CreateTempDirectory),
            nameof(CheckContext) + "." + nameof(CheckContext.WriteFile),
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
                string ownerType = owner.Split('.')[0];
                bool reaches = type is not null && (Reaches(ownerType, type) || OpensItsOwnSocket(member));
                if (reaches && !allowed.Contains(owner) && !allowed.Contains(ownerType + ".*"))
                    problems.Add($"{owner} references {type!.FullName}.{member.Name}");
                if (member is MethodInfo called && called == create)
                    creators.Add(owner);
            }
        }

        Assert.Empty(problems);
        Assert.Equal([nameof(EngineChecks) + "." + nameof(EngineChecks.CreateRuntime)], creators);
    }

    [Theory]
    [InlineData("NetChecks", typeof(HttpClient), false)]
    [InlineData("ExtensionsChecks", typeof(System.Net.Http.Headers.MediaTypeHeaderValue), false)]
    [InlineData("NetChecks", typeof(System.Net.HttpStatusCode), false)]
    [InlineData("NetChecks", typeof(SocketsHttpHandler), true)]
    [InlineData("ExtensionsChecks", typeof(HttpClientHandler), true)]
    [InlineData("IoChecks", typeof(HttpClient), true)]
    [InlineData("NetChecks", typeof(System.Net.Sockets.Socket), true)]
    [InlineData("NetChecks", typeof(File), true)]
    [InlineData("WebNetworkChecks", typeof(System.Net.IPAddress), false)]
    [InlineData("WebNetworkChecks", typeof(System.Net.IPEndPoint), false)]
    [InlineData("WebNetworkChecks", typeof(System.Net.Dns), true)]
    [InlineData("WebNetworkChecks", typeof(System.Net.Sockets.Socket), true)]
    [InlineData("WebNetworkChecks", typeof(HttpClient), true)]
    [InlineData("NetChecks", typeof(System.Net.IPAddress), true)]
    public void Net_types_are_allowed_only_in_the_http_checks(string ownerType, Type type, bool expected)
    {
        Assert.Equal(expected, Reaches(ownerType, type));
    }

    [Fact]
    public void An_http_client_takes_a_handler()
    {
        Assert.True(OpensItsOwnSocket(typeof(HttpClient).GetConstructor(Type.EmptyTypes)!));
        Assert.False(OpensItsOwnSocket(typeof(HttpClient).GetConstructor([typeof(HttpMessageHandler)])!));
        Assert.False(OpensItsOwnSocket(typeof(HttpClient).GetConstructor([typeof(HttpMessageHandler), typeof(bool)])!));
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

    internal static bool Reaches(string ownerType, Type type)
    {
        if (FileSystemTypes.Contains(type))
            return true;
        if (!(type.Namespace ?? "").StartsWith("System.Net", StringComparison.Ordinal))
            return false;
        // An address opens nothing, with a port or without: the check gives the network its connections in memory.
        if (ownerType == nameof(WebNetworkChecks))
            return type != typeof(System.Net.IPAddress) && type != typeof(System.Net.IPEndPoint);
        if (ownerType is not (nameof(NetChecks) or nameof(ExtensionsChecks)))
            return true;
        if (type == typeof(HttpClientHandler) || type == typeof(SocketsHttpHandler))
            return true;
        return type.Namespace is not ("System.Net.Http" or "System.Net.Http.Headers")
            && type != typeof(System.Net.HttpStatusCode);
    }

    // HttpClient() builds its SocketsHttpHandler inside the BCL, so the handler type never shows in the check's IL.
    internal static bool OpensItsOwnSocket(MemberInfo member) =>
        member is ConstructorInfo constructor
        && constructor.DeclaringType == typeof(HttpClient)
        && !constructor.GetParameters().Any(p => typeof(HttpMessageHandler).IsAssignableFrom(p.ParameterType));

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
