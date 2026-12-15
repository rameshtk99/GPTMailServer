-- Baseline schema (same as Database/Database Query.sql). Every statement is idempotent, so it is safe on an existing database.
CREATE TABLE IF NOT EXISTS MailUser (
    MailUserId bigserial PRIMARY KEY,
    FullName varchar(255) NOT NULL,
    Gender varchar(1) not null,
    DateOfBirth date not null,
    MobileNo numeric not null,
    RecoveryEmail varchar(100),
    EmailAddress varchar(100) NOT NULL UNIQUE,
    PasswordHash text NOT NULL,
    Salt varchar(255) NOT NULL,
    CreatedAt timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    IsActive boolean NOT NULL DEFAULT true,
    IsDelete boolean NOT NULL DEFAULT false
);
CREATE INDEX IF NOT EXISTS idx_MailUser_Id on MailUser(MailUserId);

Create table if not exists DomainList (
	DomainListId bigserial Primary Key,
	DomainName varchar(100) not null unique,
	CreatedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
	IsActive boolean not null default true,
	IsDelete boolean not null default false
);
CREATE INDEX IF NOT EXISTS idx_DomainList_Id on DomainList(DomainListId);

CREATE TABLE IF NOT EXISTS Inbox (
    InboxId bigserial PRIMARY KEY,
    MailUserId bigint NOT NULL REFERENCES MailUser(MailUserId),
    SenderEmail varchar(255) NOT NULL,
    SenderName varchar(255),
    Subject varchar(500),
    Body text,
    ReceivedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    IsRead boolean DEFAULT false,
    IsStarred boolean DEFAULT false,
    IsImportant boolean DEFAULT false,
	IsTrash BOOLEAN DEFAULT FALSE,
	IsDeleted BOOLEAN DEFAULT FALSE,
    HasAttachments boolean DEFAULT false,
    Labels varchar(100)[],
    MessageId varchar(255) UNIQUE,
    InReplyTo varchar(255),
    ThreadId varchar(255),
    Headers jsonb
);
-- Index for common inbox queries
CREATE INDEX IF NOT EXISTS idx_inbox_mailuser_received ON Inbox(MailUserId, ReceivedAt DESC);
DO $$ 
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns 
                   WHERE table_name='inbox' AND column_name='isdeleted') THEN
        ALTER TABLE inbox ADD COLUMN IsDeleted BOOLEAN DEFAULT FALSE;
    END IF;
END $$;
DO $$ 
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns 
                   WHERE table_name='inbox' AND column_name='istrash') THEN
        ALTER TABLE inbox ADD COLUMN IsTrash BOOLEAN DEFAULT FALSE;
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS InboxAttachments (
    InboxAttachmentsId bigserial PRIMARY KEY,
    InboxId bigint NOT NULL REFERENCES inbox(InboxId) ON DELETE CASCADE,
    FileName varchar(255) NOT NULL,
    FileData OID NOT NULL,  -- Renamed from 'oid' to 'FileData' (still stores OID reference)
    FileSize bigint NOT NULL,  -- in bytes
    ContentType varchar(100),
    DownloadCount integer DEFAULT 0,
    CreatedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    HashSha256 varchar(64),  -- for file integrity verification
    IsInline boolean DEFAULT false,  -- for inline attachments
    ContentId varchar(255)  -- for MIME Content-ID
);

-- Create an index for faster lookups by inbox_id
CREATE INDEX IF NOT EXISTS idx_attachment_inbox_id ON InboxAttachments(InboxId);

CREATE TABLE IF NOT EXISTS SentBox (
    SentBoxId bigserial PRIMARY KEY,
    MailUserId bigint NOT NULL REFERENCES MailUser(MailUserId),
    Subject varchar(500),
    Body text,
    SentAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    IsStarred boolean DEFAULT false,
    IsImportant boolean DEFAULT false,
    HasAttachments boolean DEFAULT false,
    Labels varchar(100)[],
    MessageId varchar(255) UNIQUE,
    InReplyTo varchar(255),
    ThreadId varchar(255),
    IsDelete boolean not null default false,
    Headers jsonb,
    DeliveryStatus varchar(50) DEFAULT 'sent'
);

-- Recipients table (handles To, Cc, Bcc)
CREATE TABLE IF NOT EXISTS SentBoxRecipients (
    SentBoxRecipientsId bigserial PRIMARY KEY,
    SentBoxId bigint NOT NULL REFERENCES SentBox(SentBoxId) ON DELETE CASCADE,
    Email varchar(255) NOT NULL,
    Name varchar(255),
    Type varchar(10) NOT NULL CHECK (Type IN ('to', 'cc', 'bcc')),  -- recipient type
    DeliveryStatus varchar(50) DEFAULT 'sent',  -- individual delivery status
    ReadReceipt boolean DEFAULT false,         -- individual read status
    ReadAt timestamp                           -- when recipient read the message
);

-- Indexes for recipients
CREATE INDEX IF NOT EXISTS idx_sentbox_recipients_sentbox ON SentBoxRecipients(SentBoxId);
CREATE INDEX IF NOT EXISTS idx_sentbox_recipients_email ON SentBoxRecipients(Email);

CREATE TABLE IF NOT EXISTS SentBoxAttachments (
    SentBoxAttachmentsId bigserial PRIMARY KEY,
    SentBoxId bigint NOT NULL REFERENCES SentBox(SentBoxId) ON DELETE CASCADE,
    FileName varchar(255) NOT NULL,
    FilePath varchar(512) NOT NULL,
    FileSize bigint NOT NULL,  -- in bytes
    ContentType varchar(100),
    DownloadCount integer DEFAULT 0,
    CreatedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    HashSha256 varchar(64),  -- for file integrity verification
    IsInline boolean DEFAULT false,  -- for inline attachments (like embedded images)
    ContentId varchar(255)  -- for MIME Content-ID (used in inline attachments)
);

-- Create an index for faster lookups by sentbox_id
CREATE INDEX IF NOT EXISTS idx_sent_attachment_sentbox_id ON SentBoxAttachments(SentBoxId);

CREATE TABLE IF NOT EXISTS DraftsBox (
    DraftsBoxId bigserial PRIMARY KEY,
    MailUserId bigint NOT NULL REFERENCES MailUser(MailUserId),
    Subject varchar(500),
    Body text,
    CreatedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    IsStarred boolean DEFAULT false,
    IsImportant boolean DEFAULT false,
    HasAttachments boolean DEFAULT false,
    Labels varchar(100)[],
    MessageId varchar(255) UNIQUE,
    InReplyTo varchar(255),
    ThreadId varchar(255),
    Headers jsonb,
    Status varchar(50) DEFAULT 'Que'
);
CREATE INDEX IF NOT EXISTS idx_DraftsBox ON DraftsBox(DraftsBoxId, MailUserId, CreatedAt desc);

-- Recipients table (handles To, Cc, Bcc)
CREATE TABLE IF NOT EXISTS DraftsBoxRecipients (
    DraftsBoxRecipientsId bigserial PRIMARY KEY,
    DraftsBoxId bigint NOT NULL REFERENCES DraftsBox(DraftsBoxId) ON DELETE CASCADE,
    Email varchar(255) NOT NULL,
    Name varchar(255),
    Type varchar(10) NOT NULL CHECK (Type IN ('to', 'cc', 'bcc')),  -- recipient type
    DeliveryStatus varchar(50) DEFAULT 'sent',  -- individual delivery status
    ReadReceipt boolean DEFAULT false,         -- individual read status
    ReadAt timestamp                           -- when recipient read the message
);
create index if not exists idx_draftboxrecipient ON DraftsBoxRecipients(DraftsBoxId, Email);

CREATE TABLE IF NOT EXISTS DraftBoxAttachments (
    DraftBoxAttachmentsId bigserial PRIMARY KEY,
    DraftsBoxId bigint NOT NULL REFERENCES DraftsBox(DraftsBoxId) ON DELETE CASCADE,
    FileName varchar(255) NOT NULL,
    FilePath varchar(512) NOT NULL,
    FileSize bigint NOT NULL,  -- in bytes
    ContentType varchar(100),
    DownloadCount integer DEFAULT 0,
    CreatedAt timestamp NOT NULL DEFAULT CURRENT_TIMESTAMP,
    HashSha256 varchar(64),  -- for file integrity verification
    IsInline boolean DEFAULT false,  -- for inline attachments (like embedded images)
    ContentId varchar(255)  -- for MIME Content-ID (used in inline attachments)
);

-- Create an index for faster lookups by sentbox_id
CREATE INDEX IF NOT EXISTS idx_Drafts_attachment_draftsbox_id ON DraftsBox(DraftsBoxId);


