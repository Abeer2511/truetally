using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Shouldly;

namespace TrueTally.Api.Tests.Security;

public sealed class EgressGuardTests
{
    private static readonly string[] DisallowedNamespaces =
    [
        "System.Net.Http",
        "System.Net.Sockets",
        "System.Net.WebSockets",
        "System.Net.Mail",
        "System.Net.NetworkInformation",
        "System.Net.Quic",
        "OpenAI",
        "Microsoft.Extensions.AI",
    ];

    private static readonly HashSet<string> DisallowedExactTypes = new(StringComparer.Ordinal)
    {
        "System.Net.WebClient",
        "System.Net.WebRequest",
        "System.Net.HttpWebRequest",
        "System.Net.FtpWebRequest",
        "System.Net.HttpListener",
        "System.Diagnostics.Process",
    };

    private static readonly HashSet<string> AllowlistedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "TrueTally.Llm",
    };

    // D-043 / S4-15: System.Diagnostics.Process is permitted ONLY in CasparserRunner inside TrueTally.Api.
    private static readonly HashSet<string> ProcessAllowlistedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "TrueTally.Api",
    };

    private static readonly string ProcessAllowlistedSourceRelativePath =
        Path.Combine("src", "TrueTally.Api", "Documents", "CasparserRunner.cs");

    private static readonly string[] ExpectedNonLlmAssemblies =
    [
        "TrueTally.Api",
        "TrueTally.Core",
        "TrueTally.Data",
        "TrueTally.Importers",
        "TrueTally.Jobs",
        "TrueTally.Security",
        "TrueTally.PdfProbe",
        "TrueTally.Scrubber",
    ];

    public sealed record EgressViolation(string AssemblyName, string TypeName);

    [Fact]
    public void Non_llm_TrueTally_assemblies_reference_no_network_process_or_llm_types()
    {
        var candidateDlls = Directory
            .EnumerateFiles(AppContext.BaseDirectory, "TrueTally.*.dll", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var scannedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var violations = new List<EgressViolation>();

        foreach (var dllPath in candidateDlls)
        {
            var assemblyName = Path.GetFileNameWithoutExtension(dllPath);
            if (assemblyName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                || AllowlistedAssemblies.Contains(assemblyName))
            {
                continue;
            }

            scannedAssemblies.Add(assemblyName);
            var assemblyViolations = FindDisallowedTypeReferences(dllPath);
            if (ProcessAllowlistedAssemblies.Contains(assemblyName))
            {
                assemblyViolations = assemblyViolations
                    .Where(static v => v.TypeName != "System.Diagnostics.Process"
                        && !v.TypeName.StartsWith("System.Diagnostics.Process+", StringComparison.Ordinal))
                    .ToList();
            }

            violations.AddRange(assemblyViolations);
        }

        AssertOnlyCasparserRunnerReferencesProcess();

        foreach (var expected in ExpectedNonLlmAssemblies)
        {
            scannedAssemblies.ShouldContain(expected, $"Expected assembly '{expected}.dll' in '{AppContext.BaseDirectory}'.");
        }

        if (violations.Count > 0)
        {
            var summary = string.Join(
                Environment.NewLine,
                violations.Select(static v => $"- {v.AssemblyName}: {v.TypeName}"));
            Assert.Fail($"Disallowed egress/LLM type references found (D-043):{Environment.NewLine}{summary}");
        }
    }

    [Fact]
    public void Egress_guard_detects_HttpClient_in_test_assembly()
    {
        var testDllPath = Path.Combine(AppContext.BaseDirectory, "TrueTally.Api.Tests.dll");
        File.Exists(testDllPath).ShouldBeTrue();

        var violations = FindDisallowedTypeReferences(testDllPath);
        violations.ShouldContain(static v =>
            v.AssemblyName == "TrueTally.Api.Tests" && v.TypeName == "System.Net.Http.HttpClient");
    }

    internal static IReadOnlyList<EgressViolation> FindDisallowedTypeReferences(string assemblyPath)
    {
        var assemblyName = Path.GetFileNameWithoutExtension(assemblyPath);
        var violations = new List<EgressViolation>();
        var seenTypes = new HashSet<string>(StringComparer.Ordinal);

        using var stream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var peReader = new PEReader(stream);
        var metadataReader = peReader.GetMetadataReader();

        foreach (var handle in metadataReader.TypeReferences)
        {
            var typeRef = metadataReader.GetTypeReference(handle);
            var (rootNamespace, fullTypeName) = ResolveTypeReference(metadataReader, typeRef);
            if (IsDisallowed(rootNamespace, fullTypeName) && seenTypes.Add(fullTypeName))
            {
                violations.Add(new EgressViolation(assemblyName, fullTypeName));
            }
        }

        return violations;
    }

    private static void AssertOnlyCasparserRunnerReferencesProcess()
    {
        var repoRoot = FindRepoRoot();
        var offendingFiles = new List<string>();
        var scanRoots = new[] { Path.Combine(repoRoot, "src"), Path.Combine(repoRoot, "tools") };

        foreach (var root in scanRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var relPath = Path.GetRelativePath(repoRoot, file);
                if (relPath.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    || relPath.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(relPath, ProcessAllowlistedSourceRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                if (text.Contains("System.Diagnostics.Process", StringComparison.Ordinal)
                    || text.Contains("ProcessStartInfo", StringComparison.Ordinal)
                    || text.Contains("Process.Start", StringComparison.Ordinal))
                {
                    offendingFiles.Add(relPath);
                }
            }
        }

        if (offendingFiles.Count > 0)
        {
            Assert.Fail(
                $"Only {ProcessAllowlistedSourceRelativePath} may reference System.Diagnostics.Process (D-043, S4-15):{Environment.NewLine}"
                + string.Join(Environment.NewLine, offendingFiles.Select(static f => $"- {f}")));
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TrueTally.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not locate TrueTally.sln above test output directory.");
    }

    private static (string RootNamespace, string FullTypeName) ResolveTypeReference(
        MetadataReader reader,
        TypeReference typeRef)
    {
        var name = reader.GetString(typeRef.Name);
        if (typeRef.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            var enclosing = reader.GetTypeReference((TypeReferenceHandle)typeRef.ResolutionScope);
            var (enclosingNamespace, enclosingFullName) = ResolveTypeReference(reader, enclosing);
            return (enclosingNamespace, $"{enclosingFullName}+{name}");
        }

        var ns = reader.GetString(typeRef.Namespace);
        var fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        return (ns, fullName);
    }

    private static bool IsDisallowed(string rootNamespace, string fullTypeName)
    {
        foreach (var bannedNs in DisallowedNamespaces)
        {
            if (rootNamespace.Equals(bannedNs, StringComparison.Ordinal)
                || rootNamespace.StartsWith(bannedNs + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (DisallowedExactTypes.Contains(fullTypeName))
        {
            return true;
        }

        var plusIndex = fullTypeName.IndexOf('+', StringComparison.Ordinal);
        if (plusIndex > 0 && DisallowedExactTypes.Contains(fullTypeName[..plusIndex]))
        {
            return true;
        }

        return false;
    }
}
