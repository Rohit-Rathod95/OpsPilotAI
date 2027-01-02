using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace OpsPilot.AI.Knowledge;

public static class KnowledgeServiceCollectionExtensions
{
    public static IServiceCollection AddOpsPilotKnowledgeProcessing(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(KnowledgeChunkingOptions.SectionName)
            .Get<KnowledgeChunkingOptions>()
            ?? new KnowledgeChunkingOptions();
        options.Validate();

        services.AddSingleton(options);
        services.AddSingleton<MarkdownDocumentParser>();
        services.AddSingleton<MarkdownDocumentChunker>();
        services.AddSingleton<KnowledgeDocumentProcessingService>();
        services.AddScoped<IKnowledgeDocumentIngestionService,
            KnowledgeDocumentIngestionService>();

        return services;
    }
}
