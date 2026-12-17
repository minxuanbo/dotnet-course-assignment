const panel = document.querySelector("#invitations");
const loading = panel.querySelector("[role=status]");
panel.addEventListener("click", event => {
    if (event.target.closest("a") && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey)
        loading.textContent = "正在加载…";
});
window.addEventListener("pageshow", () => loading.textContent = "");
