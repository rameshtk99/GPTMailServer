# GPTMailServer

A self-hosted web mail system with its own built-in mail server. People sign up, read and write mail in a Gmail-style web app, and the app sends and receives mail directly over SMTP. No Windows SMTP service and no third-party relay (SendGrid, Gmail SMTP and the like) is needed.

## What it does

- **Web mail** (`/`): Inbox, Starred, Sent, Drafts, Spam and Trash; search; select and act on many messages; star; read/unread; reply, reply all and forward; a floating compose window with formatting, attachments and auto-saved drafts.
- **Receiving**: a built-in SMTP server (RFC 5321) listens on port 25, accepts mail only for its own domains and existing users (it is not an open relay), checks the sender's SPF record, and stores each message (raw `.eml` plus attachments) on disk with its details in PostgreSQL. Mail that fails SPF goes to Spam (or is refused, see `SpfPolicy`).
- **Sending**: messages are DKIM-signed, mail between local users is delivered at once, and mail to other domains goes straight to the recipient's MX server (STARTTLS when offered) through a queue with retries for up to a day. If delivery fails for good, a "Delivery Status Notification (Failure)" lands in the sender's inbox.
- **HTTP API** (`/api/mail/...`) for other systems to send mail, with a per-client API key (only for that client's own domains) or the server-wide Basic credentials from configuration.
- **Master Settings** (`/MasterSettings`, admins only): clients, their domains, DKIM keys, DNS checks, mailboxes, API keys and an activity log, in a Gmail-style settings screen. Changes apply without a restart.

## Requirements

- .NET 10 SDK
- PostgreSQL 13 or newer
- A server with a public IP where inbound and outbound TCP port 25 is open

## Configuration

Secrets never go in `appsettings.json`. Use user secrets in development and environment variables in production:

```bash
dotnet user-secrets --project GPTMailServer set "ConnectionStrings:DefaultConnection" "Host=localhost;Database=gptmail;Username=gptmail;Password=..."
dotnet user-secrets --project GPTMailServer set "MailApi:Username" "..."
dotnet user-secrets --project GPTMailServer set "MailApi:Password" "..."
dotnet user-secrets --project GPTMailServer set "Admin:Emails:0" "admin@example.com"
```

Environment variable form: `ConnectionStrings__DefaultConnection`, `MailApi__Username`, `MailApi__Password`, `SMTP__PrivateKeyLocation`, and so on.

Main settings (`appsettings.json`):

| Setting | Meaning |
| --- | --- |
| `SMTP:Domain` | The main mail domain, for example `example.com`. |
| `SMTP:AdditionalDomains` | Other domains hosted on the same server, for example `[ "company-a.com", "company-b.com" ]`. See Multiple domains. |
| `SMTP:HostName` | Public DNS name of this server, used in the SMTP greeting. It should match the PTR record of the public IP. |
| `SMTP:DefaultSenderId` | Mailbox that receives `postmaster@` and `abuse@` mail for a domain that has no postmaster mailbox of its own in Master Settings. |
| `SMTP:PrivateKeyLocation`, `SMTP:Selector` | DKIM key file (PEM) for the main domain, and the default selector. Only used for a domain that has no key saved in Master Settings. Keep key files outside the repository. |
| `SMTP:DkimKeys` | DKIM key file per configured domain, for example `{ "company-a.com": "/etc/gptmail/dkim/company-a.com.pem" }`. Same fallback rule as above. |
| `Admin:Emails` | Mailboxes that may open Master Settings, for example `[ "admin@example.com" ]`. Empty means nobody. Changes apply at once, without a restart. |
| `DataProtection:KeysFolder` | Folder for the keys that encrypt DKIM private keys in the database (default `App_Data/keys`). Back it up together with the database. |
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

## Master Settings (clients and domains)

One server hosts mail for many clients, each with its own domains. Everything is managed from **Master Settings** in the web app, which only the mailboxes listed in `Admin:Emails` can see; anyone else gets 403 there. Each change is written to the activity log with who made it and from which IP.

- **Clients**: name, contact person, phone, email, address and notes. Turning a client off stops all its domains (no mail in, no sign-in) and its API keys.
- **Domains**: each domain belongs to one client. Per domain you set the DKIM selector, whether people may sign up themselves (off by default, so the admin creates mailboxes), the most mailboxes allowed, the mailbox that receives its `postmaster@` and `abuse@` mail, and notes. A domain can be switched off and on. Changes apply at once, without a restart.
- **DKIM**: adding a domain creates a 2048-bit key for it. The private key is kept in the database, encrypted with ASP.NET Core Data Protection (`DataProtection:KeysFolder`). *Create new key* replaces it, and an existing PEM key can be imported. The page shows the DNS record to publish.
- **DNS**: the domain page lists the MX, SPF, DKIM and DMARC records to publish, ready to copy, and *Check DNS* looks them up live and shows each as OK, warning or missing.
- **Mailboxes**: create mailboxes per domain (the domain's limit applies), reset passwords, and switch mailboxes off and on.
- **API keys**: create keys per client for the systems that send mail through the API. A key is shown once when it is made; only its hash is stored. A key can only send from its own client's active domains, and can be revoked at any time.

The sign-up page lists only active domains that allow sign-up. Self sign-up can't take role names (postmaster, abuse, hostmaster, webmaster, mailer-daemon, noreply, no-reply, root); an admin can still create those mailboxes. An address listed in `Admin:Emails` can be signed up only while no listed admin has a mailbox yet, so the first admin can register and nobody can claim a second admin address afterwards. Create the first admin mailbox before opening the site to the public.

When an admin resets a mailbox password, sessions signed in with the old password end on their next request.

**Upgrading from the config-only setup**: on first start, domains already in the database and those in `SMTP:Domain` and `SMTP:AdditionalDomains` are put under a client named "Default client", with sign-up left on and their DKIM key files still used, so nothing changes for existing users. Rename that client and move keys into the database from Master Settings when convenient.

To add a client: open Master Settings, add the client, add its domain, publish the DNS records shown (the MX of every domain points at the same `SMTP:HostName`), press *Check DNS*, then create its mailboxes and, if it has a system that sends mail, an API key.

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

Master Settings shows these records for each domain, with its own DKIM public key, and checks them live. For a domain kept in configuration only, create a key pair with `openssl genrsa -out example.com.pem 2048` and `openssl rsa -in example.com.pem -pubout`, and put the public key (without the header lines) in its DKIM record. There is only one PTR record, for `SMTP:HostName`, whatever the number of domains.

## Mail API

`POST /api/mail/sendmail`, `sendSingleMail` and `sendDynamicMail` (JSON, or multipart/form-data with attachments) send mail. Authenticate in one of two ways:

- **Client API key** (from Master Settings): send it as `X-Api-Key: gpm_...` or `Authorization: Bearer gpm_...`. `Sender` is required and must be an address on one of that client's active domains; anything else gets 403. A revoked key, or a key of a client that is switched off, gets 401.
- **Server-wide Basic credentials** (`MailApi:Username` / `MailApi:Password`): may send from any of the server's domains; when `Sender` is empty, `SMTP:DefaultSenderId` is used.

```bash
curl -X POST https://mail.example.com/api/mail/sendSingleMail \
  -H "X-Api-Key: gpm_..." -H "Content-Type: application/json" \
  -d '{"Sender":"billing@abc.com.np","Recipient":"customer@example.org","Subject":"Invoice","Body":"..."}'
```

Calls are limited to 120 a minute per IP address.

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

1. Install the .NET 10 Hosting Bundle (ASP.NET Core Runtime) and PostgreSQL.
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

1. Install the ASP.NET Core 10 runtime (`aspnetcore-runtime-10.0`) and PostgreSQL, and create the database role.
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
