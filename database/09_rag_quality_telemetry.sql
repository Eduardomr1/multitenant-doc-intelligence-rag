SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

IF COL_LENGTH('dbo.QueryLogs', 'PromptTemplateId') IS NULL
BEGIN
    ALTER TABLE dbo.QueryLogs ADD PromptTemplateId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH('dbo.QueryLogs', 'GroundingScore') IS NULL
BEGIN
    ALTER TABLE dbo.QueryLogs ADD GroundingScore FLOAT NULL;
END
GO

IF COL_LENGTH('dbo.QueryLogs', 'TopRrfScore') IS NULL
BEGIN
    ALTER TABLE dbo.QueryLogs ADD TopRrfScore FLOAT NULL;
END
GO

IF COL_LENGTH('dbo.QueryLogs', 'CitedDocumentIdsJson') IS NULL
BEGIN
    ALTER TABLE dbo.QueryLogs ADD CitedDocumentIdsJson NVARCHAR(MAX) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_QueryLogs_TenantId_PromptTemplateId' AND object_id = OBJECT_ID(N'dbo.QueryLogs')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_QueryLogs_TenantId_PromptTemplateId
        ON dbo.QueryLogs (TenantId, PromptTemplateId, CreatedAt DESC)
        INCLUDE (GroundingScore, TopRrfScore, ResultCount);
END
GO
