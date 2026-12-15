namespace DocIntel.Domain.Exceptions;

public sealed class DuplicateDocumentException : Exception
{
    public string TenantSlug { get; }
    public Guid ExistingDocumentId { get; }
    public string ContentHash { get; }

    public DuplicateDocumentException(string tenantSlug, Guid existingDocumentId, string contentHash)
        : base($"Duplicate document content already exists in tenant '{tenantSlug}' (documentId: {existingDocumentId}).")
    {
        TenantSlug = tenantSlug;
        ExistingDocumentId = existingDocumentId;
        ContentHash = contentHash;
    }
}
