// GPT Mail front end: message list, reading pane, compose window. No framework needed.
(function () {
    "use strict";

    const tokenMeta = document.querySelector('meta[name="request-verification-token"]');
    const token = tokenMeta ? tokenMeta.content : "";

    // ---------- helpers ----------

    async function request(url, options) {
        const opts = Object.assign({ credentials: "same-origin" }, options || {});
        opts.headers = Object.assign({ "X-Requested-With": "XMLHttpRequest", "Accept": "application/json" }, opts.headers || {});
        if (opts.method && opts.method !== "GET") {
            opts.headers["RequestVerificationToken"] = token;
        }
        const response = await fetch(url, opts);
        if (response.status === 401) {
            window.location.href = "/Account/Login?returnUrl=" + encodeURIComponent(location.pathname + location.search);
            throw new Error("Signed out");
        }
        if (!response.ok) {
            throw new Error("Request failed (" + response.status + ")");
        }
        const type = response.headers.get("content-type") || "";
        return type.indexOf("application/json") >= 0 ? response.json() : null;
    }

    function post(url, data) {
        const body = data instanceof FormData ? data : toForm(data);
        return request(url, { method: "POST", body: body });
    }

    function toForm(data) {
        const form = new FormData();
        Object.keys(data || {}).forEach(function (key) {
            const value = data[key];
            if (Array.isArray(value)) {
                value.forEach(function (v) { form.append(key, v); });
            } else if (value !== undefined && value !== null) {
                form.append(key, value);
            }
        });
        return form;
    }

    let toastTimer = null;
    function toast(message, actionText, action) {
        const el = document.getElementById("toast");
        if (!el) return;
        el.textContent = "";
        const span = document.createElement("span");
        span.textContent = message;
        el.appendChild(span);
        if (actionText && action) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "link-btn";
            btn.textContent = actionText;
            btn.addEventListener("click", function () { el.hidden = true; action(); });
            el.appendChild(btn);
        }
        el.hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { el.hidden = true; }, 6000);
    }

    function formatSize(bytes) {
        const units = ["B", "KB", "MB", "GB"];
        let value = bytes, unit = 0;
        while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
        return (unit === 0 ? value : value.toFixed(1)) + " " + units[unit];
    }

    // ---------- dates in the reader's own time zone ----------

    function formatDates(root) {
        const now = new Date();
        (root || document).querySelectorAll("time[datetime][data-format]").forEach(function (el) {
            const date = new Date(el.getAttribute("datetime"));
            if (isNaN(date.getTime())) return;
            if (el.dataset.format === "full") {
                el.textContent = date.toLocaleString(undefined, {
                    weekday: "short", year: "numeric", month: "short", day: "numeric", hour: "numeric", minute: "2-digit"
                });
            } else if (date.toDateString() === now.toDateString()) {
                el.textContent = date.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" });
            } else if (date.getFullYear() === now.getFullYear()) {
                el.textContent = date.toLocaleDateString(undefined, { month: "short", day: "numeric" });
            } else {
                el.textContent = date.toLocaleDateString(undefined, { year: "2-digit", month: "numeric", day: "numeric" });
            }
            el.title = date.toLocaleString();
        });
    }

    // ---------- top bar ----------

    function initChrome() {
        const navToggle = document.getElementById("nav-toggle");
        if (navToggle) {
            if (localStorage.getItem("gptmail.nav") === "collapsed") document.body.classList.add("nav-collapsed");
            navToggle.addEventListener("click", function () {
                if (window.matchMedia("(max-width: 900px)").matches) {
                    document.body.classList.toggle("nav-open");
                } else {
                    const collapsed = document.body.classList.toggle("nav-collapsed");
                    localStorage.setItem("gptmail.nav", collapsed ? "collapsed" : "open");
                }
            });
        }

        const accountToggle = document.getElementById("account-toggle");
        const accountMenu = document.getElementById("account-menu");
        if (accountToggle && accountMenu) {
            accountToggle.addEventListener("click", function (e) {
                e.stopPropagation();
                accountMenu.hidden = !accountMenu.hidden;
                accountToggle.setAttribute("aria-expanded", String(!accountMenu.hidden));
            });
            document.addEventListener("click", function (e) {
                if (!accountMenu.hidden && !accountMenu.contains(e.target)) {
                    accountMenu.hidden = true;
                    accountToggle.setAttribute("aria-expanded", "false");
                }
            });
        }
    }

    // ---------- unread counts ----------

    function setCount(folder, count) {
        const el = document.querySelector('[data-count-for="' + folder + '"]');
        if (!el) return;
        el.textContent = count > 0 ? String(count) : "";
        const link = el.closest(".folder");
        if (link) link.classList.toggle("has-unread", count > 0);
    }

    function pollCounts() {
        if (!document.querySelector("[data-count-for]")) return;
        setInterval(function () {
            if (document.hidden) return;
            request("/Home/GetUnreadMail").then(function (data) {
                if (!data) return;
                setCount("Inbox", data.unreadCount);
                setCount("Spam", data.spamUnread);
                setCount("Drafts", data.drafts);
            }).catch(function () { /* try again next time */ });
        }, 60000);
    }

    // ---------- stars ----------

    function toggleStar(button, kind, id) {
        const starred = button.dataset.star !== "true";
        post("/Home/ToggleStar", { kind: kind, id: id, starred: starred }).then(function (data) {
            if (!data || !data.success) { toast("Couldn't change the star. Try again."); return; }
            button.dataset.star = String(starred);
            button.classList.toggle("on", starred);
            button.title = starred ? "Starred" : "Not starred";
            button.setAttribute("aria-label", button.title);
        }).catch(function () { toast("Couldn't change the star. Try again."); });
    }

    // ---------- message list ----------

    function initList() {
        const list = document.getElementById("mail-list");
        const selectAll = document.getElementById("select-all");
        const bulkBar = document.getElementById("bulk-actions");
        const mailbox = document.querySelector(".mailbox");
        if (!mailbox) return;

        function selectedRows() {
            return Array.prototype.slice.call(document.querySelectorAll(".mail-row.selected"));
        }

        function refreshSelection() {
            const rows = document.querySelectorAll(".mail-row");
            const selected = selectedRows().length;
            if (bulkBar) bulkBar.hidden = selected === 0;
            if (selectAll) {
                selectAll.checked = rows.length > 0 && selected === rows.length;
                selectAll.indeterminate = selected > 0 && selected < rows.length;
            }
        }

        if (selectAll) {
            selectAll.addEventListener("change", function () {
                document.querySelectorAll(".mail-row").forEach(function (row) {
                    row.classList.toggle("selected", selectAll.checked);
                    row.querySelector(".row-check").checked = selectAll.checked;
                });
                refreshSelection();
            });
        }

        if (list) {
            list.addEventListener("click", function (e) {
                const row = e.target.closest(".mail-row");
                if (!row) return;
                const check = e.target.closest(".check");
                if (check) {
                    const box = row.querySelector(".row-check");
                    if (e.target !== box) box.checked = !box.checked;
                    row.classList.toggle("selected", box.checked);
                    refreshSelection();
                    return;
                }
                const star = e.target.closest(".star");
                if (star) {
                    toggleStar(star, row.dataset.kind, row.dataset.id);
                    return;
                }
                if (row.dataset.draft) {
                    Compose.open(Number(row.dataset.draft));
                } else if (row.dataset.href && row.dataset.href !== "#") {
                    window.location.href = row.dataset.href;
                }
            });
        }

        document.querySelectorAll("[data-bulk]").forEach(function (button) {
            button.addEventListener("click", function () {
                const action = button.dataset.bulk;
                if (action === "emptytrash") {
                    if (!confirm("Delete all messages in Trash forever?")) return;
                    post("/Home/Bulk", { action: "emptytrash", kind: "inbox" }).then(done).catch(failed);
                    return;
                }

                const rows = selectedRows();
                if (rows.length === 0) return;
                const hasSent = rows.some(function (r) { return r.dataset.kind === "sent"; });
                const permanent = action === "delete" || (action === "trash" && hasSent);
                if (permanent && !confirm(rows.length === 1 ? "Delete this message forever?" : "Delete " + rows.length + " messages forever?")) return;

                const byKind = {};
                rows.forEach(function (row) {
                    (byKind[row.dataset.kind] = byKind[row.dataset.kind] || []).push(row.dataset.id);
                });
                Promise.all(Object.keys(byKind).map(function (kind) {
                    return post("/Home/Bulk", { action: action, kind: kind, ids: byKind[kind] });
                })).then(function (results) {
                    const failure = results.find(function (r) { return !r || !r.success; });
                    if (failure) { toast((failure && failure.message) || "That didn't work. Try again."); return; }
                    done();
                }).catch(failed);
            });
        });

        function done() { window.location.reload(); }
        function failed() { toast("That didn't work. Try again."); }
    }

    // ---------- reading a message ----------

    function fitFrame(frame) {
        try {
            const doc = frame.contentDocument;
            if (!doc || !doc.documentElement) return;
            const height = Math.max(doc.documentElement.scrollHeight, doc.body ? doc.body.scrollHeight : 0);
            frame.style.height = (height + 16) + "px";
        } catch (e) {
            frame.style.height = "600px";
        }
    }

    function initMessage() {
        const message = document.querySelector(".message");
        if (!message) return;
        const kind = message.dataset.kind;
        const id = message.dataset.id;

        const frame = message.querySelector(".body-frame");
        if (frame) {
            frame.addEventListener("load", function () {
                fitFrame(frame);
                try {
                    const doc = frame.contentDocument;
                    doc.querySelectorAll("img").forEach(function (img) { img.addEventListener("load", function () { fitFrame(frame); }); });
                    if (window.ResizeObserver && doc.body) {
                        new ResizeObserver(function () { fitFrame(frame); }).observe(doc.body);
                    }
                } catch (e) { /* frame not readable; fixed height is used */ }
            });
            window.addEventListener("resize", function () { fitFrame(frame); });
        }

        const star = message.querySelector(".message-head .star");
        if (star) star.addEventListener("click", function () { toggleStar(star, kind, id); });

        message.querySelectorAll("[data-msg-action]").forEach(function (button) {
            button.addEventListener("click", function () {
                if (button.dataset.confirm && !confirm(button.dataset.confirm)) return;
                post("/Home/Bulk", { action: button.dataset.msgAction, kind: kind, ids: [id] }).then(function (data) {
                    if (!data || !data.success) { toast((data && data.message) || "That didn't work. Try again."); return; }
                    window.location.href = message.dataset.back;
                }).catch(function () { toast("That didn't work. Try again."); });
            });
        });

        message.querySelectorAll("[data-respond]").forEach(function (button) {
            button.addEventListener("click", function () {
                post("/Home/Respond", { kind: kind, id: id, mode: button.dataset.respond }).then(function (data) {
                    if (!data || !data.success) { toast((data && data.message) || "Couldn't start the reply."); return; }
                    Compose.open(data.draftId);
                }).catch(function () { toast("Couldn't start the reply."); });
            });
        });
    }

    // ---------- compose window ----------

    const MaxTotalBytes = 25 * 1024 * 1024;

    const Compose = (function () {
        const box = document.getElementById("compose");
        if (!box) return { open: function () {} };

        const form = document.getElementById("compose-form");
        const draftId = document.getElementById("compose-draft-id");
        const inReplyTo = document.getElementById("compose-in-reply-to");
        const to = document.getElementById("compose-to");
        const cc = document.getElementById("compose-cc");
        const bcc = document.getElementById("compose-bcc");
        const subject = document.getElementById("compose-subject");
        const body = document.getElementById("compose-body");
        const title = document.getElementById("compose-title");
        const saved = document.getElementById("compose-saved");
        const fileInput = document.getElementById("compose-files");
        const attachmentList = document.getElementById("compose-attachments");
        const sendButton = document.getElementById("compose-send");

        let existing = [];      // attachments already stored with the draft
        let pending = [];       // files picked but not uploaded yet
        let removed = [];       // stored attachment ids to remove on next save
        let dirty = false;
        let saveTimer = null;
        let saving = Promise.resolve();
        let busy = false;

        function reset() {
            form.reset();
            draftId.value = "";
            inReplyTo.value = "";
            body.innerHTML = "";
            existing = []; pending = []; removed = [];
            dirty = false;
            saved.textContent = "";
            title.textContent = "New Message";
            document.getElementById("compose-cc-row").hidden = true;
            document.getElementById("compose-bcc-row").hidden = true;
            box.classList.remove("minimized", "maximized");
            renderAttachments();
        }

        function hasContent() {
            return to.value.trim() || cc.value.trim() || bcc.value.trim() || subject.value.trim() ||
                body.textContent.trim() || existing.length || pending.length;
        }

        function renderAttachments() {
            attachmentList.textContent = "";
            existing.forEach(function (a) { attachmentList.appendChild(item(a.fileName, a.size, function () {
                existing = existing.filter(function (x) { return x.id !== a.id; });
                removed.push(a.id);
                changed();
            })); });
            pending.forEach(function (file) { attachmentList.appendChild(item(file.name, file.size, function () {
                pending = pending.filter(function (x) { return x !== file; });
                changed();
            })); });
        }

        function item(name, size, onRemove) {
            const li = document.createElement("li");
            const n = document.createElement("span"); n.className = "name"; n.textContent = name;
            const s = document.createElement("span"); s.className = "size"; s.textContent = "(" + formatSize(size) + ")";
            const x = document.createElement("button");
            x.type = "button"; x.className = "icon-btn small"; x.title = "Remove"; x.setAttribute("aria-label", "Remove " + name);
            x.textContent = "×";
            x.addEventListener("click", function () { onRemove(); renderAttachments(); });
            li.append(n, s, x);
            return li;
        }

        function changed() {
            dirty = true;
            title.textContent = subject.value.trim() || "New Message";
            clearTimeout(saveTimer);
            saveTimer = setTimeout(function () { save(); }, 2000);
        }

        function fields() {
            return {
                DraftId: draftId.value,
                InReplyTo: inReplyTo.value,
                To: to.value,
                Cc: cc.value,
                Bcc: bcc.value,
                Subject: subject.value,
                Body: body.innerHTML
            };
        }

        // Saves are queued so two never run at once.
        function save() {
            clearTimeout(saveTimer);
            saving = saving.then(doSave, doSave);
            return saving;
        }

        async function doSave() {
            if (!dirty || !hasContent() && !draftId.value) return true;
            const data = toForm(fields());
            const files = pending.slice();
            const removing = removed.slice();
            files.forEach(function (f) { data.append("Attachments", f, f.name); });
            removing.forEach(function (id) { data.append("removeAttachmentIds", id); });
            dirty = false;
            saved.textContent = "Saving…";
            try {
                const result = await post("/Home/SaveDraft", data);
                if (!result || !result.success) {
                    dirty = true;
                    saved.textContent = "";
                    toast((result && result.message) || "Couldn't save the draft.");
                    return false;
                }
                draftId.value = result.draftId;
                pending = pending.filter(function (f) { return files.indexOf(f) < 0; });
                removed = removed.filter(function (id) { return removing.indexOf(id) < 0; });
                if (files.length) {
                    const draft = await request("/Home/Draft?id=" + encodeURIComponent(result.draftId));
                    existing = (draft && draft.attachments) || existing;
                    renderAttachments();
                }
                saved.textContent = "Saved";
                return true;
            } catch (e) {
                dirty = true;
                saved.textContent = "";
                return false;
            }
        }

        async function open(id) {
            if (!box.hidden && hasContent()) {
                await save();
            }
            reset();
            box.hidden = false;
            if (!id) {
                to.focus();
                return;
            }
            try {
                const draft = await request("/Home/Draft?id=" + encodeURIComponent(id));
                draftId.value = draft.id;
                to.value = draft.to || "";
                cc.value = draft.cc || "";
                bcc.value = draft.bcc || "";
                subject.value = draft.subject || "";
                body.innerHTML = draft.body || "";
                existing = draft.attachments || [];
                if (cc.value) document.getElementById("compose-cc-row").hidden = false;
                if (bcc.value) document.getElementById("compose-bcc-row").hidden = false;
                title.textContent = subject.value || "New Message";
                renderAttachments();
                (to.value ? body : to).focus();
            } catch (e) {
                toast("Couldn't open the draft.");
            }
        }

        async function close() {
            if (hasContent()) {
                const ok = await save();
                if (ok && draftId.value) toast("Draft saved");
            }
            box.hidden = true;
            reset();
            refreshDraftsList();
        }

        async function discard() {
            clearTimeout(saveTimer);
            await saving;
            const id = draftId.value;
            box.hidden = true;
            reset();
            if (id) {
                try { await post("/Home/DeleteDraft", { id: id }); } catch (e) { /* already gone */ }
            }
            toast("Draft discarded");
            refreshDraftsList();
        }

        function refreshDraftsList() {
            const mailbox = document.querySelector('.mailbox[data-folder="Drafts"]');
            if (mailbox) window.location.reload();
        }

        async function send(e) {
            e.preventDefault();
            if (busy) return;
            if (!(to.value.trim() || cc.value.trim() || bcc.value.trim())) {
                toast("Please specify at least one recipient.");
                to.focus();
                return;
            }
            if (!subject.value.trim() && !body.textContent.trim() && !confirm("Send this message without a subject or text in the body?")) {
                return;
            }
            busy = true;
            sendButton.disabled = true;
            try {
                // Upload any new files and removals with the draft first, then send the draft.
                dirty = true;
                const ok = await save();
                if (!ok) return;
                const result = await post("/Home/SendEmail", toForm(fields()));
                if (!result || !result.success) {
                    toast((result && result.message) || "The message couldn't be sent.");
                    return;
                }
                box.hidden = true;
                reset();
                toast("Message sent", "View message", function () {
                    window.location.href = "/Home/SentEmailDetail?id=" + encodeURIComponent(result.sentId);
                });
                refreshDraftsList();
            } catch (err) {
                toast("The message couldn't be sent. Check your connection and try again.");
            } finally {
                busy = false;
                sendButton.disabled = false;
            }
        }

        function totalBytes() {
            return existing.reduce(function (n, a) { return n + (a.size || 0); }, 0) +
                pending.reduce(function (n, f) { return n + f.size; }, 0);
        }

        // ----- wiring -----
        form.addEventListener("submit", send);
        [to, cc, bcc, subject].forEach(function (input) { input.addEventListener("input", changed); });
        body.addEventListener("input", changed);
        body.addEventListener("paste", function (e) {
            // Paste as plain text so foreign styles and scripts never enter the editor.
            if (!e.clipboardData) return;
            e.preventDefault();
            const text = e.clipboardData.getData("text/plain");
            document.execCommand("insertText", false, text);
        });

        document.getElementById("compose-show-cc").addEventListener("click", function () {
            document.getElementById("compose-cc-row").hidden = false;
            document.getElementById("compose-bcc-row").hidden = false;
            cc.focus();
        });

        fileInput.addEventListener("change", function () {
            Array.prototype.forEach.call(fileInput.files, function (file) { pending.push(file); });
            fileInput.value = "";
            if (totalBytes() > MaxTotalBytes) {
                toast("Attachments can't be larger than 25 MB in total.");
                pending.pop();
            }
            renderAttachments();
            changed();
        });

        box.querySelectorAll("button[data-format]").forEach(function (button) {
            button.addEventListener("mousedown", function (e) { e.preventDefault(); });
            button.addEventListener("click", function () {
                const command = button.dataset.format;
                if (command === "createLink") {
                    const url = prompt("Web address (https://…) or email address");
                    if (!url) return;
                    const value = /^[^@\s]+@[^@\s]+$/.test(url) ? "mailto:" + url : url;
                    if (!/^(https?:|mailto:)/i.test(value)) { toast("Use a link that starts with http:// or https://"); return; }
                    document.execCommand("createLink", false, value);
                } else {
                    document.execCommand(command, false, null);
                }
                changed();
            });
        });

        box.querySelectorAll("[data-compose-cmd]").forEach(function (button) {
            button.addEventListener("click", function (e) {
                e.stopPropagation();
                switch (button.dataset.composeCmd) {
                    case "minimize": box.classList.toggle("minimized"); box.classList.remove("maximized"); break;
                    case "maximize": box.classList.toggle("maximized"); box.classList.remove("minimized"); break;
                    case "close": close(); break;
                    case "discard": discard(); break;
                    case "format": box.classList.toggle("format-off"); break;
                }
            });
        });
        box.querySelector(".compose-head").addEventListener("click", function (e) {
            if (e.target.closest("button")) return;
            box.classList.toggle("minimized");
        });

        document.querySelectorAll('[data-compose="new"]').forEach(function (button) {
            button.addEventListener("click", function () { open(); });
        });

        window.addEventListener("beforeunload", function (e) {
            if (!box.hidden && dirty && hasContent()) {
                e.preventDefault();
                e.returnValue = "";
            }
        });

        box.classList.add("format-off");
        return { open: open };
    })();

    // ---------- Master Settings: copy buttons and confirmations ----------

    function initSettings() {
        document.querySelectorAll("[data-copy]").forEach(function (button) {
            button.addEventListener("click", async function () {
                const target = document.getElementById(button.dataset.copy);
                const text = target ? (target.value !== undefined && target.tagName === "INPUT" ? target.value : target.textContent.trim()) : "";
                if (!text) return;
                try {
                    await navigator.clipboard.writeText(text);
                    toast("Copied");
                } catch (e) {
                    const range = document.createRange();
                    range.selectNodeContents(target);
                    const selection = window.getSelection();
                    selection.removeAllRanges();
                    selection.addRange(range);
                    toast("Press Ctrl+C to copy");
                }
            });
        });
        document.querySelectorAll("form[data-confirm]").forEach(function (form) {
            form.addEventListener("submit", function (e) {
                if (!confirm(form.dataset.confirm)) e.preventDefault();
            });
        });
        document.querySelectorAll("details.row-menu").forEach(function (menu) {
            menu.addEventListener("toggle", function () {
                if (!menu.open) return;
                document.querySelectorAll("details.row-menu[open]").forEach(function (other) {
                    if (other !== menu) other.open = false;
                });
            });
        });
    }

    // ---------- start ----------

    document.addEventListener("DOMContentLoaded", function () {
        initChrome();
        formatDates();
        initSettings();
        initList();
        initMessage();
        pollCounts();
        const params = new URLSearchParams(location.search);
        if (params.get("compose") === "new") Compose.open();
    });
})();
