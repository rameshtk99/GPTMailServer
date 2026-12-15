using GPTMailServer.Infrastructure;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GPTMailServer.Controllers
{
    /// <summary>
    /// Master Settings: set up clients, their mail domains (with DKIM and DNS), mailboxes and API keys.
    /// Only addresses in Admin:Emails can open it; everyone else gets 403.
    /// </summary>
    [Authorize(Policy = AdminPolicies.MasterAdmin)]
    [Route("MasterSettings")]
    public class MasterSettingsController : Controller
    {
        private const string NoticeKey = "MasterNotice";
        private const string ErrorKey = "MasterError";

        private readonly MasterSettingsService _settings;
        private readonly DnsCheckService _dns;

        public MasterSettingsController(MasterSettingsService settings, DnsCheckService dns)
        {
            _settings = settings;
            _dns = dns;
        }

        private AdminActor Actor => new(User.GetEmail(), HttpContext.Connection.RemoteIpAddress?.ToString());

        [HttpGet("")]
        public IActionResult Index() => RedirectToAction(nameof(Clients));

        // ---------- clients ----------

        [HttpGet("Clients")]
        public async Task<IActionResult> Clients(CancellationToken ct)
        {
            ViewData["Tab"] = MasterSettingsTab.Clients;
            return View(new ClientsPageViewModel { Clients = await _settings.ListClientsAsync(ct) });
        }

        [HttpGet("Clients/New")]
        public IActionResult NewClient()
        {
            ViewData["Tab"] = MasterSettingsTab.Clients;
            return View("Client", new ClientPageViewModel());
        }

        [HttpGet("Clients/{id:long}")]
        public async Task<IActionResult> Client(long id, CancellationToken ct)
        {
            var page = await _settings.GetClientPageAsync(id, ct);
            if (page == null)
            {
                return NotFound();
            }

            ViewData["Tab"] = MasterSettingsTab.Clients;
            return View(page);
        }

        [HttpPost("Clients/Save")]
        public async Task<IActionResult> SaveClient([Bind(Prefix = "Form")] ClientForm form, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return await ClientWithErrorsAsync(form, null, ct);
            }

            var result = await _settings.SaveClientAsync(form, Actor, ct);
            if (!result.Success)
            {
                return await ClientWithErrorsAsync(form, result.Error, ct);
            }

            TempData[NoticeKey] = form.ClientId == 0 ? "Client added. Now add its domain." : "Changes saved.";
            return RedirectToAction(nameof(Client), new { id = result.Id });
        }

        [HttpPost("Clients/{id:long}/Active")]
        public async Task<IActionResult> ClientActive(long id, bool active, CancellationToken ct)
        {
            var result = await _settings.SetClientActiveAsync(id, active, Actor, ct);
            Flash(result, active ? "Client turned on. Its domains work again." : "Client turned off. Its domains no longer receive mail.");
            return RedirectToAction(nameof(Client), new { id });
        }

        [HttpPost("Clients/{id:long}/ApiKeys")]
        public async Task<IActionResult> CreateApiKey(long id, string? name, CancellationToken ct)
        {
            var result = await _settings.CreateApiKeyAsync(id, name, Actor, ct);
            if (!result.Success)
            {
                TempData[ErrorKey] = result.Error;
                return RedirectToAction(nameof(Client), new { id });
            }

            // The key is shown in this response only; it is never stored or shown again.
            var page = await _settings.GetClientPageAsync(id, ct);
            if (page == null)
            {
                return NotFound();
            }

            page.NewApiKey = result.Secret;
            ViewData["Tab"] = MasterSettingsTab.Clients;
            Response.Headers.CacheControl = "no-store";
            return View("Client", page);
        }

        [HttpPost("Clients/{id:long}/ApiKeys/{keyId:long}/Revoke")]
        public async Task<IActionResult> RevokeApiKey(long id, long keyId, CancellationToken ct)
        {
            var result = await _settings.RevokeApiKeyAsync(id, keyId, Actor, ct);
            Flash(result, "API key revoked. Systems using it can no longer send mail.");
            return RedirectToAction(nameof(Client), new { id });
        }

        // ---------- domains ----------

        [HttpGet("Domains")]
        public async Task<IActionResult> Domains(CancellationToken ct)
        {
            ViewData["Tab"] = MasterSettingsTab.Domains;
            return View(new DomainsPageViewModel { Domains = await _settings.ListDomainsAsync(ct) });
        }

        [HttpGet("Domains/New")]
        public async Task<IActionResult> NewDomain(long? clientId, CancellationToken ct)
        {
            var clients = await _settings.ListClientsAsync(ct);
            if (clients.Count == 0)
            {
                TempData[ErrorKey] = "Add the client first, then its domain.";
                return RedirectToAction(nameof(NewClient));
            }

            ViewData["Tab"] = MasterSettingsTab.Domains;
            return View("Domain", new DomainPageViewModel
            {
                Clients = clients,
                Form = new DomainForm { ClientId = clientId ?? 0 }
            });
        }

        [HttpGet("Domains/{id:long}")]
        public async Task<IActionResult> Domain(long id, bool check, CancellationToken ct)
        {
            var page = await LoadDomainPageAsync(id, check, ct);
            return page == null ? NotFound() : View(page);
        }

        [HttpPost("Domains/Create")]
        public async Task<IActionResult> CreateDomain([Bind(Prefix = "Form")] DomainForm form, CancellationToken ct)
        {
            AdminResult? result = null;
            if (ModelState.IsValid)
            {
                result = await _settings.CreateDomainAsync(form, Actor, ct);
                if (result.Success)
                {
                    TempData[NoticeKey] = "Domain added with its own DKIM key. Publish the DNS records below, then press Check DNS.";
                    return RedirectToAction(nameof(Domain), new { id = result.Id });
                }
            }

            ViewData["Tab"] = MasterSettingsTab.Domains;
            if (result?.Error != null)
            {
                ModelState.AddModelError(string.Empty, result.Error);
            }

            return View("Domain", new DomainPageViewModel { Form = form, Clients = await _settings.ListClientsAsync(ct) });
        }

        [HttpPost("Domains/{id:long}/Save")]
        public async Task<IActionResult> UpdateDomain(long id, [Bind(Prefix = "Form")] DomainForm form, CancellationToken ct)
        {
            form.DomainId = id;
            AdminResult? result = null;
            if (ModelState.IsValid)
            {
                result = await _settings.UpdateDomainAsync(form, Actor, ct);
                if (result.Success)
                {
                    TempData[NoticeKey] = "Changes saved.";
                    return RedirectToAction(nameof(Domain), new { id });
                }
            }

            var page = await LoadDomainPageAsync(id, false, ct);
            if (page == null)
            {
                return NotFound();
            }

            // Keep what the admin typed so they can correct it.
            form.DomainName = page.Form.DomainName;
            page.Form = form;
            if (result?.Error != null)
            {
                ModelState.AddModelError(string.Empty, result.Error);
            }

            return View("Domain", page);
        }

        [HttpPost("Domains/{id:long}/Active")]
        public async Task<IActionResult> DomainActive(long id, bool active, CancellationToken ct)
        {
            var result = await _settings.SetDomainActiveAsync(id, active, Actor, ct);
            Flash(result, active ? "Domain turned on." : "Domain turned off. Mail for it is now refused.");
            return RedirectToAction(nameof(Domain), new { id });
        }

        [HttpPost("Domains/{id:long}/Dkim/Generate")]
        public async Task<IActionResult> GenerateDkim(long id, CancellationToken ct)
        {
            var result = await _settings.GenerateDkimKeyAsync(id, Actor, ct);
            Flash(result, "New DKIM key created. Replace the DKIM record in DNS with the new value, or receivers will fail the signature.");
            return RedirectToAction(nameof(Domain), new { id });
        }

        [HttpPost("Domains/{id:long}/Dkim/Import")]
        public async Task<IActionResult> ImportDkim(long id, string? privateKeyPem, CancellationToken ct)
        {
            var result = await _settings.ImportDkimKeyAsync(id, privateKeyPem, Actor, ct);
            Flash(result, "DKIM key imported and stored encrypted.");
            return RedirectToAction(nameof(Domain), new { id });
        }

        [HttpPost("Domains/{id:long}/Mailboxes")]
        public async Task<IActionResult> CreateMailbox(long id, [Bind(Prefix = "NewMailbox")] MailboxForm form, CancellationToken ct)
        {
            AdminResult? result = null;
            if (ModelState.IsValid)
            {
                result = await _settings.CreateMailboxAsync(id, form, Actor, ct);
                if (result.Success)
                {
                    TempData[NoticeKey] = "Mailbox created. Share the address and password with its owner.";
                    return RedirectToAction(nameof(Domain), new { id });
                }
            }

            var page = await LoadDomainPageAsync(id, false, ct);
            if (page == null)
            {
                return NotFound();
            }

            form.Password = string.Empty;
            page.NewMailbox = form;
            ViewData["MailboxError"] = result?.Error ?? "Check the highlighted fields.";
            return View("Domain", page);
        }

        [HttpPost("Domains/{id:long}/Mailboxes/{userId:long}/Password")]
        public async Task<IActionResult> ResetPassword(long id, long userId, string? newPassword, CancellationToken ct)
        {
            var result = await _settings.ResetPasswordAsync(id, userId, newPassword ?? string.Empty, Actor, ct);
            Flash(result, "Password changed.");
            return RedirectToAction(nameof(Domain), new { id });
        }

        [HttpPost("Domains/{id:long}/Mailboxes/{userId:long}/Active")]
        public async Task<IActionResult> MailboxActive(long id, long userId, bool active, CancellationToken ct)
        {
            var result = await _settings.SetMailboxActiveAsync(id, userId, active, Actor, ct);
            Flash(result, active ? "Mailbox turned on." : "Mailbox turned off. Its owner is signed out within a minute.");
            return RedirectToAction(nameof(Domain), new { id });
        }

        // ---------- activity ----------

        [HttpGet("Activity")]
        public async Task<IActionResult> Activity(CancellationToken ct)
        {
            ViewData["Tab"] = MasterSettingsTab.Activity;
            return View(new ActivityPageViewModel { Entries = await _settings.ListActivityAsync(ct) });
        }

        // ---------- helpers ----------

        private async Task<DomainPageViewModel?> LoadDomainPageAsync(long id, bool check, CancellationToken ct)
        {
            var page = await _settings.GetDomainPageAsync(id, ct);
            if (page == null)
            {
                return null;
            }

            page.DnsRecords = _dns.ExpectedRecords(page.Form.DomainName, page.Form.DkimSelector, page.PublicKey);
            if (check)
            {
                page.DnsCheck = await _dns.CheckAsync(page.Form.DomainName, page.Form.DkimSelector, page.PublicKey, ct);
            }

            ViewData["Tab"] = MasterSettingsTab.Domains;
            return page;
        }

        private async Task<IActionResult> ClientWithErrorsAsync(ClientForm form, string? error, CancellationToken ct)
        {
            var page = form.ClientId == 0 ? new ClientPageViewModel() : await _settings.GetClientPageAsync(form.ClientId, ct) ?? new ClientPageViewModel();
            page.Form = form;
            if (error != null)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            ViewData["Tab"] = MasterSettingsTab.Clients;
            return View("Client", page);
        }

        private void Flash(AdminResult result, string success)
        {
            TempData[result.Success ? NoticeKey : ErrorKey] = result.Success ? success : result.Error;
        }
    }
}
