(() => {
    const key = "portal.theme";
    const root = document.documentElement;

    const systemDark = window.matchMedia("(prefers-color-scheme: dark)");

    function syncSwitch() {
        document.querySelector("portal-theme-switch")?.sync();
    }

    function apply(value) {
        root.dataset.theme = value === "dark" || value === "light" ? value : "system";
        syncSwitch();
    }

    try {
        apply(localStorage.getItem(key));
    } catch {
        apply("system");
    }

    window.addEventListener("storage", event => {
        if (event.storageArea !== localStorage || (event.key !== key && event.key !== null)) return;
        apply(localStorage.getItem(key));
    });

    systemDark.addEventListener("change", syncSwitch);

    customElements.define("portal-theme-switch", class extends HTMLElement {
        connectedCallback() {
            this.addEventListener("change", this);
            queueMicrotask(() => this.sync());
        }

        disconnectedCallback() {
            this.removeEventListener("change", this);
        }

        sync() {
            const input = this.querySelector("input");
            if (input) input.checked = root.dataset.theme === "dark"
                || (root.dataset.theme === "system" && systemDark.matches);
        }

        handleEvent(event) {
            apply(event.target.checked ? "dark" : "light");
            try {
                localStorage.setItem(key, root.dataset.theme);
            } catch {
                // Storage may be disabled. The choice still applies to this document.
            }
        }
    });
})();
