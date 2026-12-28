SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.Investors', N'U') IS NULL OR OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51000, 'Expected WMP tables were not found. Confirm the target database.', 1;

    DECLARE @MigrationId nvarchar(150) = N'20261228044500_RequireGoogleAuthenticator';
    DECLARE @ExistingColumns int = (
        SELECT COUNT(*) FROM sys.columns
        WHERE object_id = OBJECT_ID(N'dbo.Investors')
          AND name IN (N'GoogleSubject', N'MfaSecret', N'MfaLastStep', N'MfaRevision', N'MfaChallengeHash',
                       N'MfaChallengeExpiresAt', N'MfaAttempts', N'MfaLockedUntil', N'AuthVersion')
    );

    IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId)
    BEGIN
        IF @ExistingColumns <> 9
            THROW 51001, 'The migration is recorded but auth columns are missing. Review the schema before continuing.', 1;

        COMMIT TRANSACTION;
        PRINT 'WMP authentication migration is already applied.';
        RETURN;
    END;

    IF @ExistingColumns <> 0
        THROW 51002, 'Some auth columns already exist without a migration record. Review the schema before continuing.', 1;

    ALTER TABLE dbo.Investors ADD
        GoogleSubject varchar(255) NULL,
        MfaSecret varbinary(max) NULL,
        MfaLastStep bigint NULL,
        MfaRevision uniqueidentifier NULL,
        MfaChallengeHash varchar(64) NULL,
        MfaChallengeExpiresAt datetimeoffset NULL,
        MfaAttempts int NOT NULL CONSTRAINT DF_Investors_MfaAttempts DEFAULT (0),
        MfaLockedUntil datetimeoffset NULL,
        AuthVersion rowversion NOT NULL;

    EXEC sys.sp_executesql N'CREATE UNIQUE INDEX IX_Investors_GoogleSubject
        ON dbo.Investors (GoogleSubject) WHERE GoogleSubject IS NOT NULL;';
    EXEC sys.sp_executesql N'CREATE UNIQUE INDEX IX_Investors_MfaChallengeHash
        ON dbo.Investors (MfaChallengeHash) WHERE MfaChallengeHash IS NOT NULL;';

    INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
    VALUES (@MigrationId, N'8.0.25');

    COMMIT TRANSACTION;
    PRINT 'WMP authentication migration applied.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
