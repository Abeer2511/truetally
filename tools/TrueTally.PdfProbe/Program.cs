using TrueTally.Importers;

return await PdfProbeCli.RunAsync(args, Console.Out, Console.Error).ConfigureAwait(false);

public static class PdfProbeCli
{
    public static Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
        {
            stderr.WriteLine("Usage: TrueTally.PdfProbe <path-to-pdf>");
            return Task.FromResult(1);
        }

        var path = args[0];
        if (!File.Exists(path))
        {
            stderr.WriteLine("PDF file not found.");
            return Task.FromResult(1);
        }

        try
        {
            var report = PdfProbeAnalyzer.AnalyzeFile(path);
            stdout.Write(report.FormatReport());
            return Task.FromResult(0);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stderr.WriteLine($"Probe failed ({ex.GetType().Name}).");
            return Task.FromResult(1);
        }
    }
}
