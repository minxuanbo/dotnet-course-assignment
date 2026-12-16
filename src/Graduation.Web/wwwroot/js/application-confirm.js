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
