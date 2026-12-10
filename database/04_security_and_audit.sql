SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF OBJECT_ID(N'dbo.TenantApiKeys', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TenantApiKeys (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_TenantApiKeys PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        KeyPrefix NVARCHAR(16) NOT NULL,
        KeyHash NVARCHAR(64) NOT NULL,
        Label NVARCHAR(120) NOT NULL,
        Scopes NVARCHAR(400) NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_TenantApiKeys_IsActive DEFAULT (1),
        ExpiresAt DATETIMEOFFSET(7) NULL,
        LastUsedAt DATETIMEOFFSET(7) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_TenantApiKeys_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_TenantApiKeys_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id) ON DELETE CASCADE,
        CONSTRAINT UQ_TenantApiKeys_KeyHash UNIQUE (KeyHash)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_TenantApiKeys_TenantId_IsActive' AND object_id = OBJECT_ID(N'dbo.TenantApiKeys')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_TenantApiKeys_TenantId_IsActive
        ON dbo.TenantApiKeys (TenantId, IsActive)
        INCLUDE (KeyPrefix, Scopes, ExpiresAt);
END
GO

-- Seed deterministic demo API keys (SHA-256 hex of UTF-8 raw keys) for local development.
-- Raw demo keys:
--   tenant-alpha (full):     di_alpha_full_dev_key_2026
--   tenant-alpha (readonly): di_alpha_read_dev_key_2026
--   tenant-beta  (full):     di_beta_full_dev_key_2026
--   tenant-gamma (full):     di_gamma_full_dev_key_2026
DECLARE @Now DATETIMEOFFSET(7) = SYSUTCDATETIME();

MERGE dbo.TenantApiKeys AS target
USING (VALUES
    (
        CONVERT(UNIQUEIDENTIFIER, 'a1111111-1111-1111-1111-111111111101'),
        CONVERT(UNIQUEIDENTIFIER, '11111111-1111-1111-1111-111111111111'),
        N'di_alpha_ful',
        LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', CAST('di_alpha_full_dev_key_2026' AS VARCHAR(200))), 2)),
        N'Alpha Full Access (Dev)',
        N'documents:read,documents:write,query:run,admin:usage',
        CAST(1 AS BIT)
    ),
    (
        CONVERT(UNIQUEIDENTIFIER, 'a1111111-1111-1111-1111-111111111102'),
        CONVERT(UNIQUEIDENTIFIER, '11111111-1111-1111-1111-111111111111'),
        N'di_alpha_rea',
        LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', CAST('di_alpha_read_dev_key_2026' AS VARCHAR(200))), 2)),
        N'Alpha Read-Only (Dev)',
        N'documents:read,query:run',
        CAST(1 AS BIT)
    ),
    (
        CONVERT(UNIQUEIDENTIFIER, 'b2222222-2222-2222-2222-222222222201'),
        CONVERT(UNIQUEIDENTIFIER, '22222222-2222-2222-2222-222222222222'),
        N'di_beta_full',
        LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', CAST('di_beta_full_dev_key_2026' AS VARCHAR(200))), 2)),
        N'Beta Full Access (Dev)',
        N'documents:read,documents:write,query:run,admin:usage',
        CAST(1 AS BIT)
    ),
    (
        CONVERT(UNIQUEIDENTIFIER, 'c3333333-3333-3333-3333-333333333301'),
        CONVERT(UNIQUEIDENTIFIER, '33333333-3333-3333-3333-333333333333'),
        N'di_gamma_ful',
        LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', CAST('di_gamma_full_dev_key_2026' AS VARCHAR(200))), 2)),
        N'Gamma Full Access (Dev)',
        N'documents:read,documents:write,query:run,admin:usage',
        CAST(1 AS BIT)
    )
) AS src (Id, TenantId, KeyPrefix, KeyHash, Label, Scopes, IsActive)
ON target.Id = src.Id
WHEN MATCHED THEN
    UPDATE SET
        KeyPrefix = src.KeyPrefix,
        KeyHash = src.KeyHash,
        Label = src.Label,
        Scopes = src.Scopes,
        IsActive = src.IsActive
WHEN NOT MATCHED THEN
    INSERT (Id, TenantId, KeyPrefix, KeyHash, Label, Scopes, IsActive, ExpiresAt, LastUsedAt, CreatedAt)
    VALUES (src.Id, src.TenantId, src.KeyPrefix, src.KeyHash, src.Label, src.Scopes, src.IsActive, NULL, NULL, @Now);
GO

IF OBJECT_ID(N'dbo.AuditEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditEvents (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AuditEvents PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        Action NVARCHAR(80) NOT NULL,
        Actor NVARCHAR(120) NOT NULL,
        ResourceId NVARCHAR(100) NULL,
        Outcome NVARCHAR(32) NOT NULL,
        DetailsJson NVARCHAR(MAX) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_AuditEvents_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_AuditEvents_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id) ON DELETE CASCADE
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_AuditEvents_TenantId_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AuditEvents')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_AuditEvents_TenantId_CreatedAt
        ON dbo.AuditEvents (TenantId, CreatedAt DESC)
        INCLUDE (Action, Actor, Outcome, ResourceId);
END
GO
