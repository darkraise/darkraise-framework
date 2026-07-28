namespace Darkraise.Win32UIGuiVerify;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Runs the registered checks sequentially against one real host window and reports.
/// Registration is an explicit list, never reflection scanning — the harness stays AOT-clean.
/// </summary>
internal static class CheckRunner
{
    /// <summary>The registered checks, in run order.</summary>
    internal static IGuiCheck[] All() =>
        [
            new Checks.PopupFrameThemeRepushCheck(),
            new Checks.PopupRoundedCornersCheck(),
            new Checks.ProgressBarRoundedEndsCheck(),
            new Checks.DataGridBottomCornersCheck(),
            new Checks.AppWindowCornerRadiusRepushCheck(),
        ];

    /// <summary>Runs every check. Returns the failure count (the process exit code).</summary>
    public static int RunAll(Window window, string? filter)
    {
        var ctx = new GuiCheckContext(window);
        var checks = All();
        if (!string.IsNullOrWhiteSpace(filter))
            checks = [.. checks.Where(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))];

        if (checks.Length == 0)
        {
            Console.WriteLine($"No checks matched filter '{filter}'.");
            return 1;
        }

        int failed = 0;
        var total = Stopwatch.StartNew();

        foreach (var check in checks)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                check.Run(ctx);
                Console.WriteLine($"PASS {check.Name} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (GuiCheckFailedException ex)
            {
                failed++;
                Console.WriteLine($"FAIL {check.Name}: {ex.Message}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL {check.Name}: unexpected {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                // Never let one check's residue (mounted content, an open popup) reach the next.
                try
                {
                    ctx.Unmount();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"     (cleanup after {check.Name} threw {ex.GetType().Name}: {ex.Message})");
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{checks.Length - failed}/{checks.Length} passed, {failed} failed in {total.ElapsedMilliseconds} ms");
        return failed;
    }
}
