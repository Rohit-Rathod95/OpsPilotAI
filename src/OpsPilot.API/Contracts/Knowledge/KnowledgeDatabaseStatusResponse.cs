namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Reports safe connectivity and schema readiness checks.</summary>
public sealed record KnowledgeDatabaseStatusResponse(
    bool DatabaseConnected,
    bool VectorExtensionAvailable,
    bool KnowledgeSchemaReady);
