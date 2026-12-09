using TrueTally.Importers;
using TrueTally.Scrubber;

return await ScrubberCli.RunAsync(args, Console.Out, Console.Error).ConfigureAwait(false);

public static class ScrubberCli
{
    public static Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (!TryParseArgs(args, out var inputPath, out var bank, out var outPath, out var seed))
        {
            stderr.WriteLine("Usage: TrueTally.Scrubber <input.pdf> --bank <sbi|axis> --out <output.words.json> [--seed <int>]");
            return Task.FromResult(1);
        }

        if (!File.Exists(inputPath))
        {
            stderr.WriteLine("Input PDF file not found.");
            return Task.FromResult(1);
        }

        try
        {
            var document = PdfWordReader.ReadFile(inputPath);
            var result = StatementScrubber.Scrub(document, bank, seed);
            WordDocumentJson.WriteToFile(outPath, result.Document, indented: true);

            var wordCount = result.Document.Pages.Sum(static p => p.Words.Count);
            stdout.WriteLine(
                $"Scrubbed {result.Document.Pages.Count} page(s), {wordCount} word(s), {result.TransactionRowsReconciled} reconciled row(s), {result.UpiReferencesMapped} UPI ref(s).");
            return Task.FromResult(0);
        }
        catch (PdfWordReadException ex)
        {
            stderr.WriteLine($"Scrubber failed ({ex.Code}).");
            return Task.FromResult(1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            stderr.WriteLine($"Scrubber failed ({ex.GetType().Name}).");
            return Task.FromResult(1);
        }
    }

    private static bool TryParseArgs(
        string[] args,
        out string inputPath,
        out ScrubBank bank,
        out string outPath,
        out int? seed)
    {
        inputPath = string.Empty;
        bank = ScrubBank.Sbi;
        outPath = string.Empty;
        seed = null;

        var hasBank = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--bank", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    return false;
                }

                var rawBank = args[++i];
                if (rawBank.Equals("sbi", StringComparison.OrdinalIgnoreCase))
                {
                    bank = ScrubBank.Sbi;
                    hasBank = true;
                }
                else if (rawBank.Equals("axis", StringComparison.OrdinalIgnoreCase))
                {
                    bank = ScrubBank.Axis;
                    hasBank = true;
                }
                else
                {
                    return false;
                }
            }
            else if (arg.Equals("--out", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    return false;
                }

                outPath = args[++i];
            }
            else if (arg.Equals("--seed", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || !int.TryParse(args[++i], out var parsedSeed))
                {
                    return false;
                }

                seed = parsedSeed;
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }
            else if (string.IsNullOrEmpty(inputPath))
            {
                inputPath = arg;
            }
            else
            {
                return false;
            }
        }

        return !string.IsNullOrWhiteSpace(inputPath)
            && hasBank
            && !string.IsNullOrWhiteSpace(outPath);
    }
}
