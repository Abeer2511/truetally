using TrueTally.Core;

namespace TrueTally.Api.Documents;

public sealed class CasParseJobHandler(DocumentImportService importService) : IJobHandler
{
    public string Kind => JobKinds.CasParse;

    public async Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken)
    {
        if (subjectId is not int documentId)
        {
            throw new JobFailureException("missing_document_id");
        }

        await importService.ParseCasDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
    }
}
