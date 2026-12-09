using TrueTally.Core;

namespace TrueTally.Api.Documents;

public sealed class ParseDocumentJobHandler(DocumentImportService importService) : IJobHandler
{
    public string Kind => JobKinds.ParseDocument;

    public async Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken)
    {
        if (subjectId is not int documentId || documentId <= 0)
        {
            throw new JobFailureException("invalid_job_subject");
        }

        await importService.ParseDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
    }
}
