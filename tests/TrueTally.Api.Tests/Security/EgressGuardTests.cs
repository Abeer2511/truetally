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
            violations.AddRange(FindDisallowedTypeReferences(dllPath));
        }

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
