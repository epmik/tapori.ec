(() => {
    "use strict";
    const text = document.body.dataset;
    const menuButton = document.querySelector("[data-menu]");
    const menu = document.getElementById("navigation");

    function setMenu(open) {
        menuButton?.setAttribute("aria-expanded", String(open));
        menu?.classList.toggle("open", open);
    }
    menuButton?.addEventListener("click", () => setMenu(!menu.classList.contains("open")));

    function dismissMenus(target) {
        document.querySelectorAll(".profile[open], .more[open]").forEach(details => {
            if (!details.contains(target)) details.open = false;
        });
        if (!menu?.contains(target) && !menuButton?.contains(target)) setMenu(false);
    }
    document.addEventListener("click", event => dismissMenus(event.target));
    document.addEventListener("keydown", event => {
        if (event.key === "Escape") dismissMenus(null);
    });

    document.querySelectorAll("[data-reveal]").forEach(button => {
        const input = button.parentElement.querySelector("input");
        const label = button.getAttribute("aria-label");
        const icon = button.querySelector("use");
        const href = icon?.getAttribute("href");
        button.addEventListener("click", () => {
            const show = input.type === "password";
            input.type = show ? "text" : "password";
            button.setAttribute("aria-pressed", String(show));
            button.setAttribute("aria-label", show ? text.hidePassword : label);
            icon?.setAttribute("href", show ? href + "-off" : href);
        });
    });

    function validate(field) {
        if (!field.willValidate) return;
        field.setCustomValidity("");
        const value = field.value;
        const validity = field.validity;
        let error = "";
        if (validity.valueMissing || (field.required && !value.trim())) {
            error = text.required;
        } else if (validity.typeMismatch && field.type === "email") {
            error = text.email;
        } else if (field.hasAttribute("data-password-rule") &&
            (value.length < 12 || !/\p{Lu}/u.test(value) || !/\p{Nd}/u.test(value) || !/[^\p{L}\p{Nd}\s]/u.test(value))) {
            error = text.password;
        } else if (field.dataset.match) {
            const other = field.form.elements.namedItem(field.dataset.match).value;
            if (field.dataset.match === "email") {
                if (value.trim().toLowerCase() !== other.trim().toLowerCase()) error = text.emailMismatch;
            } else if (value !== other) error = text.mismatch;
        } else if (!validity.valid) {
            error = text.invalid;
        }
        field.setCustomValidity(error);
    }

    document.querySelectorAll("form").forEach(form => {
        // Keep native validation as a fallback without JavaScript.
        form.noValidate = true;
        form.addEventListener("input", event => event.target.setCustomValidity?.(""));
        form.addEventListener("submit", event => {
            if (form.dataset.busy) {
                event.preventDefault();
                return;
            }
            Array.from(form.elements).forEach(validate);
            const staff = form.querySelector("[data-employees]");
            if (staff && !staff.querySelector("input:checked")) {
                staff.querySelector("input")?.setCustomValidity(text.employeesRequired);
            }
            if (!form.reportValidity()) {
                event.preventDefault();
                return;
            }
            if (form.method === "post" && !form.hasAttribute("data-extend")) {
                // Keep the submitter's name/value in the form while blocking duplicate clicks.
                form.dataset.busy = "true";
                event.submitter?.setAttribute("aria-disabled", "true");
            }
        });
    });
    window.addEventListener("pageshow", () => {
        document.querySelectorAll("form[data-busy]").forEach(form => {
            delete form.dataset.busy;
            form.querySelectorAll('[aria-disabled="true"]').forEach(button => button.removeAttribute("aria-disabled"));
        });
    });

    const booking = document.querySelector("[data-booking]");
    if (booking) {
        const preview = booking.querySelector("[data-preview]");
        const submit = booking.querySelector("[data-submit-label]");
        booking.addEventListener("input", () => {
            booking.elements.namedItem("confirmation").value = "";
            if (preview) preview.hidden = true;
            const reviewing = booking.elements.namedItem("mode").value === "Edit" ||
                Number(booking.elements.namedItem("repeats")?.value) > 0;
            submit.textContent = reviewing ? submit.dataset.reviewLabel : submit.dataset.submitLabel;
        });
        if (preview && !document.querySelector(".conflicts")) {
            preview.scrollIntoView({ block: "nearest" });
        }
    }

    const cutoff = document.querySelector("[data-cutoff]");
    cutoff?.addEventListener("input", () => {
        document.querySelector("[data-destructive] button").disabled = true;
        cutoff.querySelector("button").classList.add("btn-primary");
    });

    // Renew only after actual interaction. Idle tabs share extensions and logout events.
    const dialog = document.getElementById("session-dialog");
    if (!dialog) return;
    const extend = dialog.querySelector("[data-extend]");
    const signOut = dialog.querySelector("[data-exit]");
    const idle = Number(dialog.dataset.idle) * 60000;
    const warning = Math.min(60000, idle / 4);
    const channel = "BroadcastChannel" in window ? new BroadcastChannel("tapori-session") : null;
    let renewedAt = Date.now();
    let timer;
    let pending = false;
    let leaving = false;

    function expire() {
        if (leaving) return;
        leaving = true;
        signOut.requestSubmit();
    }
    function checkTime() {
        window.clearTimeout(timer);
        const remaining = renewedAt + idle - Date.now();
        if (remaining <= 0) {
            expire();
        } else if (remaining <= warning) {
            if (!dialog.open) dialog.showModal();
            timer = window.setTimeout(checkTime, remaining);
        } else {
            if (dialog.open) dialog.close();
            timer = window.setTimeout(checkTime, remaining - warning);
        }
    }
    function markActive() {
        renewedAt = Date.now();
        channel?.postMessage({ renewedAt });
        checkTime();
    }
    async function renew() {
        if (leaving || pending) return;
        pending = true;
        try {
            const response = await fetch(extend.action, {
                method: "POST", credentials: "same-origin", body: new FormData(extend), redirect: "manual"
            });
            if (response.status === 204) markActive();
            else expire();
        } catch {
            // Keep the original deadline if the server could not be reached.
            checkTime();
        } finally {
            pending = false;
        }
    }
    channel?.addEventListener("message", event => {
        if (event.data.signedOut) {
            leaving = true;
            location.reload();
        } else if (event.data.renewedAt > renewedAt) {
            renewedAt = event.data.renewedAt;
            checkTime();
        }
    });
    document.querySelectorAll('form[action$="/account/logout"]').forEach(form => {
        form.addEventListener("submit", () => {
            leaving = true;
            channel?.postMessage({ signedOut: true });
        });
    });
    dialog.addEventListener("cancel", event => event.preventDefault());
    extend.addEventListener("submit", event => {
        event.preventDefault();
        renew();
    });
    for (const name of ["pointerdown", "keydown", "input", "wheel"]) {
        document.addEventListener(name, () => {
            if (!dialog.open && Date.now() - renewedAt >= Math.min(30000, idle / 5)) renew();
        }, { passive: true });
    }
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden) checkTime();
    });
    window.addEventListener("pageshow", event => {
        if (event.persisted) location.reload();
    });
    markActive();
})();
