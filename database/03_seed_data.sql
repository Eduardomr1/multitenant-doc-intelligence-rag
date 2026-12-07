SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [DocIntelDb];
GO

DECLARE @Now DATETIMEOFFSET(7) = SYSUTCDATETIME();
DECLARE @NextReset DATETIMEOFFSET(7) = DATEADD(MONTH, 1, DATEFROMPARTS(YEAR(@Now), MONTH(@Now), 1));

MERGE dbo.Tenants AS target
USING (VALUES
    (CONVERT(UNIQUEIDENTIFIER, '11111111-1111-1111-1111-111111111111'), N'tenant-alpha', N'Alpha Engineering Labs', CAST(50000 AS BIGINT)),
    (CONVERT(UNIQUEIDENTIFIER, '22222222-2222-2222-2222-222222222222'), N'tenant-beta',  N'Beta Financial Systems', CAST(25000 AS BIGINT)),
    (CONVERT(UNIQUEIDENTIFIER, '33333333-3333-3333-3333-333333333333'), N'tenant-gamma', N'Gamma BioResearch',      CAST(10000 AS BIGINT))
) AS src (Id, Slug, Name, MonthlyTokenQuota)
ON target.Slug = src.Slug
WHEN MATCHED THEN
    UPDATE SET
        Name = src.Name,
        MonthlyTokenQuota = src.MonthlyTokenQuota
WHEN NOT MATCHED THEN
    INSERT (Id, Slug, Name, MonthlyTokenQuota, MonthlyTokensUsed, QuotaResetAt, CreatedAt)
    VALUES (src.Id, src.Slug, src.Name, src.MonthlyTokenQuota, 0, @NextReset, @Now);
GO
