using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Logging;

namespace Darkraise.Inference.Cli;

internal static class Program
{
    private const string Usage = """
        usage: darklm info MODEL
               darklm translate MODEL [TEXT]...     without a text, the lines of the standard input or of --file FILE;
                                                    a .json file is a list of texts and gives a list of translations
               darklm translate MODEL --file QUEST --out QUEST.qmm
                                                    a Russian .qm or .qmm quest of Space Rangers becomes an English one
               darklm evaluate MODEL PAIRS.json     an object of texts and their translations; --with-tokens takes only
                                                    the texts that have tags or values
               darklm bench MODEL FILE              --rounds N times, 5 without it
               darklm proofread FILE                writes the errors of an .epub book, or of the lines of a text, as JSON;
                                                    --out TARGET writes a copy in which they are corrected
               darklm proofread FILE --accept ISSUES.json --out TARGET
                                                    corrects only the errors of that list, which is what this command wrote
                                                    without the entries that you took out
        what proofread checks with, at least one of them; where two differ, the first one of this list decides:
               --grammar MODEL     the folder of a GECToR model
               --chat MODEL        a chat model of the server at --server URL, an address of the Chat Completions API up to
                                   the version; the key is in the variable DARKLM_API_KEY. The text is sent to that server
               --ngrams FILE       a model of characters, ARPA or KenLM, which only shows words that are probably damaged
        options of every other MODEL, which is the folder of a translator:
               --beams N           the translations that are followed at the same time, 4 without it
               --space-rangers     keeps the tags and values of the texts of Space Rangers
               --category WORD     the kind of text, such as dialog, if the model knows it
               --whole-vocabulary  also with the tokens that only the source language has
        options of every command:
               --threads N         the threads on the processor
               --gpu               on the graphics card when there is one that fits
               --require-gpu       on the graphics card or not at all
        """;

    private static async Task<int> Main(string[] args)
    {
        CrashLog.Install();
        if (args is ["--help"])
        {
            Console.Out.WriteLine(Usage);
            return 0;
        }

        Func<CommandLine, Task<int>>? command = args.FirstOrDefault() switch
        {
            "info" => InfoCommand.RunAsync,
            "translate" => TranslateCommand.RunAsync,
            "evaluate" => EvaluateCommand.RunAsync,
            "bench" => BenchCommand.RunAsync,
            "proofread" => ProofreadCommand.RunAsync,
            _ => null,
        };
        try
        {
            if (command is null)
                throw new UsageException(args.Length == 0 ? "there is no command" : $"there is no command '{args[0]}'");
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            return await command(new CommandLine(args.AsSpan(1)));
        }
        catch (UsageException e)
        {
            Console.Error.WriteLine($"darklm: {e.Message}\n{Usage}");
            return 2;
        }
        catch (Exception e)
            when (e
                    is FileFormatException
                        or IOException
                        or UnauthorizedAccessException
                        or ComputeDeviceException
                        or ArgumentException
                        or JsonException
                        or InvalidDataException
                        or NotFiniteNumberException
            )
        {
            Console.Error.WriteLine($"darklm: {e.Message}");
            return 1;
        }
    }
}
