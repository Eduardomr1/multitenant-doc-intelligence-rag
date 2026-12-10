namespace DocIntel.Application.Contracts;

public sealed record AuditEventDto(
    Guid Id,
    string Action,
    string Actor,
    string? ResourceId,
    string Outcome,
    string? DetailsJson,
    DateTimeOffset CreatedAt);

public sealed record PagedAuditResponse(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<AuditEventDto> Items);
