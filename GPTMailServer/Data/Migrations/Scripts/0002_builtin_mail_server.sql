-- Built-in mail server: stores HTML bodies, raw messages and attachment paths, and adds the outgoing delivery queue.
-- Only adds columns, indexes and tables, widens two text columns and relaxes two constraints. No data is removed.

ALTER TABLE inbox ADD COLUMN IF NOT EXISTS htmlbody text;
ALTER TABLE inbox ADD COLUMN IF NOT EXISTS rawpath varchar(1024);
ALTER TABLE sentbox ADD COLUMN IF NOT EXISTS htmlbody text;
ALTER TABLE inboxattachments ADD COLUMN IF NOT EXISTS filepath varchar(1024);

-- Attachments are kept on disk; the large-object column is no longer required.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_name = 'inboxattachments' AND column_name = 'filedata') THEN
        ALTER TABLE inboxattachments ALTER COLUMN filedata DROP NOT NULL;
    END IF;
END $$;

-- RFC 5322 allows long Message-IDs.
ALTER TABLE inbox ALTER COLUMN messageid TYPE varchar(998);
ALTER TABLE inbox ALTER COLUMN inreplyto TYPE varchar(998);
ALTER TABLE inbox ALTER COLUMN threadid TYPE varchar(998);
ALTER TABLE sentbox ALTER COLUMN messageid TYPE varchar(998);
ALTER TABLE sentbox ALTER COLUMN inreplyto TYPE varchar(998);
ALTER TABLE sentbox ALTER COLUMN threadid TYPE varchar(998);

-- The same message can arrive for several local users, so Message-ID is unique per mailbox, not globally.
ALTER TABLE inbox DROP CONSTRAINT IF EXISTS inbox_messageid_key;
CREATE UNIQUE INDEX IF NOT EXISTS ux_inbox_user_messageid ON inbox (mailuserid, messageid);

CREATE INDEX IF NOT EXISTS idx_inbox_user_folder ON inbox (mailuserid, istrash, isdeleted, receivedat DESC);
CREATE INDEX IF NOT EXISTS idx_sentbox_user_sentat ON sentbox (mailuserid, isdelete, sentat DESC);
CREATE INDEX IF NOT EXISTS idx_draftsbox_user ON draftsbox (mailuserid, createdat DESC);
CREATE INDEX IF NOT EXISTS idx_mailuser_email ON mailuser (lower(emailaddress));

CREATE TABLE IF NOT EXISTS outboundmessage (
    outboundmessageid bigserial PRIMARY KEY,
    sentboxid bigint REFERENCES sentbox (sentboxid) ON DELETE SET NULL,
    mailfrom varchar(320) NOT NULL,
    rawmessage bytea NOT NULL,
    createdat timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS outboundrecipient (
    outboundrecipientid bigserial PRIMARY KEY,
    outboundmessageid bigint NOT NULL REFERENCES outboundmessage (outboundmessageid) ON DELETE CASCADE,
    address varchar(320) NOT NULL,
    domain varchar(255) NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'pending',
    attempts integer NOT NULL DEFAULT 0,
    nextattemptat timestamptz NOT NULL DEFAULT now(),
    lastattemptat timestamptz,
    lasterror varchar(2000),
    lockeduntil timestamptz
);

CREATE INDEX IF NOT EXISTS idx_outboundrecipient_due ON outboundrecipient (status, nextattemptat);
CREATE INDEX IF NOT EXISTS idx_outboundrecipient_message ON outboundrecipient (outboundmessageid);
