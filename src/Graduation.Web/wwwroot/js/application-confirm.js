for (const form of document.querySelectorAll("form[data-confirm]")) {
    const button = form.querySelector("button");
    form.addEventListener("submit", event => {
        if (event.defaultPrevented) return;
        if (button.disabled || !window.confirm(form.dataset.confirm)) {
            event.preventDefault();
            return;
        }
        button.disabled = true;
        form.addEventListener("formdata", e => e.formData.set("confirmed", "true"), { once: true });
    });
    window.addEventListener("pageshow", () => button.disabled = false);
}

for (const form of document.querySelectorAll("form[data-exit]")) {
    const reason = form.elements.Reason;
    const error = form.querySelector(".field-error");
    const dialog = form.querySelector("dialog");
    function validate() {
        const value = reason.value.trim();
        error.textContent = value ? "" : "请填写退出理由。";
        reason.setAttribute("aria-invalid", String(!value));
        return value;
    }
    reason.addEventListener("blur", validate);
    reason.addEventListener("input", () => { if (error.textContent) validate(); });
    form.querySelector("button").addEventListener("click", () => {
        const value = validate();
        if (!value) return reason.focus();
        dialog.querySelector("strong").textContent = value;
        dialog.showModal();
    });
    dialog.querySelector("button").addEventListener("click", () => dialog.close());
    form.addEventListener("submit", event => {
        if (!dialog.open) event.preventDefault();
        else dialog.close();
    });
}
