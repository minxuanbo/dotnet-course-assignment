const panel = document.querySelector("#invitations");
const loading = panel.querySelector("[role=status]");

panel.addEventListener("submit", event => {
    if (event.target.dataset.confirm) return;
    if (loading.textContent) {
        event.preventDefault();
        return;
    }
    loading.textContent = event.target.method === "post" ? "正在提交…" : "正在加载…";
    for (const button of panel.querySelectorAll("button")) button.disabled = true;
});

panel.addEventListener("click", event => {
    if (event.target.closest("a") && !event.ctrlKey && !event.metaKey && !event.shiftKey)
        loading.textContent = "正在加载…";
});

window.addEventListener("pageshow", () => {
    loading.textContent = "";
    for (const button of panel.querySelectorAll("button")) button.disabled = false;
});
