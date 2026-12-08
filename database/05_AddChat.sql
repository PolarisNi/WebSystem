-- 离线部署脚本：在 WebSystem 库中创建或升级即时聊天模块数据表
USE WebSystem;
GO

IF OBJECT_ID(N'ChatConversations') IS NULL
BEGIN
    CREATE TABLE ChatConversations(
        Id int IDENTITY(1,1) PRIMARY KEY,
        ConversationType nvarchar(16) NOT NULL,
        DirectKey nvarchar(64) NULL,
        Title nvarchar(120) NULL,
        CreatedBy int NOT NULL,
        LastMessageId bigint NULL,
        LastMessageAt datetime2 NOT NULL CONSTRAINT DF_ChatConversations_LastMessageAt DEFAULT SYSUTCDATETIME(),
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_ChatConversations_CreatedAt DEFAULT SYSUTCDATETIME()
    );
    CREATE UNIQUE INDEX UX_ChatConversations_DirectKey ON ChatConversations(DirectKey) WHERE DirectKey IS NOT NULL;
    CREATE INDEX IX_ChatConversations_LastMessageAt ON ChatConversations(LastMessageAt DESC, Id DESC);
END
GO

IF OBJECT_ID(N'ChatMembers') IS NULL
BEGIN
    CREATE TABLE ChatMembers(
        ConversationId int NOT NULL,
        UserId int NOT NULL,
        MemberRole nvarchar(16) NOT NULL CONSTRAINT DF_ChatMembers_Role DEFAULT N'member',
        LastReadMessageId bigint NOT NULL CONSTRAINT DF_ChatMembers_LastRead DEFAULT 0,
        IsPinned bit NOT NULL CONSTRAINT DF_ChatMembers_IsPinned DEFAULT 0,
        PinnedAt datetime2 NULL,
        IsMuted bit NOT NULL CONSTRAINT DF_ChatMembers_IsMuted DEFAULT 0,
        ManualUnread bit NOT NULL CONSTRAINT DF_ChatMembers_ManualUnread DEFAULT 0,
        HiddenAt datetime2 NULL,
        JoinedAt datetime2 NOT NULL CONSTRAINT DF_ChatMembers_JoinedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_ChatMembers PRIMARY KEY (ConversationId, UserId)
    );
    CREATE INDEX IX_ChatMembers_User ON ChatMembers(UserId, ConversationId);
END
ELSE
BEGIN
    IF COL_LENGTH('ChatMembers', 'IsPinned') IS NULL
        ALTER TABLE ChatMembers ADD IsPinned bit NOT NULL CONSTRAINT DF_ChatMembers_IsPinned DEFAULT 0;
    IF COL_LENGTH('ChatMembers', 'PinnedAt') IS NULL
        ALTER TABLE ChatMembers ADD PinnedAt datetime2 NULL;
    IF COL_LENGTH('ChatMembers', 'IsMuted') IS NULL
        ALTER TABLE ChatMembers ADD IsMuted bit NOT NULL CONSTRAINT DF_ChatMembers_IsMuted DEFAULT 0;
    IF COL_LENGTH('ChatMembers', 'ManualUnread') IS NULL
        ALTER TABLE ChatMembers ADD ManualUnread bit NOT NULL CONSTRAINT DF_ChatMembers_ManualUnread DEFAULT 0;
    IF COL_LENGTH('ChatMembers', 'HiddenAt') IS NULL
        ALTER TABLE ChatMembers ADD HiddenAt datetime2 NULL;
END
GO

IF OBJECT_ID(N'ChatMessages') IS NULL
BEGIN
    CREATE TABLE ChatMessages(
        Id bigint IDENTITY(1,1) PRIMARY KEY,
        ConversationId int NOT NULL,
        SenderId int NOT NULL,
        MessageType nvarchar(16) NOT NULL CONSTRAINT DF_ChatMessages_Type DEFAULT N'text',
        Content nvarchar(max) NOT NULL CONSTRAINT DF_ChatMessages_Content DEFAULT N'',
        CodeContent nvarchar(max) NULL,
        CodeLanguage nvarchar(32) NULL,
        ReplyToMessageId bigint NULL,
        ForwardBundleId bigint NULL,
        IsRecalled bit NOT NULL CONSTRAINT DF_ChatMessages_Recalled DEFAULT 0,
        RecalledAt datetime2 NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_ChatMessages_CreatedAt DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_ChatMessages_Conversation ON ChatMessages(ConversationId, Id DESC);
END
ELSE
BEGIN
    IF COL_LENGTH('ChatMessages', 'CodeContent') IS NULL
        ALTER TABLE ChatMessages ADD CodeContent nvarchar(max) NULL;
    IF COL_LENGTH('ChatMessages', 'ForwardBundleId') IS NULL
        ALTER TABLE ChatMessages ADD ForwardBundleId bigint NULL;
END
GO

IF OBJECT_ID(N'ChatAttachments') IS NULL
BEGIN
    CREATE TABLE ChatAttachments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        MessageId bigint NOT NULL,
        FileName nvarchar(260) NOT NULL,
        StoredPath nvarchar(300) NOT NULL,
        ContentType nvarchar(160) NOT NULL CONSTRAINT DF_ChatAttachments_ContentType DEFAULT N'',
        FileSize bigint NOT NULL CONSTRAINT DF_ChatAttachments_FileSize DEFAULT 0,
        DisplayKind nvarchar(16) NOT NULL CONSTRAINT DF_ChatAttachments_Kind DEFAULT N'file',
        SortOrder int NOT NULL CONSTRAINT DF_ChatAttachments_SortOrder DEFAULT 0
    );
    CREATE INDEX IX_ChatAttachments_Message ON ChatAttachments(MessageId);
END
ELSE
BEGIN
    IF COL_LENGTH('ChatAttachments', 'SortOrder') IS NULL
        ALTER TABLE ChatAttachments ADD SortOrder int NOT NULL CONSTRAINT DF_ChatAttachments_SortOrder DEFAULT 0;
END
GO

IF OBJECT_ID(N'ChatMessageDeletions') IS NULL
BEGIN
    CREATE TABLE ChatMessageDeletions(
        MessageId bigint NOT NULL,
        UserId int NOT NULL,
        DeletedAt datetime2 NOT NULL CONSTRAINT DF_ChatMessageDeletions_DeletedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_ChatMessageDeletions PRIMARY KEY (MessageId, UserId)
    );
    CREATE INDEX IX_ChatMessageDeletions_User ON ChatMessageDeletions(UserId, MessageId DESC);
END
GO

IF OBJECT_ID(N'ChatMessageMentions') IS NULL
BEGIN
    CREATE TABLE ChatMessageMentions(
        Id bigint IDENTITY(1,1) PRIMARY KEY,
        ConversationId int NOT NULL,
        MessageId bigint NOT NULL,
        MentionedUserId int NOT NULL,
        IsMentionAll bit NOT NULL CONSTRAINT DF_ChatMessageMentions_All DEFAULT 0,
        IsRead bit NOT NULL CONSTRAINT DF_ChatMessageMentions_Read DEFAULT 0,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_ChatMessageMentions_CreatedAt DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_ChatMessageMentions_Target ON ChatMessageMentions(MentionedUserId, ConversationId, IsRead, MessageId ASC);
    CREATE INDEX IX_ChatMessageMentions_Message ON ChatMessageMentions(MessageId);
END
GO

IF OBJECT_ID(N'ChatForwardBundles') IS NULL
BEGIN
    CREATE TABLE ChatForwardBundles(
        Id bigint IDENTITY(1,1) PRIMARY KEY,
        OwnerConversationId int NOT NULL,
        OwnerMessageId bigint NULL,
        Title nvarchar(120) NOT NULL,
        PreviewLinesJson nvarchar(max) NOT NULL CONSTRAINT DF_ChatForwardBundles_Preview DEFAULT N'[]',
        ItemCount int NOT NULL CONSTRAINT DF_ChatForwardBundles_Count DEFAULT 0,
        Depth int NOT NULL CONSTRAINT DF_ChatForwardBundles_Depth DEFAULT 1,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_ChatForwardBundles_CreatedAt DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_ChatForwardBundles_OwnerMsg ON ChatForwardBundles(OwnerMessageId);
    CREATE INDEX IX_ChatForwardBundles_OwnerConv ON ChatForwardBundles(OwnerConversationId);
END
GO

IF OBJECT_ID(N'ChatForwardItems') IS NULL
BEGIN
    CREATE TABLE ChatForwardItems(
        Id bigint IDENTITY(1,1) PRIMARY KEY,
        BundleId bigint NOT NULL,
        SortOrder int NOT NULL CONSTRAINT DF_ChatForwardItems_Sort DEFAULT 0,
        OriginalSenderId int NOT NULL,
        SenderName nvarchar(100) NOT NULL,
        SenderUserName nvarchar(64) NOT NULL,
        SenderAvatarHue int NOT NULL CONSTRAINT DF_ChatForwardItems_Hue DEFAULT 204,
        MessageType nvarchar(16) NOT NULL CONSTRAINT DF_ChatForwardItems_Type DEFAULT N'text',
        Content nvarchar(max) NOT NULL CONSTRAINT DF_ChatForwardItems_Content DEFAULT N'',
        CodeContent nvarchar(max) NULL,
        CodeLanguage nvarchar(32) NULL,
        NestedBundleId bigint NULL,
        OriginalCreatedAt datetime2 NOT NULL CONSTRAINT DF_ChatForwardItems_OrigAt DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_ChatForwardItems_Bundle ON ChatForwardItems(BundleId, SortOrder, Id);
END
GO

IF OBJECT_ID(N'ChatForwardAttachments') IS NULL
BEGIN
    CREATE TABLE ChatForwardAttachments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        ForwardItemId bigint NOT NULL,
        OwnerConversationId int NOT NULL,
        OwnerMessageId bigint NOT NULL,
        FileName nvarchar(260) NOT NULL,
        StoredPath nvarchar(300) NOT NULL,
        ContentType nvarchar(160) NOT NULL CONSTRAINT DF_ChatForwardAtt_ContentType DEFAULT N'',
        FileSize bigint NOT NULL CONSTRAINT DF_ChatForwardAtt_Size DEFAULT 0,
        DisplayKind nvarchar(16) NOT NULL CONSTRAINT DF_ChatForwardAtt_Kind DEFAULT N'file',
        SortOrder int NOT NULL CONSTRAINT DF_ChatForwardAtt_Sort DEFAULT 0
    );
    CREATE INDEX IX_ChatForwardAttachments_Item ON ChatForwardAttachments(ForwardItemId, SortOrder, Id);
    CREATE INDEX IX_ChatForwardAttachments_OwnerConv ON ChatForwardAttachments(OwnerConversationId);
END
GO
