SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF DB_ID(N'DocIntelDb') IS NULL
BEGIN
    CREATE DATABASE [DocIntelDb];
END
GO

USE [DocIntelDb];
GO

IF OBJECT_ID(N'dbo.Tenants', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tenants (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Tenants PRIMARY KEY,
        Slug NVARCHAR(64) NOT NULL,
        Name NVARCHAR(200) NOT NULL,
        MonthlyTokenQuota BIGINT NOT NULL,
        MonthlyTokensUsed BIGINT NOT NULL CONSTRAINT DF_Tenants_MonthlyTokensUsed DEFAULT (0),
        QuotaResetAt DATETIMEOFFSET(7) NOT NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_Tenants_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_Tenants_Slug UNIQUE (Slug),
        CONSTRAINT CK_Tenants_Quota_NonNegative CHECK (MonthlyTokenQuota >= 0 AND MonthlyTokensUsed >= 0)
    );
END
GO

IF OBJECT_ID(N'dbo.Documents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Documents (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Documents PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        Title NVARCHAR(300) NOT NULL,
        ContentType NVARCHAR(64) NOT NULL,
        RawContent NVARCHAR(MAX) NOT NULL,
        TokenCount INT NOT NULL,
        ChunkCount INT NOT NULL,
        MetadataJson NVARCHAR(MAX) NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_Documents_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_Documents_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id)
    );
END
GO

IF OBJECT_ID(N'dbo.DocumentChunks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DocumentChunks (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DocumentChunks PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        DocumentId UNIQUEIDENTIFIER NOT NULL,
        ChunkIndex INT NOT NULL,
        PageNumber INT NOT NULL,
        StartOffset INT NOT NULL,
        EndOffset INT NOT NULL,
        Content NVARCHAR(MAX) NOT NULL,
        TokenCount INT NOT NULL,
        EmbeddingJson NVARCHAR(MAX) NOT NULL,
        CONSTRAINT FK_DocumentChunks_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id),
        CONSTRAINT FK_DocumentChunks_Documents FOREIGN KEY (DocumentId) REFERENCES dbo.Documents(Id) ON DELETE CASCADE
    );
END
GO

IF OBJECT_ID(N'dbo.QueryLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.QueryLogs (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_QueryLogs PRIMARY KEY,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        QueryText NVARCHAR(2000) NOT NULL,
        TopK INT NOT NULL,
        TokensConsumed INT NOT NULL,
        LatencyMs FLOAT NOT NULL,
        ResultCount INT NOT NULL,
        CreatedAt DATETIMEOFFSET(7) NOT NULL CONSTRAINT DF_QueryLogs_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_QueryLogs_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants(Id)
    );
END
GO
