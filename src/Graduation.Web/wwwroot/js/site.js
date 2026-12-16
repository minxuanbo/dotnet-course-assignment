const menu = document.getElementById("menu");
menu?.addEventListener("click", () => {
    menu.setAttribute("aria-expanded", String(menu.getAttribute("aria-expanded") !== "true"));
});

const loading = document.getElementById("loading");
document.addEventListener("submit", event => {
    if (event.defaultPrevented) return;
    const form = event.target;
    if (form.dataset.confirm) {
        if (!window.confirm(form.dataset.confirm)) {
            event.preventDefault();
            return;
        }
        form.addEventListener("formdata", e => e.formData.set("confirmed", "true"), { once: true });
    }
    if (loading && form.method === "get") loading.hidden = false;
    const button = event.submitter;
    // 带名称的确认按钮需要随表单提交值，退出对话框已在提交时关闭。
    if (button && !button.name) button.disabled = true;
});

if (loading) {
    document.querySelectorAll("main nav a[href]").forEach(link =>
        link.addEventListener("click", () => loading.hidden = false));
}
window.addEventListener("pageshow", () => {
    if (loading) loading.hidden = true;
    document.querySelectorAll("button:disabled").forEach(button => button.disabled = false);
});
