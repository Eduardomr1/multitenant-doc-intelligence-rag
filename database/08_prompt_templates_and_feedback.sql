SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF OBJECT_ID(N'dbo.PromptTemplates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PromptTemplates (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_PromptTemplates PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        Name NVARCHAR(120) NOT NULL,
        Description NVARCHAR(400) NULL,
        TemplateText NVARCHAR(2000) NOT NULL,
        DefaultTopK INT NOT NULL CONSTRAINT DF_PromptTemplates_DefaultTopK DEFAULT (5),
        DefaultTagsJson NVARCHAR(MAX) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_PromptTemplates_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_PromptTemplates_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_PromptTemplates_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id) ON DELETE CASCADE,
        CONSTRAINT UQ_PromptTemplates_TenantId_Name UNIQUE (TenantId, Name),
        CONSTRAINT CK_PromptTemplates_DefaultTopK CHECK (DefaultTopK BETWEEN 1 AND 20)
    );
END
GO

IF OBJECT_ID(N'dbo.QueryFeedback', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.QueryFeedback (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_QueryFeedback PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        QueryLogId UNIQUEIDENTIFIER NOT NULL,
        Rating SMALLINT NOT NULL,
        Comment NVARCHAR(1000) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_QueryFeedback_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_QueryFeedback_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id),
        CONSTRAINT FK_QueryFeedback_QueryLogs FOREIGN KEY (QueryLogId) REFERENCES dbo.QueryLogs(Id) ON DELETE CASCADE,
        CONSTRAINT CK_QueryFeedback_Rating CHECK (Rating IN (-1, 1))
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_QueryFeedback_TenantId_CreatedAt' AND object_id = OBJECT_ID(N'dbo.QueryFeedback')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_QueryFeedback_TenantId_CreatedAt
        ON dbo.QueryFeedback (TenantId, CreatedAt DESC)
        INCLUDE (QueryLogId, Rating);
END
GO

CREATE OR ALTER VIEW dbo.vw_TenantFeedbackSummary
AS
SELECT
    t.Id AS TenantId,
    t.Slug AS TenantSlug,
    COUNT(f.Id) AS TotalFeedback,
    SUM(CASE WHEN f.Rating = 1 THEN 1 ELSE 0 END) AS PositiveCount,
    SUM(CASE WHEN f.Rating = -1 THEN 1 ELSE 0 END) AS NegativeCount,
    CASE
        WHEN COUNT(f.Id) = 0 THEN CAST(0.0 AS FLOAT)
        ELSE ROUND(CAST(SUM(CASE WHEN f.Rating = 1 THEN 1 ELSE 0 END) AS FLOAT) * 100.0 / COUNT(f.Id), 2)
    END AS SatisfactionRatePercent
FROM dbo.Tenants t
LEFT JOIN dbo.QueryFeedback f ON f.TenantId = t.Id
GROUP BY t.Id, t.Slug;
GO
