SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF COL_LENGTH(N'dbo.Documents', N'Status') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD Status NVARCHAR(32) NOT NULL CONSTRAINT DF_Documents_Status DEFAULT (N'Indexed');
END
GO

IF COL_LENGTH(N'dbo.Documents', N'ContentHash') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD ContentHash NVARCHAR(64) NOT NULL CONSTRAINT DF_Documents_ContentHash DEFAULT (N'');
END
GO

IF COL_LENGTH(N'dbo.Documents', N'IdempotencyKey') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD IdempotencyKey NVARCHAR(128) NULL;
END
GO

IF COL_LENGTH(N'dbo.Documents', N'ErrorMessage') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD ErrorMessage NVARCHAR(1000) NULL;
END
GO

IF COL_LENGTH(N'dbo.Documents', N'ProcessedAt') IS NULL
BEGIN
    ALTER TABLE dbo.Documents
        ADD ProcessedAt DATETIMEOFFSET(7) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UQ_Documents_TenantId_IdempotencyKey' AND object_id = OBJECT_ID(N'dbo.Documents')
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UQ_Documents_TenantId_IdempotencyKey
        ON dbo.Documents (TenantId, IdempotencyKey)
        WHERE IdempotencyKey IS NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Documents_TenantId_ContentHash' AND object_id = OBJECT_ID(N'dbo.Documents')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Documents_TenantId_ContentHash
        ON dbo.Documents (TenantId, ContentHash);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Documents_TenantId_Status' AND object_id = OBJECT_ID(N'dbo.Documents')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Documents_TenantId_Status
        ON dbo.Documents (TenantId, Status)
        INCLUDE (Title, ChunkCount, TokenCount, ProcessedAt);
END
GO
