const editor = document.querySelector(".user-editor form");
if (editor) {
    editor.noValidate = true;
    const fields = [...editor.querySelectorAll("input:not([type=hidden]), select")];
    const { StudentNo, MajorId } = editor.elements;
    function validate(field) {
        let message = field.required && !field.value.trim() ? field.dataset.valRequired : "";
        if (field === StudentNo && MajorId.value && !field.value.trim()) message = "请填写学号。";
        if (field === MajorId && StudentNo.value.trim() && !field.value) message = "请为学生选择专业。";
        field.setAttribute("aria-invalid", String(!!message));
        field.closest(".field").querySelector(".field-error").textContent = message;
        return !message;
    }

    for (const field of fields) {
        if (field.classList.contains("input-validation-error")) field.setAttribute("aria-invalid", "true");
        field.addEventListener("blur", () => {
            if (field.getAttribute("aria-invalid") !== "true") validate(field);
        });
        field.addEventListener("input", () => {
            if (field.hasAttribute("aria-invalid")) validate(field);
            const paired = field === StudentNo ? MajorId : field === MajorId ? StudentNo : null;
            if (paired?.hasAttribute("aria-invalid")) validate(paired);
        });
    }
    editor.querySelector('[aria-invalid="true"]')?.focus();
    editor.addEventListener("submit", event => {
        const invalid = fields.filter(field => !validate(field));
        if (invalid.length) {
            event.preventDefault();
            invalid[0].focus();
        }
    });
}
