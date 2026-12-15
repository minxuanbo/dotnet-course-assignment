const form = document.querySelector("[data-role-editor]");
const state = form.querySelector("#Enabled");
const button = form.querySelector('button[type="submit"]');
const nameInput = form.querySelector("#Name");

nameInput?.addEventListener("blur", () => nameInput.reportValidity());
form.querySelector(".input-validation-error")?.focus();

form.addEventListener("submit", (event) => {
    if (state?.value === "false" && !window.confirm("确认停用该角色？相关账号将失去由此角色授予的权限。")) {
        event.preventDefault();
        return;
    }
    button.disabled = true;
    button.textContent = "正在保存…";
});

const originalLabel = button.textContent;
window.addEventListener("pageshow", () => {
    button.disabled = false;
    button.textContent = originalLabel;
});
