using TrueTally.Core;

namespace TrueTally.Api.Ledger;

public sealed class RederiveJobHandler(CounterpartyService counterpartyService) : IJobHandler
{
    public string Kind => JobKinds.Rederive;

    public async Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken)
    {
        await counterpartyService.RederiveAllLinesInScopeAsync(fromDate: null, cancellationToken)
            .ConfigureAwait(false);
    }
}
