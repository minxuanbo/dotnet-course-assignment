const form = document.querySelector(".login-panel form");
const fields = Array.from(form.querySelectorAll("[data-val-required]"));
form.noValidate = true;

function errorFor(field) {
    return document.getElementById(field.getAttribute("aria-describedby"));
}

function validate(field) {
    const invalid = field.value.trim() === "";
    field.setAttribute("aria-invalid", String(invalid));
    errorFor(field).textContent = invalid ? field.dataset.valRequired : "";
    return !invalid;
}

for (const field of fields) {
    field.addEventListener("blur", () => validate(field));
    field.addEventListener("input", () => {
        if (field.hasAttribute("aria-invalid")) {
            validate(field);
        }
    });
}

const serverErrors = fields.filter(field => errorFor(field).textContent.trim() !== "");
for (const field of serverErrors) {
    field.setAttribute("aria-invalid", "true");
}
serverErrors[0]?.focus();

form.addEventListener("submit", event => {
    const invalid = fields.filter(field => !validate(field));
    if (invalid.length > 0) {
        event.preventDefault();
        invalid[0].focus();
    }
});
