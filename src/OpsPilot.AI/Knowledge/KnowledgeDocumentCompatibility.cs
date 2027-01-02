namespace OpsPilot.AI.Knowledge;

public static class KnowledgeDocumentCompatibility
{
    public static bool IsCompatible(
        StoredKnowledgeDocument? existing,
        string contentHash,
        string processingFingerprint,
        string embeddingModel,
        int embeddingDimensions,
        IReadOnlyList<KnowledgeChunkContent> expectedChunks)
    {
        if (existing is null ||
            !string.Equals(
                existing.ContentHash,
                contentHash,
                StringComparison.Ordinal) ||
            !string.Equals(
                existing.ProcessingFingerprint,
                processingFingerprint,
                StringComparison.Ordinal) ||
            existing.Chunks.Count != expectedChunks.Count)
        {
            return false;
        }

        for (var index = 0; index < expectedChunks.Count; index++)
        {
            var chunk = existing.Chunks[index];
            var expected = expectedChunks[index];
            if (chunk.ChunkIndex != index ||
                expected.ChunkIndex != index ||
                !string.Equals(
                    chunk.Content,
                    expected.Content,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    chunk.EmbeddingModel,
                    embeddingModel,
                    StringComparison.Ordinal) ||
                chunk.EmbeddingDimensions != embeddingDimensions)
            {
                return false;
            }
        }

        return true;
    }
}
