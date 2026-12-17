const form = document.querySelector("[data-role-editor]");
const state = form.querySelector("#Enabled");

const nameInput = form.querySelector("#Name");

if (nameInput) {
    const error = document.getElementById("role-name-error");
    function validateName() {
        const empty = !nameInput.value.trim();
        nameInput.setCustomValidity(empty ? "请填写角色名称。" : "");
        nameInput.setAttribute("aria-invalid", String(empty));
        error.textContent = nameInput.validationMessage;
    }
    nameInput.addEventListener("blur", validateName);
    nameInput.addEventListener("invalid", validateName);
    nameInput.addEventListener("input", () => {
        if (nameInput.hasAttribute("aria-invalid") || error.textContent) validateName();
    });
}
form.querySelector(".input-validation-error")?.focus();

form.addEventListener("submit", () => {
    form.dataset.confirm = state?.value === "false" ? "确认停用该角色？相关账号将失去由此角色授予的权限。"
        : form.querySelector("fieldset") && !form.querySelector("input:checked") ? "没有勾选任何项。确认清空当前分配？" : "";
});
