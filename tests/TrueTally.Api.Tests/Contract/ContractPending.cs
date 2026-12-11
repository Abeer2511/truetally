namespace TrueTally.Api.Tests.Contract;

/// <summary>
/// Operations in <c>docs/api/openapi.yaml</c> not yet implemented. This list must only shrink.
/// </summary>
public static class ContractPending
{
    public static readonly IReadOnlySet<string> PendingOperationIds = new HashSet<string>(StringComparer.Ordinal)
    {
        "getNetWorth",
    };
}
