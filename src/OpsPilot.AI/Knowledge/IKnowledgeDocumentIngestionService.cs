namespace OpsPilot.AI.Knowledge;

public interface IKnowledgeDocumentIngestionService
{
    Task<KnowledgeDocumentIngestionResult> IngestAsync(
        string source,
        string markdown,
        CancellationToken cancellationToken);

    Task<KnowledgeDocumentPage> ListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<StoredKnowledgeDocument?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken);
}
