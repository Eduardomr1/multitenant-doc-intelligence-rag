using DocIntel.Application.Contracts;

namespace DocIntel.Application.Abstractions;

public interface IApiKeyManagementService
{
    Task<IReadOnlyList<ApiKeySummaryDto>> ListKeysAsync(CancellationToken ct = default);
    Task<CreatedApiKeyDto> CreateKeyAsync(CreateApiKeyRequest request, CancellationToken ct = default);
    Task<CreatedApiKeyDto?> RotateKeyAsync(Guid keyId, CancellationToken ct = default);
    Task<bool> RevokeKeyAsync(Guid keyId, CancellationToken ct = default);
}

public interface IWebhookService
{
    Task<IReadOnlyList<WebhookSummaryDto>> ListWebhooksAsync(CancellationToken ct = default);
    Task<CreatedWebhookDto> CreateWebhookAsync(CreateWebhookRequest request, CancellationToken ct = default);
    Task<bool> DeleteWebhookAsync(Guid webhookId, CancellationToken ct = default);
    Task<WebhookTestResultDto?> SendTestPingAsync(Guid webhookId, CancellationToken ct = default);
    Task DispatchEventAsync(string eventType, object payload, CancellationToken ct = default);
}
