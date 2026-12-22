SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF COL_LENGTH(N'dbo.Documents', N'Version') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD Version INT NOT NULL CONSTRAINT DF_Documents_Version DEFAULT (1);
END
GO

IF COL_LENGTH(N'dbo.Documents', N'PiiRedactedCount') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD PiiRedactedCount INT NOT NULL CONSTRAINT DF_Documents_PiiRedactedCount DEFAULT (0);
END
GO

IF OBJECT_ID(N'dbo.DocumentVersions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DocumentVersions (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DocumentVersions PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        DocumentId UNIQUEIDENTIFIER NOT NULL,
        VersionNumber INT NOT NULL,
        ContentHash NVARCHAR(64) NOT NULL,
        TokenCount INT NOT NULL,
        ChunkCount INT NOT NULL,
        ChangeSummary NVARCHAR(500) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_DocumentVersions_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_DocumentVersions_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id),
        CONSTRAINT FK_DocumentVersions_Documents FOREIGN KEY (DocumentId) REFERENCES dbo.Documents(Id) ON DELETE CASCADE,
        CONSTRAINT CK_DocumentVersions_VersionNumber_Positive CHECK (VersionNumber >= 1),
        CONSTRAINT CK_DocumentVersions_Counts_NonNegative CHECK (TokenCount >= 0 AND ChunkCount >= 0)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UQ_DocumentVersions_DocumentId_VersionNumber' AND object_id = OBJECT_ID(N'dbo.DocumentVersions')
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UQ_DocumentVersions_DocumentId_VersionNumber
        ON dbo.DocumentVersions (DocumentId, VersionNumber);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_DocumentVersions_TenantId_DocumentId' AND object_id = OBJECT_ID(N'dbo.DocumentVersions')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_DocumentVersions_TenantId_DocumentId
        ON dbo.DocumentVersions (TenantId, DocumentId, VersionNumber DESC)
        INCLUDE (ContentHash, TokenCount, ChunkCount, CreatedAt);
END
GO

IF OBJECT_ID(N'dbo.TenantWebhooks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TenantWebhooks (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_TenantWebhooks PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        Url NVARCHAR(1000) NOT NULL,
        Secret NVARCHAR(256) NOT NULL,
        EventsCsv NVARCHAR(500) NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_TenantWebhooks_IsActive DEFAULT (1),
        FailureCount INT NOT NULL CONSTRAINT DF_TenantWebhooks_FailureCount DEFAULT (0),
        LastTriggeredAt DATETIMEOFFSET(7) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_TenantWebhooks_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_TenantWebhooks_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id) ON DELETE CASCADE,
        CONSTRAINT CK_TenantWebhooks_FailureCount_NonNegative CHECK (FailureCount >= 0)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_TenantWebhooks_TenantId_IsActive' AND object_id = OBJECT_ID(N'dbo.TenantWebhooks')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_TenantWebhooks_TenantId_IsActive
        ON dbo.TenantWebhooks (TenantId, IsActive)
        INCLUDE (Url, EventsCsv, FailureCount, LastTriggeredAt);
END
GO

CREATE OR ALTER VIEW dbo.vw_TenantGovernanceOverview
AS
SELECT
    t.Id AS TenantId,
    t.Slug AS TenantSlug,
    ISNULL(k.ActiveApiKeyCount, 0) AS ActiveApiKeyCount,
    ISNULL(w.ActiveWebhookCount, 0) AS ActiveWebhookCount,
    ISNULL(d.TotalPiiRedactions, 0) AS TotalPiiRedactions,
    ISNULL(v.TotalDocumentVersions, 0) AS TotalDocumentVersions
FROM dbo.Tenants t
LEFT JOIN (
    SELECT
        TenantId,
        COUNT(*) AS ActiveApiKeyCount
    FROM dbo.TenantApiKeys
    WHERE IsActive = 1
      AND (ExpiresAt IS NULL OR ExpiresAt > SYSUTCDATETIME())
    GROUP BY TenantId
) k ON k.TenantId = t.Id
LEFT JOIN (
    SELECT
        TenantId,
        COUNT(*) AS ActiveWebhookCount
    FROM dbo.TenantWebhooks
    WHERE IsActive = 1
    GROUP BY TenantId
) w ON w.TenantId = t.Id
LEFT JOIN (
    SELECT
        TenantId,
        SUM(PiiRedactedCount) AS TotalPiiRedactions
    FROM dbo.Documents
    GROUP BY TenantId
) d ON d.TenantId = t.Id
LEFT JOIN (
    SELECT
        TenantId,
        COUNT(*) AS TotalDocumentVersions
    FROM dbo.DocumentVersions
    GROUP BY TenantId
) v ON v.TenantId = t.Id;
GO
