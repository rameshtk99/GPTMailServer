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
| `SMTP:Domain` | The main mail domain, for example `example.com`. |
| `SMTP:AdditionalDomains` | Other domains hosted on the same server, for example `[ "company-a.com", "company-b.com" ]`. See Multiple domains. |
| `SMTP:HostName` | Public DNS name of this server, used in the SMTP greeting. It should match the PTR record of the public IP. |
| `SMTP:DefaultSenderId` | Mailbox that receives mail for `postmaster@` and `abuse@`. |
| `SMTP:PrivateKeyLocation`, `SMTP:Selector` | DKIM private key (PEM) for the main domain, and the selector. Keep keys outside the repository. |
| `SMTP:DkimKeys` | DKIM key file per additional domain, for example `{ "company-a.com": "/etc/gptmail/dkim/company-a.com.pem" }`. |
| `SMTP:InboundPort`, `SMTP:ListenAddress` | Where the built-in server listens (25 in production). |
| `SMTP:CertificatePath`, `SMTP:CertificatePassword` | Optional PFX certificate to offer STARTTLS to senders. |
| `SMTP:SpfPolicy` | `Off`, `Tag` (failing mail goes to Spam) or `Reject`. |
| `Delivery:Enabled` | Turns the outgoing queue on or off. |
| `FileLocation:Inbox/Sent/Draft` | Folders for stored messages and attachments (default `App_Data/Mail/...`). |

## Database

The database works the same way as in CAS: the schema is an EF Core model (`Data/MailDbContext.cs`) with generated migrations in `Data/Migrations`.

- At startup the app logs which server and database it uses, creates the database if it does not exist, and applies any pending migrations. It retries for a short while if PostgreSQL is still starting. Applied migrations are recorded in `__MailMigrationsHistory`.
- The PostgreSQL role in the connection string needs permission to create the database the first time (or create an empty database for it yourself).
- The domains in `SMTP:Domain` and `SMTP:AdditionalDomains` are added to the `domainlist` table at startup. Existing rows are left as they are.

To change the schema, edit the model and add a migration:

```bash
cd GPTMailServer
dotnet tool restore
dotnet ef migrations add <Name> --output-dir Data/Migrations
```

The next start applies it. To undo the latest migration on a database, run `dotnet ef database update <PreviousMigrationName>`.

## Multiple domains (shared hosting)

One server can host mail for many domains. Each user belongs to exactly one domain.

1. Add the domain to `SMTP:AdditionalDomains` (or insert it into the `domainlist` table) and restart.
2. Publish its DNS records (MX, SPF, DKIM, DMARC, below). The MX of every domain points at the same `SMTP:HostName`.
3. Create a DKIM key for it and add the file path under `SMTP:DkimKeys`. Without a key, mail from that domain goes out unsigned and is more likely to land in spam.

People can then sign up as `name@thatdomain`, and mail between domains on the same server is delivered at once. To switch a domain off, set `isactive = false` on its `domainlist` row: the server then refuses mail for it and its users can no longer sign in. There is no admin screen for domains yet.

## DNS records

For each domain, here `example.com`, served by `mail.example.com` at `203.0.113.10`:

| Record | Value |
| --- | --- |
| `A mail.example.com` | `203.0.113.10` |
| `MX example.com` | `10 mail.example.com` |
| `TXT example.com` | `v=spf1 mx -all` |
| `TXT default._domainkey.example.com` | `v=DKIM1; k=rsa; p=<public key>` |
| `TXT _dmarc.example.com` | `v=DMARC1; p=quarantine; rua=mailto:postmaster@example.com` |
| PTR for `203.0.113.10` | `mail.example.com` (ask the hosting provider) |

Create a DKIM key pair per domain with `openssl genrsa -out example.com.pem 2048` and `openssl rsa -in example.com.pem -pubout`, and put the public key (without the header lines) in that domain's DKIM record. There is only one PTR record, for `SMTP:HostName`, whatever the number of domains.

## Running

```bash
dotnet run --project GPTMailServer
```

For a server, publish once and run the published folder:

```bash
dotnet publish GPTMailServer -c Release -o /path/to/gptmailserver
```

Before going live, check that the hosting provider allows outbound port 25 (many block it until asked) and sets the PTR record.

### Windows Server

1. Install the .NET 11 Hosting Bundle (ASP.NET Core Runtime) and PostgreSQL.
2. Free port 25: stop and disable the IIS SMTP service (`SMTPSVC`) and anything else listening there (`netstat -ano | findstr :25`).
3. Open the firewall:
   ```powershell
   New-NetFirewallRule -DisplayName "GPTMail SMTP" -Direction Inbound -Protocol TCP -LocalPort 25 -Action Allow
   New-NetFirewallRule -DisplayName "GPTMail Web" -Direction Inbound -Protocol TCP -LocalPort 80,443 -Action Allow
   ```
4. Publish to a folder such as `C:\GPTMailServer` and put the DKIM keys in a folder outside it.
5. Install it as a Windows Service (the app supports this directly) and set the secrets as service environment variables:
   ```powershell
   sc.exe create GPTMailServer binPath= "C:\GPTMailServer\GPTMailServer.exe --urls https://0.0.0.0:443;http://0.0.0.0:80" start= auto
   reg add HKLM\SYSTEM\CurrentControlSet\Services\GPTMailServer /v Environment /t REG_MULTI_SZ /d "ConnectionStrings__DefaultConnection=Host=localhost;Database=gptmail;Username=gptmail;Password=...\0MailApi__Username=...\0MailApi__Password=..."
   sc.exe start GPTMailServer
   ```
   For HTTPS, configure a Kestrel certificate (`Kestrel__Certificates__Default__Path` and `__Password`), or host the web part behind IIS with the ASP.NET Core Module and keep the service for port 25.
6. Give the service account write access to the `FileLocation` folders (default `App_Data\Mail` under the app folder). Logs go to the Windows Event Log.

### Linux (Ubuntu or Debian)

1. Install the ASP.NET Core 11 runtime (`aspnetcore-runtime-11.0`) and PostgreSQL, and create the database role.
2. Create a user and folders, and publish into `/opt/gptmailserver`:
   ```bash
   sudo useradd --system --home /opt/gptmailserver gptmail
   sudo mkdir -p /var/lib/gptmail /etc/gptmail/dkim
   sudo chown gptmail /var/lib/gptmail && sudo chmod 750 /etc/gptmail/dkim
   ```
3. Put the secrets in `/etc/gptmail/gptmail.env` (owned by root, mode 600):
   ```
   ConnectionStrings__DefaultConnection=Host=localhost;Database=gptmail;Username=gptmail;Password=...
   MailApi__Username=...
   MailApi__Password=...
   FileLocation__Inbox=/var/lib/gptmail/inbox
   FileLocation__Sent=/var/lib/gptmail/sent
   FileLocation__Draft=/var/lib/gptmail/drafts
   ASPNETCORE_URLS=http://127.0.0.1:5000
   ```
4. Create `/etc/systemd/system/gptmailserver.service`. The capability lets it listen on port 25 without running as root:
   ```ini
   [Unit]
   Description=GPTMailServer
   After=network-online.target postgresql.service

   [Service]
   Type=notify
   User=gptmail
   WorkingDirectory=/opt/gptmailserver
   ExecStart=/usr/bin/dotnet /opt/gptmailserver/GPTMailServer.dll
   EnvironmentFile=/etc/gptmail/gptmail.env
   AmbientCapabilities=CAP_NET_BIND_SERVICE
   Restart=always

   [Install]
   WantedBy=multi-user.target
   ```
   Then `sudo systemctl daemon-reload && sudo systemctl enable --now gptmailserver`, and read logs with `journalctl -u gptmailserver -f`.
5. Put nginx in front for the web part with a Let's Encrypt certificate (`proxy_pass http://127.0.0.1:5000`). Port 25 is served by the app itself, not nginx.
6. Open the firewall: `sudo ufw allow 25,80,443/tcp`.

## Tests

```bash
dotnet test
```

The tests start the built-in SMTP server on a loopback port and never send mail to the internet. Database tests run when `GPTMAIL_TEST_DB` holds a connection string for a PostgreSQL role that may create databases; each test uses its own temporary database.

To compile-check on a machine that only has the .NET 10 SDK, add `-p:MailTargetFramework=net10.0`.
