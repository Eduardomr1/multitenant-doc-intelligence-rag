using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Application.Security;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class WebhookService : IWebhookService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IAuditLogger _auditLogger;
    private readonly HttpClient _httpClient;

    public WebhookService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IAuditLogger auditLogger,
        HttpClient httpClient)
    {
        _db = db;
        _tenantContext = tenantContext;
        _auditLogger = auditLogger;
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyList<WebhookSummaryDto>> ListWebhooksAsync(CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var hooks = await _db.TenantWebhooks
            .AsNoTracking()
            .ToListAsync(ct);

        return hooks
            .OrderByDescending(h => h.CreatedAt)
            .Select(MapSummary)
            .ToList();
    }

    public async Task<CreatedWebhookDto> CreateWebhookAsync(CreateWebhookRequest request, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Webhook URL must be a valid http or https URI.", nameof(request));
        }

        var events = (request.Events ?? Array.Empty<string>())
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (events.Count == 0)
        {
            events.Add("*");
        }

        string secret = $"whsec_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20))}";
        var entity = new TenantWebhook
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            Url = parsedUri.ToString(),
            Secret = secret,
            EventsCsv = string.Join(",", events),
            IsActive = true,
            FailureCount = 0,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.TenantWebhooks.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "webhook.created",
            "Success",
            entity.Id.ToString(),
            new { entity.Url, Events = events },
            ct);

        return new CreatedWebhookDto(MapSummary(entity), secret);
    }

    public async Task<bool> DeleteWebhookAsync(Guid webhookId, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var existing = await _db.TenantWebhooks.FirstOrDefaultAsync(h => h.Id == webhookId, ct);
        if (existing is null)
        {
            return false;
        }

        _db.TenantWebhooks.Remove(existing);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.RecordAsync(
            "webhook.deleted",
            "Success",
            webhookId.ToString(),
            new { existing.Url },
            ct);

        return true;
    }

    public async Task<WebhookTestResultDto?> SendTestPingAsync(Guid webhookId, CancellationToken ct = default)
    {
        EnsureTenantResolved();

        var hook = await _db.TenantWebhooks.FirstOrDefaultAsync(h => h.Id == webhookId, ct);
        if (hook is null)
        {
            return null;
        }

        const string eventType = "webhook.test";
        var now = DateTimeOffset.UtcNow;
        string bodyJson = JsonSerializer.Serialize(new
        {
            eventType,
            tenantSlug = _tenantContext.TenantSlug,
            timestamp = now,
            data = new { webhookId = hook.Id, message = "DocIntel signed connectivity test" }
        }, JsonOptions);

        string signatureHeader = WebhookSigner.ComputeSignatureHeader(bodyJson, hook.Secret, now);
        hook.LastTriggeredAt = now;

        bool delivered = false;
        int? statusCode = null;
        string? error = null;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

            using var req = new HttpRequestMessage(HttpMethod.Post, hook.Url)
            {
                Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
            };
            req.Headers.Add("X-DocIntel-Event", eventType);
            req.Headers.Add("X-DocIntel-Signature", signatureHeader);

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            statusCode = (int)resp.StatusCode;
            delivered = resp.IsSuccessStatusCode;
            if (!delivered)
            {
                error = $"Remote endpoint returned HTTP {statusCode}.";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            error = ex.Message;
        }

        await _db.SaveChangesAsync(ct);

        return new WebhookTestResultDto(
            hook.Id,
            hook.Url,
            eventType,
            signatureHeader,
            delivered,
            statusCode,
            error);
    }

    public async Task DispatchEventAsync(string eventType, object payload, CancellationToken ct = default)
    {
        if (!_tenantContext.IsResolved)
        {
            return;
        }

        var activeHooks = await _db.TenantWebhooks
            .Where(h => h.IsActive)
            .ToListAsync(ct);

        var matching = activeHooks.Where(h => h.SubscribesTo(eventType)).ToList();
        if (matching.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        string bodyJson = JsonSerializer.Serialize(new
        {
            eventType,
            tenantSlug = _tenantContext.TenantSlug,
            timestamp = now,
            data = payload
        }, JsonOptions);

        foreach (var hook in matching)
        {
            hook.LastTriggeredAt = now;
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

                using var req = new HttpRequestMessage(HttpMethod.Post, hook.Url)
                {
                    Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
                };
                req.Headers.Add("X-DocIntel-Event", eventType);
                req.Headers.Add(
                    "X-DocIntel-Signature",
                    WebhookSigner.ComputeSignatureHeader(bodyJson, hook.Secret, now));

                using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
                if (!resp.IsSuccessStatusCode)
                {
                    hook.FailureCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                hook.FailureCount++;
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    private static WebhookSummaryDto MapSummary(TenantWebhook hook) =>
        new(
            hook.Id,
            hook.Url,
            hook.EventsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            hook.IsActive,
            hook.FailureCount,
            hook.LastTriggeredAt,
            hook.CreatedAt);

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }
}
