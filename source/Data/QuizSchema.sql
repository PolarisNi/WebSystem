IF OBJECT_ID(N'QuizModules') IS NULL
BEGIN
    CREATE TABLE QuizModules(
        Code nvarchar(32) NOT NULL PRIMARY KEY,
        Name nvarchar(40) NOT NULL,
        SortOrder int NOT NULL,
        DrawMode nvarchar(16) NOT NULL CONSTRAINT DF_QuizModules_DrawMode DEFAULT N'all',
        SampleCount int NOT NULL CONSTRAINT DF_QuizModules_SampleCount DEFAULT 10,
        DurationMinutes int NOT NULL CONSTRAINT DF_QuizModules_Duration DEFAULT 30,
        IsOpen bit NOT NULL CONSTRAINT DF_QuizModules_IsOpen DEFAULT 0
    );
END

IF OBJECT_ID(N'QuizQuestions') IS NULL
BEGIN
    CREATE TABLE QuizQuestions(
        Id int IDENTITY(1,1) PRIMARY KEY,
        ModuleCode nvarchar(32) NOT NULL,
        QuestionCode nvarchar(64) NULL,
        Stem nvarchar(max) NOT NULL,
        QuestionType nvarchar(16) NOT NULL,
        Score int NOT NULL,
        Explanation nvarchar(max) NOT NULL CONSTRAINT DF_QuizQuestions_Explanation DEFAULT N'',
        ImagePath nvarchar(300) NULL,
        IsPublished bit NOT NULL CONSTRAINT DF_QuizQuestions_Published DEFAULT 0,
        CreatedBy int NOT NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_QuizQuestions_Created DEFAULT SYSUTCDATETIME(),
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_QuizQuestions_Updated DEFAULT SYSUTCDATETIME()
    );
    CREATE UNIQUE INDEX UX_QuizQuestions_Code ON QuizQuestions(QuestionCode) WHERE QuestionCode IS NOT NULL AND QuestionCode <> N'';
    CREATE INDEX IX_QuizQuestions_Module ON QuizQuestions(ModuleCode, IsPublished);
END

IF OBJECT_ID(N'QuizOptions') IS NULL
BEGIN
    CREATE TABLE QuizOptions(
        Id int IDENTITY(1,1) PRIMARY KEY,
        QuestionId int NOT NULL,
        OptionKey nvarchar(4) NOT NULL,
        Body nvarchar(max) NOT NULL,
        IsCorrect bit NOT NULL,
        SortOrder int NOT NULL
    );
    CREATE INDEX IX_QuizOptions_Question ON QuizOptions(QuestionId, SortOrder);
END

IF OBJECT_ID(N'QuizSubmissions') IS NULL
BEGIN
    CREATE TABLE QuizSubmissions(
        Id int IDENTITY(1,1) PRIMARY KEY,
        UserId int NOT NULL,
        ModuleCode nvarchar(32) NOT NULL,
        QuestionCode nvarchar(64) NULL,
        QuestionType nvarchar(16) NOT NULL,
        Stem nvarchar(max) NOT NULL,
        Score int NOT NULL,
        Explanation nvarchar(max) NOT NULL CONSTRAINT DF_QuizSubmissions_Explanation DEFAULT N'',
        ImagePath nvarchar(300) NULL,
        OptionsJson nvarchar(max) NOT NULL,
        Status nvarchar(16) NOT NULL,
        RejectReason nvarchar(500) NULL,
        QuestionId int NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_QuizSubmissions_Created DEFAULT SYSUTCDATETIME(),
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_QuizSubmissions_Updated DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_QuizSubmissions_User ON QuizSubmissions(UserId, Status, UpdatedAt);
END

IF OBJECT_ID(N'QuizAttempts') IS NULL
BEGIN
    CREATE TABLE QuizAttempts(
        Id int IDENTITY(1,1) PRIMARY KEY,
        UserId int NOT NULL,
        ModuleCode nvarchar(32) NULL,
        IsPractice bit NOT NULL,
        StartedAt datetime2 NOT NULL,
        DeadlineAt datetime2 NULL,
        SubmittedAt datetime2 NULL,
        Score int NOT NULL CONSTRAINT DF_QuizAttempts_Score DEFAULT 0,
        MaxScore int NOT NULL CONSTRAINT DF_QuizAttempts_Max DEFAULT 0,
        CorrectCount int NOT NULL CONSTRAINT DF_QuizAttempts_Correct DEFAULT 0,
        QuestionCount int NOT NULL CONSTRAINT DF_QuizAttempts_Count DEFAULT 0
    );
    CREATE INDEX IX_QuizAttempts_User ON QuizAttempts(UserId, IsPractice, ModuleCode, SubmittedAt);
END

IF OBJECT_ID(N'QuizAttempts') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'QuizAttempts', N'ModuleCode') IS NULL
        EXEC(N'ALTER TABLE QuizAttempts ADD ModuleCode nvarchar(32) NULL');
    IF COL_LENGTH(N'QuizAttempts', N'IsPractice') IS NULL
        EXEC(N'ALTER TABLE QuizAttempts ADD IsPractice bit NOT NULL CONSTRAINT DF_QuizAttempts_IsPractice DEFAULT 0');
    IF COL_LENGTH(N'QuizAttempts', N'DeadlineAt') IS NULL
        EXEC(N'ALTER TABLE QuizAttempts ADD DeadlineAt datetime2 NULL');
    IF COL_LENGTH(N'QuizAttempts', N'MaxScore') IS NULL
        EXEC(N'ALTER TABLE QuizAttempts ADD MaxScore int NOT NULL CONSTRAINT DF_QuizAttempts_Max DEFAULT 0');
    IF COL_LENGTH(N'QuizAttempts', N'QuestionCount') IS NULL
        EXEC(N'ALTER TABLE QuizAttempts ADD QuestionCount int NOT NULL CONSTRAINT DF_QuizAttempts_Count DEFAULT 0');
    DECLARE @submittedDefault sysname;
    SELECT @submittedDefault = dc.name
    FROM sys.default_constraints dc
    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'QuizAttempts') AND c.name = N'SubmittedAt';
    IF @submittedDefault IS NOT NULL
    BEGIN
        DECLARE @dropSubmittedDefault nvarchar(300) = N'ALTER TABLE QuizAttempts DROP CONSTRAINT ' + QUOTENAME(@submittedDefault);
        EXEC(@dropSubmittedDefault);
    END
    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N'QuizAttempts') AND name = N'SubmittedAt' AND is_nullable = 0)
    BEGIN
        IF EXISTS (
            SELECT 1 FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'QuizAttempts') AND i.name = N'IX_QuizAttempts_User' AND c.name = N'SubmittedAt')
            EXEC(N'DROP INDEX IX_QuizAttempts_User ON QuizAttempts');
        EXEC(N'ALTER TABLE QuizAttempts ALTER COLUMN SubmittedAt datetime2 NULL');
    END
    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE name = N'IX_QuizAttempts_User' AND object_id = OBJECT_ID(N'QuizAttempts'))
        EXEC(N'CREATE INDEX IX_QuizAttempts_User ON QuizAttempts(UserId, IsPractice, ModuleCode, SubmittedAt)');
END

IF OBJECT_ID(N'QuizAttemptItems') IS NULL
BEGIN
    CREATE TABLE QuizAttemptItems(
        Id int IDENTITY(1,1) PRIMARY KEY,
        AttemptId int NOT NULL,
        QuestionId int NOT NULL,
        SortOrder int NOT NULL,
        ModuleCode nvarchar(32) NOT NULL,
        Stem nvarchar(max) NOT NULL,
        QuestionType nvarchar(16) NOT NULL,
        Score int NOT NULL,
        Explanation nvarchar(max) NOT NULL,
        ImagePath nvarchar(300) NULL,
        OptionsJson nvarchar(max) NOT NULL,
        SelectedKeys nvarchar(32) NOT NULL CONSTRAINT DF_QuizAttemptItems_Selected DEFAULT N'',
        Awarded int NOT NULL CONSTRAINT DF_QuizAttemptItems_Awarded DEFAULT 0,
        IsCorrect bit NOT NULL CONSTRAINT DF_QuizAttemptItems_IsCorrect DEFAULT 0
    );
    CREATE INDEX IX_QuizAttemptItems_Attempt ON QuizAttemptItems(AttemptId, SortOrder);
END

IF OBJECT_ID(N'QuizWrongItems') IS NULL
BEGIN
    CREATE TABLE QuizWrongItems(
        UserId int NOT NULL,
        QuestionId int NOT NULL,
        ModuleCode nvarchar(32) NOT NULL,
        Stem nvarchar(max) NOT NULL,
        QuestionType nvarchar(16) NOT NULL,
        Score int NOT NULL,
        Explanation nvarchar(max) NOT NULL,
        ImagePath nvarchar(300) NULL,
        OptionsJson nvarchar(max) NOT NULL,
        SelectedKeys nvarchar(32) NOT NULL,
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_QuizWrongItems_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_QuizWrongItems PRIMARY KEY (UserId, QuestionId)
    );
END

IF OBJECT_ID(N'QuizModules') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM QuizModules WHERE Code = N'vision')
    INSERT INTO QuizModules(Code, Name, SortOrder, DrawMode, SampleCount, DurationMinutes, IsOpen)
    VALUES (N'vision', N'视觉算法', 1, N'all', 10, 30, 0);

IF OBJECT_ID(N'QuizModules') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM QuizModules WHERE Code = N'programming')
    INSERT INTO QuizModules(Code, Name, SortOrder, DrawMode, SampleCount, DurationMinutes, IsOpen)
    VALUES (N'programming', N'编程语言', 2, N'all', 10, 30, 0);

IF OBJECT_ID(N'QuizModules') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM QuizModules WHERE Code = N'hardware')
    INSERT INTO QuizModules(Code, Name, SortOrder, DrawMode, SampleCount, DurationMinutes, IsOpen)
    VALUES (N'hardware', N'硬件知识', 3, N'all', 10, 30, 0);

IF OBJECT_ID(N'QuizModules') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM QuizModules WHERE Code = N'mixed')
    INSERT INTO QuizModules(Code, Name, SortOrder, DrawMode, SampleCount, DurationMinutes, IsOpen)
    VALUES (N'mixed', N'混合答题', 4, N'sample', 50, 60, 0);

IF OBJECT_ID(N'QuizQuestions') IS NOT NULL AND OBJECT_ID(N'QuizOptions') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizOptions_Questions', N'F') IS NULL
    ALTER TABLE QuizOptions ADD CONSTRAINT FK_QuizOptions_Questions FOREIGN KEY(QuestionId) REFERENCES QuizQuestions(Id);

IF OBJECT_ID(N'Users') IS NOT NULL AND OBJECT_ID(N'QuizQuestions') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizQuestions_Users', N'F') IS NULL
    ALTER TABLE QuizQuestions ADD CONSTRAINT FK_QuizQuestions_Users FOREIGN KEY(CreatedBy) REFERENCES Users(Id);

IF OBJECT_ID(N'Users') IS NOT NULL AND OBJECT_ID(N'QuizSubmissions') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizSubmissions_Users', N'F') IS NULL
    ALTER TABLE QuizSubmissions ADD CONSTRAINT FK_QuizSubmissions_Users FOREIGN KEY(UserId) REFERENCES Users(Id);

IF OBJECT_ID(N'QuizQuestions') IS NOT NULL AND OBJECT_ID(N'QuizSubmissions') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizSubmissions_Questions', N'F') IS NULL
    ALTER TABLE QuizSubmissions ADD CONSTRAINT FK_QuizSubmissions_Questions FOREIGN KEY(QuestionId) REFERENCES QuizQuestions(Id);

IF OBJECT_ID(N'Users') IS NOT NULL AND OBJECT_ID(N'QuizAttempts') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizAttempts_Users', N'F') IS NULL
    ALTER TABLE QuizAttempts ADD CONSTRAINT FK_QuizAttempts_Users FOREIGN KEY(UserId) REFERENCES Users(Id);

IF OBJECT_ID(N'QuizAttempts') IS NOT NULL AND OBJECT_ID(N'QuizAttemptItems') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizAttemptItems_Attempts', N'F') IS NULL
    ALTER TABLE QuizAttemptItems ADD CONSTRAINT FK_QuizAttemptItems_Attempts FOREIGN KEY(AttemptId) REFERENCES QuizAttempts(Id);

IF OBJECT_ID(N'QuizQuestions') IS NOT NULL AND OBJECT_ID(N'QuizAttemptItems') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizAttemptItems_Questions', N'F') IS NULL
    ALTER TABLE QuizAttemptItems ADD CONSTRAINT FK_QuizAttemptItems_Questions FOREIGN KEY(QuestionId) REFERENCES QuizQuestions(Id);

IF OBJECT_ID(N'Users') IS NOT NULL AND OBJECT_ID(N'QuizWrongItems') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizWrongItems_Users', N'F') IS NULL
    ALTER TABLE QuizWrongItems ADD CONSTRAINT FK_QuizWrongItems_Users FOREIGN KEY(UserId) REFERENCES Users(Id);

IF OBJECT_ID(N'QuizQuestions') IS NOT NULL AND OBJECT_ID(N'QuizWrongItems') IS NOT NULL
   AND OBJECT_ID(N'FK_QuizWrongItems_Questions', N'F') IS NULL
    ALTER TABLE QuizWrongItems ADD CONSTRAINT FK_QuizWrongItems_Questions FOREIGN KEY(QuestionId) REFERENCES QuizQuestions(Id);
