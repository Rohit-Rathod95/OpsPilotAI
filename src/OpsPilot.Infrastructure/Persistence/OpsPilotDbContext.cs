using Microsoft.EntityFrameworkCore;
using OpsPilot.Infrastructure.Persistence.Entities;

namespace OpsPilot.Infrastructure.Persistence;

public sealed class OpsPilotDbContext(
    DbContextOptions<OpsPilotDbContext> options) : DbContext(options)
{
    public DbSet<KnowledgeDocument> KnowledgeDocuments =>
        Set<KnowledgeDocument>();

    public DbSet<KnowledgeChunk> KnowledgeChunks =>
        Set<KnowledgeChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("opspilot");
        modelBuilder.HasPostgresExtension("extensions", "vector");
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(OpsPilotDbContext).Assembly);
    }
}
