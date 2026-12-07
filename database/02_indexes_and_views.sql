SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Documents_TenantId_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Documents')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Documents_TenantId_CreatedAt
        ON dbo.Documents (TenantId, CreatedAt DESC)
        INCLUDE (Title, ContentType, TokenCount, ChunkCount);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_DocumentChunks_TenantId_DocumentId' AND object_id = OBJECT_ID(N'dbo.DocumentChunks')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_DocumentChunks_TenantId_DocumentId
        ON dbo.DocumentChunks (TenantId, DocumentId, ChunkIndex)
        INCLUDE (PageNumber, TokenCount);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_QueryLogs_TenantId_CreatedAt' AND object_id = OBJECT_ID(N'dbo.QueryLogs')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_QueryLogs_TenantId_CreatedAt
        ON dbo.QueryLogs (TenantId, CreatedAt DESC)
        INCLUDE (TokensConsumed, LatencyMs, ResultCount);
END
GO

CREATE OR ALTER VIEW dbo.vw_TenantUsageSummary
AS
SELECT
    t.Id AS TenantId,
    t.Slug AS TenantSlug,
    t.Name AS TenantName,
    t.MonthlyTokenQuota,
    t.MonthlyTokensUsed,
    CASE
        WHEN t.MonthlyTokenQuota > t.MonthlyTokensUsed THEN t.MonthlyTokenQuota - t.MonthlyTokensUsed
        ELSE CAST(0 AS BIGINT)
    END AS RemainingTokens,
    t.QuotaResetAt,
    COUNT(DISTINCT d.Id) AS DocumentCount,
    COUNT(DISTINCT q.Id) AS TotalQueries,
    ISNULL(AVG(q.LatencyMs), 0.0) AS AvgQueryLatencyMs
FROM dbo.Tenants t
LEFT JOIN dbo.Documents d ON d.TenantId = t.Id
LEFT JOIN dbo.QueryLogs q ON q.TenantId = t.Id
GROUP BY
    t.Id,
    t.Slug,
    t.Name,
    t.MonthlyTokenQuota,
    t.MonthlyTokensUsed,
    t.QuotaResetAt;
GO
