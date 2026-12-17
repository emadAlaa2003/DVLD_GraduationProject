-- Global settings for new official exam attempts.
-- Existing attempts retain the policy and question snapshots saved at start.
-- No seed row is inserted: configuration remains the fallback until an
-- employee first saves settings through the application.
IF OBJECT_ID(N'dbo.OfficialExamSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OfficialExamSettings
    (
        SettingsID INT NOT NULL,
        QuestionCount INT NOT NULL,
        RequiredCorrectAnswers INT NOT NULL,
        DurationSeconds INT NOT NULL
            CONSTRAINT DF_OfficialExamSettings_DurationSeconds DEFAULT (900),
        SourceDocumentID INT NULL,
        UpdatedByUserID INT NOT NULL,
        UpdatedAt DATETIME2(7) NOT NULL
            CONSTRAINT DF_OfficialExamSettings_UpdatedAt
            DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_OfficialExamSettings
            PRIMARY KEY (SettingsID),

        CONSTRAINT CK_OfficialExamSettings_Singleton
            CHECK (SettingsID = 1),

        CONSTRAINT CK_OfficialExamSettings_QuestionCount
            CHECK (QuestionCount BETWEEN 1 AND 200),

        CONSTRAINT CK_OfficialExamSettings_RequiredCorrectAnswers
            CHECK (RequiredCorrectAnswers BETWEEN 1 AND QuestionCount),

        CONSTRAINT FK_OfficialExamSettings_KnowledgeDocuments
            FOREIGN KEY (SourceDocumentID)
            REFERENCES dbo.KnowledgeDocuments(DocumentID),

        CONSTRAINT FK_OfficialExamSettings_Users
            FOREIGN KEY (UpdatedByUserID)
            REFERENCES dbo.Users(UserID)
    );
END;

-- Upgrade an existing settings table without replacing any saved policy.
IF COL_LENGTH(N'dbo.OfficialExamSettings', N'DurationSeconds') IS NULL
BEGIN
    ALTER TABLE dbo.OfficialExamSettings
    ADD DurationSeconds INT NOT NULL
        CONSTRAINT DF_OfficialExamSettings_DurationSeconds DEFAULT (900)
        WITH VALUES;
END;

IF NOT EXISTS
    (SELECT 1 FROM sys.check_constraints
     WHERE parent_object_id = OBJECT_ID(N'dbo.OfficialExamSettings')
       AND name = N'CK_OfficialExamSettings_DurationSeconds')
BEGIN
    EXEC(N'ALTER TABLE dbo.OfficialExamSettings WITH CHECK
           ADD CONSTRAINT CK_OfficialExamSettings_DurationSeconds
           CHECK (DurationSeconds BETWEEN 60 AND 86400);');
END;
