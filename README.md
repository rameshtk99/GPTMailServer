# GPTMailServer

A self-hosted web mail system with its own built-in mail server. People sign up, read and write mail in a Gmail-style web app, and the app sends and receives mail directly over SMTP. No Windows SMTP service and no third-party relay (SendGrid, Gmail SMTP and the like) is needed.

## What it does

- **Web mail** (`/`): Inbox, Starred, Sent, Drafts, Spam and Trash; search; select and act on many messages; star; read/unread; reply, reply all and forward; a floating compose window with formatting, attachments and auto-saved drafts.
- **Receiving**: a built-in SMTP server (RFC 5321) listens on port 25, accepts mail only for its own domains and existing users (it is not an open relay), checks the sender's SPF record, and stores each message (raw `.eml` plus attachments) on disk with its details in PostgreSQL. Mail that fails SPF goes to Spam (or is refused, see `SpfPolicy`).
- **Sending**: messages are DKIM-signed, mail between local users is delivered at once, and mail to other domains goes straight to the recipient's MX server (STARTTLS when offered) through a queue with retries for up to a day. If delivery fails for good, a "Delivery Status Notification (Failure)" lands in the sender's inbox.
- **HTTP API** (`/api/mail/...`) for other systems to send mail, protected by Basic credentials from configuration.

## Requirements

- .NET 11 SDK
- PostgreSQL 13 or newer
- A server with a public IP where inbound and outbound TCP port 25 is open

## Configuration

Secrets never go in `appsettings.json`. Use user secrets in development and environment variables in production:

```bash
dotnet user-secrets --project GPTMailServer set "ConnectionStrings:DefaultConnection" "Host=localhost;Database=gptmail;Username=gptmail;Password=..."
dotnet user-secrets --project GPTMailServer set "MailApi:Username" "..."
dotnet user-secrets --project GPTMailServer set "MailApi:Password" "..."
```

Environment variable form: `ConnectionStrings__DefaultConnection`, `MailApi__Username`, `MailApi__Password`, `SMTP__PrivateKeyLocation`, and so on.

Main settings (`appsettings.json`):

| Setting | Meaning |
| --- | --- |
| `SMTP:Domain` | The mail domain, for example `mail.example.com`. More domains can be added to the `domainlist` table. |
| `SMTP:HostName` | Public DNS name of this server, used in the SMTP greeting. It should match the PTR record of the public IP. |
| `SMTP:DefaultSenderId` | Mailbox that receives mail for `postmaster@` and `abuse@`. |
| `SMTP:PrivateKeyLocation`, `SMTP:Selector` | DKIM private key (PEM) and selector. Keep the key outside the repository. |
| `SMTP:InboundPort`, `SMTP:ListenAddress` | Where the built-in server listens (25 in production). |
| `SMTP:CertificatePath`, `SMTP:CertificatePassword` | Optional PFX certificate to offer STARTTLS to senders. |
| `SMTP:SpfPolicy` | `Off`, `Tag` (failing mail goes to Spam) or `Reject`. |
| `Delivery:Enabled` | Turns the outgoing queue on or off. |
| `FileLocation:Inbox/Sent/Draft` | Folders for stored messages and attachments (default `App_Data/Mail/...`). |

The database schema is created and upgraded automatically at startup (`Data/Migrations/Scripts`, recorded in `schema_migrations`). Every script only adds or widens things; nothing is dropped. A manual rollback for the latest step is in `Database/Rollback`.

## DNS records

For a domain `example.com` served by `mail.example.com` at `203.0.113.10`:

| Record | Value |
| --- | --- |
| `A mail.example.com` | `203.0.113.10` |
| `MX example.com` | `10 mail.example.com` |
| `TXT example.com` | `v=spf1 mx -all` |
| `TXT default._domainkey.example.com` | `v=DKIM1; k=rsa; p=<public key>` |
| `TXT _dmarc.example.com` | `v=DMARC1; p=quarantine; rua=mailto:postmaster@example.com` |
| PTR for `203.0.113.10` | `mail.example.com` (ask the hosting provider) |

Create a DKIM key pair with `openssl genrsa -out dkim.key 2048` and `openssl rsa -in dkim.key -pubout`, and put the public key (without the header lines) in the DKIM record.

## Running

```bash
dotnet run --project GPTMailServer
```

On Windows, stop and disable the IIS SMTP service (or anything else using port 25) before starting, and allow port 25 in the firewall. On Linux, either run behind a port redirect from 25 or give the app the `CAP_NET_BIND_SERVICE` capability; do not run it as root.

## Tests

```bash
dotnet test
```

The tests start the built-in SMTP server on a loopback port and never send mail to the internet. Database tests run when `GPTMAIL_TEST_DB` holds a connection string for a PostgreSQL role that may create databases; each test uses its own temporary database.

To compile-check on a machine that only has the .NET 10 SDK, add `-p:MailTargetFramework=net10.0`.
