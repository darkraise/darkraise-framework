namespace Darkraise.Games.DontStarve.Lua;

/// <summary>The Lua 5.1 keywords and standard library, written out because the game does not define them. A member
/// with null parameters is a constant.</summary>
internal static class LuaStdLib
{
    private const string Spec = """
        assert(v, message)
        collectgarbage(opt, arg)
        dofile(filename)
        error(message, level)
        getfenv(f)
        getmetatable(object)
        ipairs(t)
        load(func, chunkname)
        loadfile(filename)
        loadstring(string, chunkname)
        module(name, ...)
        next(table, index)
        pairs(t)
        pcall(f, ...)
        print(...)
        rawequal(v1, v2)
        rawget(table, index)
        rawset(table, index, value)
        require(modname)
        select(index, ...)
        setfenv(f, table)
        setmetatable(table, metatable)
        tonumber(e, base)
        tostring(e)
        type(v)
        unpack(list, i, j)
        xpcall(f, err)
        string.byte(s, i, j)
        string.char(...)
        string.dump(function)
        string.find(s, pattern, init, plain)
        string.format(formatstring, ...)
        string.gmatch(s, pattern)
        string.gsub(s, pattern, repl, n)
        string.len(s)
        string.lower(s)
        string.match(s, pattern, init)
        string.rep(s, n)
        string.reverse(s)
        string.sub(s, i, j)
        string.upper(s)
        table.concat(table, sep, i, j)
        table.insert(table, pos, value)
        table.maxn(table)
        table.remove(table, pos)
        table.sort(table, comp)
        math.abs(x)
        math.acos(x)
        math.asin(x)
        math.atan(x)
        math.atan2(y, x)
        math.ceil(x)
        math.cos(x)
        math.cosh(x)
        math.deg(x)
        math.exp(x)
        math.floor(x)
        math.fmod(x, y)
        math.frexp(x)
        math.huge
        math.ldexp(m, e)
        math.log(x)
        math.log10(x)
        math.max(x, ...)
        math.min(x, ...)
        math.modf(x)
        math.pi
        math.pow(x, y)
        math.rad(x)
        math.random(m, n)
        math.randomseed(x)
        math.sin(x)
        math.sinh(x)
        math.sqrt(x)
        math.tan(x)
        math.tanh(x)
        os.clock()
        os.date(format, time)
        os.difftime(t2, t1)
        os.execute(command)
        os.exit(code)
        os.getenv(varname)
        os.remove(filename)
        os.rename(oldname, newname)
        os.setlocale(locale, category)
        os.time(table)
        os.tmpname()
        io.close(file)
        io.flush()
        io.input(file)
        io.lines(filename)
        io.open(filename, mode)
        io.output(file)
        io.popen(prog, mode)
        io.read(...)
        io.tmpfile()
        io.type(obj)
        io.write(...)
        io.stdin
        io.stdout
        io.stderr
        coroutine.create(f)
        coroutine.resume(co, ...)
        coroutine.running()
        coroutine.status(co)
        coroutine.wrap(f)
        coroutine.yield(...)
        """;

    private static readonly (
        Dictionary<string, string[]> Base,
        Dictionary<string, Dictionary<string, string[]?>> Libraries
    ) Parsed = Parse();

    public static IReadOnlyList<string> Keywords { get; } =
    [
        "and",
        "break",
        "do",
        "else",
        "elseif",
        "end",
        "false",
        "for",
        "function",
        "if",
        "in",
        "local",
        "nil",
        "not",
        "or",
        "repeat",
        "return",
        "then",
        "true",
        "until",
        "while",
    ];

    public static IReadOnlyDictionary<string, string[]> BaseFunctions => Parsed.Base;

    public static IReadOnlyDictionary<string, Dictionary<string, string[]?>> Libraries => Parsed.Libraries;

    private static (Dictionary<string, string[]>, Dictionary<string, Dictionary<string, string[]?>>) Parse()
    {
        var baseFunctions = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var libraries = new Dictionary<string, Dictionary<string, string[]?>>(StringComparer.Ordinal);
        foreach (string raw in Spec.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
                continue;
            int paren = line.IndexOf('(');
            string qualified = paren < 0 ? line : line[..paren];
            string[]? parameters =
                paren < 0
                    ? null
                    : line[(paren + 1)..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int dot = qualified.IndexOf('.');
            if (dot < 0)
            {
                baseFunctions[qualified] = parameters ?? [];
                continue;
            }
            string library = qualified[..dot];
            if (!libraries.TryGetValue(library, out var members))
            {
                members = new Dictionary<string, string[]?>(StringComparer.Ordinal);
                libraries[library] = members;
            }
            members[qualified[(dot + 1)..]] = parameters;
        }
        return (baseFunctions, libraries);
    }
}
