using TrueTally.Core;

namespace TrueTally.Api.Documents;

public sealed class LlmExtractJobHandler(DocumentImportService importService) : IJobHandler
{
    public string Kind => JobKinds.LlmExtract;

    public async Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken)
    {
        if (subjectId is not int documentId)
        {
            throw new JobFailureException("missing_document_id");
        }

        await importService.RejectUnsupportedLlmDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
    }
}
