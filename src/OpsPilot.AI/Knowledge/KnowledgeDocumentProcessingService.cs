using System.Text;

namespace OpsPilot.AI.Knowledge;

public sealed class KnowledgeDocumentProcessingService(
    MarkdownDocumentParser parser,
    MarkdownDocumentChunker chunker)
{
    public const int MaximumMarkdownBytes = 512 * 1024;

    public DocumentProcessingResult Process(
        string sourceIdentifier,
        string markdown)
    {
        if (markdown is null)
        {
            throw new InvalidKnowledgeDocumentException(
                "Markdown content is required.");
        }

        if (Encoding.UTF8.GetByteCount(markdown) > MaximumMarkdownBytes)
        {
            throw new InvalidKnowledgeDocumentException(
                "Markdown content exceeds the 512 KiB processing limit.",
                413);
        }

        var document = parser.Parse(sourceIdentifier, markdown);
        var chunks = chunker.Chunk(document);

        return new DocumentProcessingResult(document, chunks);
    }
}
