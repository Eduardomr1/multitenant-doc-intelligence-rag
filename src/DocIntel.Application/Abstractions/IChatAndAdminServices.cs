using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IChatSessionService
{
    Task<ChatSessionSummaryDto> CreateSessionAsync(CreateSessionRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChatSessionSummaryDto>> ListSessionsAsync(CancellationToken cancellationToken = default);
    Task<ChatSessionDetailDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
    Task<ChatMessageDto?> SendMessageAsync(Guid sessionId, SendSessionMessageRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
}

public interface ITenantAdminService
{
    Task<TenantAdminDto> CreateTenantAsync(CreateTenantAdminRequest request, CancellationToken cancellationToken = default);
    Task<TenantAdminDto?> UpdateQuotaAsync(string tenantSlug, UpdateTenantQuotaRequest request, CancellationToken cancellationToken = default);
    Task<string> ExportUsageCsvAsync(CancellationToken cancellationToken = default);
}
