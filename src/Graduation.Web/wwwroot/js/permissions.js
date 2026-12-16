const form = document.querySelector("[data-catalog-editor]");
for (const field of form.querySelectorAll("input[required]")) {
    const error = form.querySelector('[data-valmsg-for="' + field.name + '"]');
    function validate() {
        field.setCustomValidity(field.value.trim() ? "" : field.dataset.valRequired);
        const invalid = !field.validity.valid;
        field.setAttribute("aria-invalid", String(invalid));
        error.textContent = field.validity.patternMismatch ? field.dataset.valRegex : field.validationMessage;
        error.classList.toggle("field-validation-error", invalid);
    }
    field.addEventListener("blur", validate);
    field.addEventListener("invalid", validate);
    field.addEventListener("input", () => {
        if (field.hasAttribute("aria-invalid") || error.textContent) validate();
    });
}
form.querySelector(".input-validation-error")?.focus();
form.addEventListener("submit", event => {
    if (form.elements.Version && form.elements.Enabled.value === "false"
        && !window.confirm("确认停用此权限点？所有关联角色将暂时失去此能力。")) event.preventDefault();
});
