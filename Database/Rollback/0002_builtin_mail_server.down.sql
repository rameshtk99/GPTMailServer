-- Manual rollback for migration 0002_builtin_mail_server. Never run automatically.
-- Run it only if you go back to the old version of the app, and take a backup first:
-- it deletes the outgoing queue, stored HTML bodies, raw-message paths and attachment paths.
-- Inbox rows that share a Message-ID across users must be cleaned up by hand before the
-- old global unique constraint can be restored, so that step is left commented out.

BEGIN;

DROP TABLE IF EXISTS outboundrecipient;
DROP TABLE IF EXISTS outboundmessage;

DROP INDEX IF EXISTS idx_inbox_user_folder;
DROP INDEX IF EXISTS idx_sentbox_user_sentat;
DROP INDEX IF EXISTS idx_draftsbox_user;
DROP INDEX IF EXISTS idx_mailuser_email;
DROP INDEX IF EXISTS ux_inbox_user_messageid;
-- ALTER TABLE inbox ADD CONSTRAINT inbox_messageid_key UNIQUE (messageid);

ALTER TABLE inbox DROP COLUMN IF EXISTS htmlbody;
ALTER TABLE inbox DROP COLUMN IF EXISTS rawpath;
ALTER TABLE sentbox DROP COLUMN IF EXISTS htmlbody;
ALTER TABLE inboxattachments DROP COLUMN IF EXISTS filepath;

DELETE FROM schema_migrations WHERE id = '0002_builtin_mail_server';

COMMIT;
