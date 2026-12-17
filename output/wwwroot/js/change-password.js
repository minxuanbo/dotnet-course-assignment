const form = document.getElementById("change-password");
const current = form.elements.namedItem("CurrentPassword");
const next = form.elements.namedItem("NewPassword");
const confirmation = form.elements.namedItem("ConfirmPassword");
const fields = [current, next, confirmation];
form.noValidate = true;

function errorElement(field) {
    return document.getElementById(field.getAttribute("aria-describedby"));
}

function messageFor(field) {
    if (field.value.trim() === "") {
        return field.dataset.valRequired;
    }

    const { valMinlength, valMinlengthMin, valMaxlength, valMaxlengthMax, valEqualto } = field.dataset;
    if (valMinlength && field.value.length < Number(valMinlengthMin)) return valMinlength;
    if (valMaxlength && field.value.length > Number(valMaxlengthMax)) return valMaxlength;
    if (field === next && field.value === current.value) return "新密码须与旧密码不同。";
    if (field === confirmation && field.value !== next.value) {
        return valEqualto;
    }
    return "";
}

function validate(field) {
    const message = messageFor(field);
    field.setAttribute("aria-invalid", String(Boolean(message)));
    field.classList.toggle("input-validation-error", Boolean(message));
    errorElement(field).textContent = message;
    return !message;
}

for (const field of fields) {
    if (errorElement(field).textContent.trim() !== "") {
        field.setAttribute("aria-invalid", "true");
    }
    field.addEventListener("blur", () => validate(field));
    field.addEventListener("input", () => {
        if (field.hasAttribute("aria-invalid")) {
            validate(field);
        }
        if (field === current && next.hasAttribute("aria-invalid")) validate(next);
        if (field === next && confirmation.hasAttribute("aria-invalid")) {
            validate(confirmation);
        }
    });
}

fields.find(field => field.getAttribute("aria-invalid") === "true")?.focus();

form.addEventListener("submit", event => {
    const invalid = fields.filter(field => !validate(field));
    if (invalid.length) {
        event.preventDefault();
        invalid[0].focus();
    }
});
