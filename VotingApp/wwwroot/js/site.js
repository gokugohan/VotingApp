// Site behaviour: small, dependency-free, progressive enhancement only.
(function () {
    "use strict";

    // ---- Theme toggle: system -> light -> dark ----
    var root = document.documentElement;
    var order = ["system", "light", "dark"];
    function currentTheme() { return root.getAttribute("data-theme") || "system"; }
    function applyTheme(theme) {
        if (theme === "system") root.removeAttribute("data-theme"); else root.setAttribute("data-theme", theme);
        try { if (theme === "system") localStorage.removeItem("theme"); else localStorage.setItem("theme", theme); } catch (e) { }
        document.querySelectorAll(".theme-toggle").forEach(function (btn) {
            btn.setAttribute("aria-label", (btn.getAttribute("data-label") || "Colour theme") + ": " + (btn.getAttribute("data-" + theme) || theme));
            btn.querySelectorAll("[data-theme-icon]").forEach(function (icon) {
                icon.hidden = icon.getAttribute("data-theme-icon") !== theme;
            });
        });
    }
    document.querySelectorAll(".theme-toggle").forEach(function (btn) {
        btn.addEventListener("click", function () {
            applyTheme(order[(order.indexOf(currentTheme()) + 1) % order.length]);
        });
    });
    applyTheme(currentTheme());

    // ---- Mobile navigation ----
    var toggle = document.querySelector(".nav-toggle");
    var nav = document.getElementById("site-nav");
    if (toggle && nav) {
        toggle.addEventListener("click", function () {
            var open = nav.classList.toggle("open");
            toggle.setAttribute("aria-expanded", open ? "true" : "false");
        });
    }

    // Close other open menus when one opens; close on Escape.
    var menus = document.querySelectorAll(".site-header details");
    menus.forEach(function (d) {
        d.addEventListener("toggle", function () {
            if (d.open) menus.forEach(function (o) { if (o !== d) o.open = false; });
        });
    });
    document.addEventListener("keydown", function (e) {
        if (e.key === "Escape") menus.forEach(function (d) { d.open = false; });
    });
    // A click outside an open menu closes it.
    document.addEventListener("click", function (e) {
        menus.forEach(function (d) { if (d.open && !d.contains(e.target)) d.open = false; });
    });

    // ---- Signing out clears pages saved for offline entry (queued sheets stay with the offline page) ----
    document.querySelectorAll('form[action*="Logout"]').forEach(function (form) {
        form.addEventListener("submit", function () {
            if (navigator.serviceWorker && navigator.serviceWorker.controller) navigator.serviceWorker.controller.postMessage("sign-out");
        });
    });

    // ---- Confirmation for destructive or irreversible forms: <form data-confirm="..."> ----
    document.querySelectorAll("form[data-confirm]").forEach(function (form) {
        form.addEventListener("submit", function (e) {
            if (!window.confirm(form.getAttribute("data-confirm"))) e.preventDefault();
        });
    });

    // ---- Prompt for a reason: <form data-prompt="question"> with <input name="reason"> ----
    document.querySelectorAll("form[data-prompt]").forEach(function (form) {
        form.addEventListener("submit", function (e) {
            var answer = window.prompt(form.getAttribute("data-prompt"));
            if (!answer || !answer.trim()) { e.preventDefault(); return; }
            form.querySelector("input[name=reason]").value = answer.trim();
        });
    });

    // ---- Prevent double submission: disable the submit button while posting ----
    document.querySelectorAll("form[method=post]").forEach(function (form) {
        form.addEventListener("submit", function (e) {
            if (e.defaultPrevented) return;
            var btn = form.querySelector("button[type=submit]:not([formnovalidate])");
            if (btn && !form.hasAttribute("data-no-disable")) {
                setTimeout(function () { btn.disabled = true; btn.setAttribute("aria-busy", "true"); }, 0);
            }
        });
    });

    // ---- Live results: <div data-live="signature-url" data-live-signature="..."> ----
    // Polls a tiny signature while the page is visible; when results change, re-fetches the page
    // and swaps the region in place. No WebSocket, no library: cheap on slow connections.
    // Browsers have no Tetun locale; Tetun pages use Portuguese conventions, like the server.
    function locale() { var l = document.documentElement.lang || "en"; return l === "tet" ? "pt-PT" : l === "pt" ? "pt-PT" : "en-GB"; }

    // data-live-interval sets the seconds between checks (default 20). Optional companions anywhere on the page:
    // [data-live-status] (data-live-updated / data-live-checked texts), [data-live-countdown], a [data-live-pause] button.
    document.querySelectorAll("[data-live]").forEach(function (region) {
        var url = region.getAttribute("data-live");
        if (!url) return;
        var signature = region.getAttribute("data-live-signature");
        var seconds = Math.max(5, parseInt(region.getAttribute("data-live-interval"), 10) || 20);
        var busy = false, paused = false, next = seconds;
        var countdown = document.querySelector("[data-live-countdown]");
        var pause = document.querySelector("[data-live-pause]");
        function now() { return new Date().toLocaleTimeString(locale()); }
        // Looked up each time: the status line may sit inside the region that is replaced.
        function setStatus(attr, fallback) {
            var status = document.querySelector("[data-live-status]");
            var text = status && (status.getAttribute(attr) || fallback);
            if (text) status.textContent = text.replace("{0}", now());
        }
        function showCountdown() {
            if (!countdown) return;
            countdown.textContent = paused ? countdown.getAttribute("data-label-paused")
                : (countdown.getAttribute("data-label") || "{0}").replace("{0}", next);
        }
        if (pause) pause.addEventListener("click", function () {
            paused = !paused;
            pause.setAttribute("aria-pressed", paused ? "true" : "false");
            pause.textContent = pause.getAttribute(paused ? "data-label-paused" : "data-label-running");
            if (!paused) { next = 0; tick(); }
            showCountdown();
        });
        function tick() {
            if (document.hidden || busy || paused) return;
            busy = true;
            next = seconds;
            // Polling is not user activity: it must not keep a staff session alive.
            fetch(url, { cache: "no-store", headers: { "X-Background": "1" } })
                .then(function (r) { return r.ok ? r.text() : signature; })
                .then(function (latest) {
                    setStatus("data-live-checked", "");
                    if (latest === signature) return null;
                    return fetch(window.location.href, { cache: "no-store", headers: { "X-Background": "1" } }).then(function (r) { return r.text(); }).then(function (html) {
                        var doc = new DOMParser().parseFromString(html, "text/html");
                        var fresh = doc.querySelector("[data-live]");
                        if (!fresh) return;
                        var open = Array.prototype.map.call(region.querySelectorAll("details[open][id]"), function (d) { return d.id; });
                        var kept = {};
                        region.querySelectorAll("[data-keep][id]").forEach(function (el) { kept[el.id] = el.value; });
                        var expanded = Array.prototype.map.call(region.querySelectorAll("[data-toggle-row][aria-expanded=true]"), function (b) { return b.id; });
                        var focused = document.activeElement && region.contains(document.activeElement) ? document.activeElement.id : null;
                        region.innerHTML = fresh.innerHTML;
                        open.forEach(function (id) { var d = document.getElementById(id); if (d) d.open = true; });
                        expanded.forEach(function (id) { var b = document.getElementById(id); if (b) setRow(b, true); });
                        Object.keys(kept).forEach(function (id) { var el = document.getElementById(id); if (el) { el.value = kept[id]; applyFilter(el); } });
                        if (focused && document.getElementById(focused)) document.getElementById(focused).focus();
                        signature = fresh.getAttribute("data-live-signature");
                        setStatus("data-live-updated", "Results updated {0}");
                    });
                })
                .catch(function () { /* offline: try again next tick */ })
                .then(function () { busy = false; });
        }
        setInterval(function () {
            if (document.hidden || paused || busy) return;
            next -= 1;
            if (next <= 0) tick();
            showCountdown();
        }, 1000);
        showCountdown();
        document.addEventListener("visibilitychange", function () { if (!document.hidden) tick(); });
    });

    // ---- Full screen: <button data-fullscreen="#target" hidden> shown where the browser supports it ----
    document.querySelectorAll("[data-fullscreen]").forEach(function (button) {
        var target = document.querySelector(button.getAttribute("data-fullscreen"));
        if (!target || !document.fullscreenEnabled) return;
        button.hidden = false;
        button.addEventListener("click", function () {
            if (document.fullscreenElement) document.exitFullscreen(); else target.requestFullscreen();
        });
    });
    // A search box with data-filter="#container" narrows the [data-filter-group] sections inside it: a <tbody> whose
    // data-filter-text matches shows all its rows; otherwise only matching rows show. Groups with a match open.
    function applyFilter(input) {
        var container = document.querySelector(input.getAttribute("data-filter"));
        if (!container) return;
        var q = input.value.trim().toLowerCase();
        var any = false;
        container.querySelectorAll("[data-filter-group]").forEach(function (group) {
            var groupHit = false;
            group.querySelectorAll("tbody[data-filter-text]").forEach(function (body) {
                var bodyHit = !q || body.getAttribute("data-filter-text").indexOf(q) >= 0;
                var rowHit = false;
                body.querySelectorAll("tr[data-filter-text]").forEach(function (row) {
                    var show = bodyHit || row.getAttribute("data-filter-text").indexOf(q) >= 0;
                    row.hidden = !show;
                    rowHit = rowHit || show;
                    // A station's vote row follows it: hidden with it, otherwise as its button says.
                    var next = row.nextElementSibling, button = row.querySelector("[data-toggle-row]");
                    if (next && next.classList.contains("votes-row")) next.hidden = !show || !button || button.getAttribute("aria-expanded") !== "true";
                });
                body.hidden = !rowHit;
                groupHit = groupHit || rowHit;
            });
            group.hidden = !groupHit;
            if (q) group.open = groupHit;
            any = any || groupHit;
        });
        var empty = input.parentNode.querySelector("[data-filter-empty]");
        if (empty) empty.hidden = any;
    }
    document.addEventListener("input", function (e) {
        if (e.target && e.target.matches && e.target.matches("input[data-filter]")) applyFilter(e.target);
    });

    // A button with data-toggle-row shows or hides the row named by its aria-controls.
    function setRow(button, expanded) {
        var row = document.getElementById(button.getAttribute("aria-controls"));
        button.setAttribute("aria-expanded", expanded ? "true" : "false");
        if (row) row.hidden = !expanded;
    }
    document.addEventListener("click", function (e) {
        var button = e.target && e.target.closest ? e.target.closest("[data-toggle-row]") : null;
        if (button) setRow(button, button.getAttribute("aria-expanded") !== "true");
    });

    // A link to a closed <details> opens it (the per-post summary links to its section).
    function openTarget(hash) {
        var target = hash && hash.length > 1 ? document.getElementById(decodeURIComponent(hash.slice(1))) : null;
        if (target && target.tagName === "DETAILS") target.open = true;
    }
    document.addEventListener("click", function (e) {
        var link = e.target && e.target.closest ? e.target.closest("a[data-open-target]") : null;
        if (link) openTarget(link.getAttribute("href"));
    });
    openTarget(window.location.hash);

    // A printed page shows every section.
    window.addEventListener("beforeprint", function () {
        document.querySelectorAll("details.post-group").forEach(function (d) { d.open = true; });
    });

    // Selects marked data-autosubmit submit their form when changed (no inline handlers: see the CSP).
    document.addEventListener("change", function (e) {
        var el = e.target;
        if (el && el.matches && el.matches("[data-autosubmit]") && el.form) el.form.submit();
    });

    // ---- Idle sign-out (staff) ----
    // The server ends a session after data-timeout seconds without a request from the user (page loads, form
    // posts, the keep-alive below); the page's own polling does not count. Typing on a page is activity too: it
    // renews the session at most every 5 minutes. All open tabs share the time of the last renewal.
    (function () {
        var dialog = document.getElementById("idle-dialog");
        if (!dialog) return;
        var timeout = +dialog.getAttribute("data-timeout") * 1000, warn = +dialog.getAttribute("data-warn") * 1000;
        var keepUrl = dialog.getAttribute("data-keepalive"), KEY = "votingapp.lastActive";
        var left = dialog.querySelector("[data-idle-left]"), stay = dialog.querySelector("[data-idle-stay]");
        var token = document.querySelector("input[name=__RequestVerificationToken]");
        function last() { var v = +localStorage.getItem(KEY); return v > 0 ? v : Date.now(); }
        function touched() { try { localStorage.setItem(KEY, String(Date.now())); } catch (e) { } }
        touched(); // this page load renewed the session
        var pinging = false;
        function keepAlive() {
            if (pinging) return;
            pinging = true;
            fetch(keepUrl, { method: "POST", credentials: "same-origin", headers: token ? { "RequestVerificationToken": token.value } : {} })
                .then(function (r) { if (r.ok && !r.redirected) touched(); })
                .catch(function () { })
                .then(function () { pinging = false; });
        }
        ["keydown", "input", "pointerdown"].forEach(function (type) {
            document.addEventListener(type, function () {
                if (dialog.open) return;
                if (Date.now() - last() > 5 * 60 * 1000) keepAlive();
            }, { passive: true });
        });
        stay.addEventListener("click", function () { keepAlive(); dialog.close(); });
        function fmt(ms) { var s = Math.max(0, Math.ceil(ms / 1000)); return Math.floor(s / 60) + ":" + ("0" + (s % 60)).slice(-2); }
        setInterval(function () {
            var remaining = timeout - (Date.now() - last());
            if (remaining <= 0) {
                // The session has ended: go to sign-in, coming back here afterwards.
                var url = new URL(dialog.getAttribute("data-login"));
                url.searchParams.set("ReturnUrl", location.pathname + location.search);
                location.assign(url.toString());
                return;
            }
            if (remaining <= warn) {
                left.textContent = fmt(remaining);
                if (!dialog.open && dialog.showModal) { dialog.showModal(); stay.focus(); }
            } else if (dialog.open) {
                dialog.close(); // renewed in another tab
            }
        }, 1000);
    })();

    // ---- Unsaved forms survive a sign-out: <form data-keep-draft> ----
    // What has been typed is kept in this tab (sessionStorage) until the form is sent, and filled back in when the
    // page is opened again, e.g. after signing in again. Hidden fields, files and passwords are never kept.
    document.querySelectorAll("form[data-keep-draft]").forEach(function (form) {
        var key = "votingapp.draft:" + location.pathname + location.search;
        function fields() {
            return Array.prototype.filter.call(form.elements, function (el) {
                return el.name && el.name !== "__RequestVerificationToken" && !/^(hidden|file|password|submit|button)$/.test(el.type);
            });
        }
        try {
            var saved = JSON.parse(sessionStorage.getItem(key) || "null");
            if (saved) {
                var restored = 0;
                fields().forEach(function (el) {
                    if (!(el.name in saved)) return;
                    if (el.type === "checkbox" || el.type === "radio") { el.checked = saved[el.name] === el.value || saved[el.name] === true; }
                    else if (!el.value) { el.value = saved[el.name]; restored++; }
                });
                if (restored > 0) {
                    var note = form.getAttribute("data-draft-restored");
                    if (note) { var p = document.createElement("div"); p.className = "alert alert-info"; p.setAttribute("role", "status"); p.textContent = note; form.insertBefore(p, form.firstChild); }
                    form.dispatchEvent(new Event("input", { bubbles: true }));
                }
            }
        } catch (e) { }
        form.addEventListener("input", function () {
            var data = {};
            fields().forEach(function (el) {
                if (el.type === "checkbox" || el.type === "radio") { if (el.checked) data[el.name] = el.type === "checkbox" ? true : el.value; }
                else if (el.value) data[el.name] = el.value;
            });
            try { sessionStorage.setItem(key, JSON.stringify(data)); } catch (e) { }
        });
        form.addEventListener("submit", function () { try { sessionStorage.removeItem(key); } catch (e) { } });
    });

    // Buttons marked data-print print the page (no inline handlers: see the CSP).
    document.querySelectorAll("[data-print]").forEach(function (b) { b.addEventListener("click", function () { window.print(); }); });

    // Grouped tables marked data-collapsible: each group heading (one <tbody> per group) becomes a button
    // that folds the group's rows; "Expand all / Collapse all" above the table. Without script, all stay open.
    document.querySelectorAll("table[data-collapsible]").forEach(function (table) {
        var groups = Array.prototype.slice.call(table.tBodies).filter(function (b) { return b.querySelector("tr.group-row > th"); });
        if (groups.length < 2) return;
        function setOpen(body, open) {
            body.classList.toggle("is-collapsed", !open);
            body.querySelector(".group-toggle").setAttribute("aria-expanded", open ? "true" : "false");
        }
        var startOpen = table.getAttribute("data-collapsible") !== "collapsed";
        groups.forEach(function (body) {
            var th = body.querySelector("tr.group-row > th");
            var button = document.createElement("button");
            button.type = "button";
            button.className = "group-toggle";
            while (th.firstChild) button.appendChild(th.firstChild);
            th.appendChild(button);
            button.addEventListener("click", function () { setOpen(body, body.classList.contains("is-collapsed")); });
            setOpen(body, startOpen);
        });
        var bar = document.createElement("div");
        bar.className = "group-controls";
        [["data-expand-all", true], ["data-collapse-all", false]].forEach(function (pair) {
            var b = document.createElement("button");
            b.type = "button";
            b.className = "btn btn-ghost btn-sm";
            b.textContent = table.getAttribute(pair[0]);
            b.addEventListener("click", function () { groups.forEach(function (g) { setOpen(g, pair[1]); }); });
            bar.appendChild(b);
        });
        var wrap = table.closest(".table-wrap") || table;
        wrap.parentNode.insertBefore(bar, wrap);
    });

    // Panels marked data-open-wide start open on wide screens; on phones they stay folded unless already open.
    if (window.matchMedia && window.matchMedia("(min-width: 700px)").matches) {
        document.querySelectorAll("details[data-open-wide]").forEach(function (d) { d.open = true; });
    }
})();
