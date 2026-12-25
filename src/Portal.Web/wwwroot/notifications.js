customElements.define("portal-notifications", class extends HTMLElement {
    connectedCallback() {
        this.listeners = new AbortController();
        const options = { capture: true, signal: this.listeners.signal };
        document.addEventListener("pointerdown", this, options);
        document.addEventListener("focusin", this, options);
        document.addEventListener("keydown", this, options);
    }

    disconnectedCallback() {
        this.listeners.abort();
    }

    handleEvent(event) {
        const keyboard = event.type === "keydown";
        if (keyboard ? event.key !== "Escape" : this.parentElement.contains(event.target)) return;

        // Let Blazor close the panel through the same button that opened it.
        const bell = this.parentElement.querySelector(".notification-bell");
        this.listeners.abort();
        bell.click();
        if (keyboard) bell.focus();
    }
});
