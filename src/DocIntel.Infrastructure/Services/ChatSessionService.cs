using System.Text.Json;
using DocIntel.Application.Abstractions;
using DocIntel.Application.Contracts;
using DocIntel.Domain.Entities;
using DocIntel.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DocIntel.Infrastructure.Services;

public sealed class ChatSessionService : IChatSessionService
{
    private readonly DocIntelDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IRagService _ragService;

    public ChatSessionService(
        DocIntelDbContext db,
        ITenantContext tenantContext,
        IRagService ragService)
    {
        _db = db;
        _tenantContext = tenantContext;
        _ragService = ragService;
    }

    public async Task<ChatSessionSummaryDto> CreateSessionAsync(
        CreateSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();
        var now = DateTimeOffset.UtcNow;
        var session = new ChatSession
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            Title = string.IsNullOrWhiteSpace(request.Title) ? "New Conversation" : request.Title.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.ChatSessions.Add(session);
        await _db.SaveChangesAsync(cancellationToken);

        return new ChatSessionSummaryDto(session.Id, session.Title, 0, session.CreatedAt, session.UpdatedAt);
    }

    public async Task<IReadOnlyList<ChatSessionSummaryDto>> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var sessions = await _db.ChatSessions
            .AsNoTracking()
            .Select(s => new ChatSessionSummaryDto(
                s.Id,
                s.Title,
                s.Messages.Count,
                s.CreatedAt,
                s.UpdatedAt))
            .ToListAsync(cancellationToken);

        return sessions.OrderByDescending(s => s.UpdatedAt).ToList();
    }

    public async Task<ChatSessionDetailDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var session = await _db.ChatSessions
            .AsNoTracking()
            .Include(s => s.Messages)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

        if (session is null)
        {
            return null;
        }

        var messages = session.Messages
            .OrderBy(m => m.CreatedAt)
            .Select(MapMessage)
            .ToList();

        return new ChatSessionDetailDto(
            session.Id,
            session.Title,
            session.CreatedAt,
            session.UpdatedAt,
            messages);
    }

    public async Task<ChatMessageDto?> SendMessageAsync(
        Guid sessionId,
        SendSessionMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var session = await _db.ChatSessions
            .Include(s => s.Messages)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

        if (session is null)
        {
            return null;
        }

        // Contextualize query using the previous user turn in the same tenant-isolated session
        string? priorUserTurn = session.Messages
            .Where(m => m.Role == "user")
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => m.Content)
            .FirstOrDefault();

        string effectiveQuery = string.IsNullOrWhiteSpace(priorUserTurn)
            ? request.Message.Trim()
            : $"{request.Message.Trim()} (context: {Truncate(priorUserTurn, 160)})";

        var userMsg = new ChatMessage
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            SessionId = session.Id,
            Role = "user",
            Content = request.Message.Trim(),
            TokensConsumed = 0,
            CreatedAt = DateTimeOffset.UtcNow
        };
        _db.ChatMessages.Add(userMsg);
        await _db.SaveChangesAsync(cancellationToken);

        var ragResponse = await _ragService.QueryAsync(
            new QueryRequest(effectiveQuery, request.TopK),
            cancellationToken);

        var assistantMsg = new ChatMessage
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            SessionId = session.Id,
            Role = "assistant",
            Content = ragResponse.Answer,
            CitationsJson = JsonSerializer.Serialize(ragResponse.Citations),
            TokensConsumed = ragResponse.TokensConsumed,
            CreatedAt = DateTimeOffset.UtcNow
        };

        session.UpdatedAt = assistantMsg.CreatedAt;
        _db.ChatMessages.Add(assistantMsg);
        await _db.SaveChangesAsync(cancellationToken);

        return MapMessage(assistantMsg);
    }

    public async Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        EnsureTenantResolved();

        var session = await _db.ChatSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
        {
            return false;
        }

        _db.ChatSessions.Remove(session);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static ChatMessageDto MapMessage(ChatMessage msg)
    {
        var citations = string.IsNullOrWhiteSpace(msg.CitationsJson)
            ? Array.Empty<CitationDto>()
            : JsonSerializer.Deserialize<CitationDto[]>(msg.CitationsJson) ?? Array.Empty<CitationDto>();

        return new ChatMessageDto(
            msg.Id,
            msg.Role,
            msg.Content,
            citations,
            msg.TokensConsumed,
            msg.CreatedAt);
    }

    private static string Truncate(string input, int maxLen) =>
        input.Length <= maxLen ? input : input[..maxLen];

    private void EnsureTenantResolved()
    {
        if (!_tenantContext.IsResolved)
        {
            throw new InvalidOperationException("Tenant context has not been resolved for the current request.");
        }
    }
}
