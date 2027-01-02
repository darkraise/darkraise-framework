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
               darklm run MODEL [TEXT]...           answers a message with a language model, a .gguf file or the folder of a
                                                    model of transformers; without a text, the standard input is the message
               darklm embed MODEL [TEXT]...         writes a list with the vector of each text, as JSON; without a text, of the
                                                    lines of the standard input or of --file FILE, which can be a .json list
               darklm bench MODEL FILE              --rounds N times, 5 without it; a language model reads the text of the
                                                    file, then writes --max-tokens N tokens, 64 without it and 2 or above; a
                                                    model for embed reads the texts of the file
               darklm proofread FILE                writes the errors of an .epub book, or of the lines of a text, as JSON;
                                                    --out TARGET writes a copy in which they are corrected
               darklm proofread FILE --accept ISSUES.json --out TARGET
                                                    corrects only the errors of that list, which is what this command wrote
                                                    without the entries that you took out
        what proofread checks with, at least one of them; where two differ, the first one of this list decides:
               --grammar MODEL     the folder of a GECToR model
               --chat MODEL        a language model on this machine, a .gguf file or a folder
               --chat MODEL --server URL
                                   a chat model of that server, an address of the Chat Completions API up to the version; the
                                   key is in the variable DARKLM_API_KEY. The text is sent to that server
               --ngrams FILE       a model of characters, ARPA or KenLM, which only shows words that are probably damaged
        options of run:
               --system TEXT       instructions that stand before the message
               --think, --no-think whether a model that can think first does so; the thoughts go to the standard error
               --raw               goes on from the text as it is, not as a conversation
               --schema FILE       the answer is JSON that fits this JSON Schema
               --max-tokens N      the longest answer; one that is cut off there ends the command with 1
               --context N         the most tokens of message and answer together, 4096 at most without it
               --temperature X     0 always takes the likeliest token; without it as the model wants it
               --seed N            the same seed gives the same answer, 0 or above
        options of embed:
               --input KIND        query or document: what the texts are for, when the model tells them apart
               --query-prompt TEXT, --document-prompt TEXT
                                   what stands before them, when the files of the model do not say it;
                                   each goes with its --input
               --dimensions N      shorter vectors
        options of a MODEL that is the folder of a translator:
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
            "run" => RunCommand.RunAsync,
            "embed" => EmbedCommand.RunAsync,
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
