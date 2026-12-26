using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Win32UI.Automation.Process;

// Stands in for a console program in the tests of ConsoleProgram. A held program writes its id to the file named last,
// so a test can find it and end it.
var output = Console.OpenStandardOutput();
switch (args)
{
    case ["write", var count]:
        var bytes = new byte[int.Parse(count, CultureInfo.InvariantCulture)];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)i;
        output.Write(bytes);
        Array.Reverse(bytes);
        Console.OpenStandardError().Write(bytes);
        return 7;

    case ["read"]:
        using (var input = new MemoryStream())
        {
            Console.OpenStandardInput().CopyTo(input);
            Print($"read {input.Length}");
        }
        return 0;

    case ["echo", .. var words]:
        Print(string.Join('\n', [Environment.CurrentDirectory, .. words]));
        return 0;

    case ["hold", var file]:
        Hold(file);
        return 0;

    // Ends at once and leaves a program running that inherited its output.
    case ["leave", var heldFile]:
        StartHeld(heldFile);
        Print("left");
        return 0;

    case ["hold-both", var file, var heldFile]:
        StartHeld(heldFile);
        Hold(file);
        return 0;

    // Writes to one of its outputs without end, in blocks larger than a pipe holds.
    case ["flood", var stream, var file]:
        Mark(file);
        using (var flooded = stream == "error" ? Console.OpenStandardError() : output)
        {
            var block = new byte[100_000];
            while (true)
                flooded.Write(block);
        }

    // Starts the other program outside its own job, as launchers do.
    case ["hold-both-apart", var file, var heldFile]:
        DetachedProcess.Start(Environment.ProcessPath!, ["hold", heldFile]);
        Hold(file);
        return 0;

    // Waits for a line, so that the test can put this process into a job first.
    case ["run" or "run-ending-started", var program, .. var arguments]:
        Console.ReadLine();
        var limits = new ConsoleLimits { Timeout = TimeSpan.FromSeconds(60), EndStarted = args[0] == "run-ending-started" };
        var ran = await ConsoleProgram.RunAsync(program, arguments, null, limits, CancellationToken.None);
        output.Write(ran.Output);
        return ran.ExitCode;

    default:
        Console.Error.WriteLine("Darkraise.Win32UI.Tests.ConsoleHost only runs as a console program of the tests.");
        return 2;
}

void Print(string text) => output.Write(Encoding.UTF8.GetBytes(text));

static void Hold(string file)
{
    Mark(file);
    Thread.Sleep(TimeSpan.FromSeconds(60));
}

static void Mark(string file)
{
    // Moved into place whole, because the test looks for the file all the while and cannot read one that is being written.
    var unfinished = file + ".new";
    File.WriteAllText(unfinished, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    File.Move(unfinished, file);
}

static void StartHeld(string file) =>
    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["hold", file]) { UseShellExecute = false })!.Dispose();
