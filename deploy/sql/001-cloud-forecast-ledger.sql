-- Apply once with a deployment identity. The runtime identity does not require DDL permissions.
IF OBJECT_ID(N'dbo.AbiForecastLedger', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AbiForecastLedger
    (
        TenantId uniqueidentifier NOT NULL,
        SubjectId uniqueidentifier NOT NULL,
        EstimateId uniqueidentifier NOT NULL,
        GeneratedAt datetimeoffset(7) NOT NULL,
        ForecastJson nvarchar(max) NOT NULL,
        ReviewState int NOT NULL,
        ReviewJson nvarchar(max) NULL,
        CONSTRAINT PK_AbiForecastLedger PRIMARY KEY (TenantId, SubjectId, EstimateId),
        CONSTRAINT CK_AbiForecastLedger_Forecast CHECK (ISJSON(ForecastJson) = 1),
        CONSTRAINT CK_AbiForecastLedger_Review CHECK
            ((ReviewState IN (0, 1) AND ReviewJson IS NULL) OR
             (ReviewState = 2 AND ReviewJson IS NOT NULL AND ISJSON(ReviewJson) = 1))
    );
    CREATE INDEX IX_AbiForecastLedger_Recent ON dbo.AbiForecastLedger (TenantId, SubjectId, GeneratedAt DESC);
END;
