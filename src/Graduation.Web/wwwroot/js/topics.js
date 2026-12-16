const form = document.querySelector("#topic-form");
const fields = form.querySelectorAll("[required]");
form.noValidate = true;

function validate(field) {
    const value = field.value.trim();
    let message = "";
    if (!value) {
        message = field.tagName === "SELECT" ? "请至少选择一项。" : "请填写此项。";
    } else if (field.name === "Quota") {
        if (!/^[0-9]+$/.test(value) || Number(value) < 1 || Number(value) > 2147483647)
            message = "请输入不超过 2147483647 的正整数名额。";
    } else if (field.maxLength > 0 && value.length > field.maxLength) {
        message = `请将内容缩短到 ${field.maxLength} 个字符以内。`;
    }
    form.querySelector(`[data-valmsg-for="${field.name}"]`).textContent = message;
    field.setAttribute("aria-invalid", String(Boolean(message)));
}

for (const field of fields) {
    if (field.classList.contains("input-validation-error")) field.setAttribute("aria-invalid", "true");
    field.addEventListener("blur", () => validate(field));
    field.addEventListener("input", () => {
        if (field.hasAttribute("aria-invalid")) validate(field);
    });
}

form.querySelector('[aria-invalid="true"]')?.focus();
form.addEventListener("submit", event => {
    fields.forEach(validate);
    const firstError = form.querySelector('[aria-invalid="true"]');
    if (firstError) {
        event.preventDefault();
        firstError.focus();
    }
});
