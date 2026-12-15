SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF COL_LENGTH(N'dbo.Documents', N'TagsJson') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD TagsJson NVARCHAR(MAX) NULL;
END
GO

IF COL_LENGTH(N'dbo.Documents', N'Category') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD Category NVARCHAR(100) NULL;
END
GO

IF COL_LENGTH(N'dbo.Documents', N'SourceUri') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD SourceUri NVARCHAR(500) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Documents_TenantId_Category' AND object_id = OBJECT_ID(N'dbo.Documents')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Documents_TenantId_Category
        ON dbo.Documents (TenantId, Category)
        INCLUDE (Title, Status, CreatedAt)
        WHERE Category IS NOT NULL;
END
GO

IF OBJECT_ID(N'dbo.ChatSessions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ChatSessions (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ChatSessions PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        Title NVARCHAR(200) NOT NULL CONSTRAINT DF_ChatSessions_Title DEFAULT (N'New Conversation'),
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_ChatSessions_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_ChatSessions_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_ChatSessions_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_ChatSessions_TenantId_UpdatedAt' AND object_id = OBJECT_ID(N'dbo.ChatSessions')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_ChatSessions_TenantId_UpdatedAt
        ON dbo.ChatSessions (TenantId, UpdatedAt DESC)
        INCLUDE (Title, CreatedAt);
END
GO

IF OBJECT_ID(N'dbo.ChatMessages', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ChatMessages (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ChatMessages PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        SessionId UNIQUEIDENTIFIER NOT NULL,
        Role NVARCHAR(32) NOT NULL,
        Content NVARCHAR(MAX) NOT NULL,
        CitationsJson NVARCHAR(MAX) NULL,
        TokensConsumed INT NOT NULL CONSTRAINT DF_ChatMessages_TokensConsumed DEFAULT (0),
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_ChatMessages_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_ChatMessages_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id),
        CONSTRAINT FK_ChatMessages_ChatSessions FOREIGN KEY (SessionId) REFERENCES dbo.ChatSessions(Id) ON DELETE CASCADE,
        CONSTRAINT CK_ChatMessages_Role CHECK (Role IN (N'user', N'assistant', N'system')),
        CONSTRAINT CK_ChatMessages_TokensConsumed_NonNegative CHECK (TokensConsumed >= 0)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_ChatMessages_TenantId_SessionId_CreatedAt' AND object_id = OBJECT_ID(N'dbo.ChatMessages')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_ChatMessages_TenantId_SessionId_CreatedAt
        ON dbo.ChatMessages (TenantId, SessionId, CreatedAt ASC)
        INCLUDE (Role, TokensConsumed);
END
GO

CREATE OR ALTER VIEW dbo.vw_TenantDailyAnalytics
AS
SELECT
    q.TenantId,
    CAST(SWITCHOFFSET(q.CreatedAt, '+00:00') AS DATE) AS UsageDate,
    COUNT(*) AS QueryCount,
    CAST(ISNULL(SUM(CAST(q.TokensConsumed AS BIGINT)), 0) AS BIGINT) AS TokensConsumed,
    ISNULL(AVG(q.LatencyMs), 0.0) AS AvgLatencyMs
FROM dbo.QueryLogs q
GROUP BY
    q.TenantId,
    CAST(SWITCHOFFSET(q.CreatedAt, '+00:00') AS DATE);
GO
