const menu = document.querySelector("#menu");
const navigation = document.querySelector("#navigation");
const feedback = document.querySelector("#feedback");
const loading = document.querySelector("#loading");
const confirmation = document.querySelector("#confirmation");
const confirmAction = confirmation.querySelector(".confirm-action");
const heading = document.querySelector("main h1");
if (heading) document.title = heading.textContent.trim() + " · " + document.title;

function closeMenu() {
    menu?.setAttribute("aria-expanded", "false");
}
menu?.addEventListener("click", () => {
    const open = menu.getAttribute("aria-expanded") !== "true";
    menu.setAttribute("aria-expanded", String(open));
    if (open) (navigation.querySelector("[aria-current]") || navigation.querySelector("a")).focus();
});
document.addEventListener("keydown", event => {
    if (event.key === "Escape" && menu?.getAttribute("aria-expanded") === "true") {
        closeMenu();
        menu.focus();
    }
});
function dismissMenu(event) {
    if (!event.target.closest("#navigation, #menu")) closeMenu();
}
document.addEventListener("click", dismissMenu);
document.addEventListener("focusin", dismissMenu);
matchMedia("(min-width: 960px)").addEventListener("change", closeMenu);

const account = document.querySelector(".account-menu");
if (account) {
    const trigger = account.querySelector("summary");
    const actions = account.querySelector(".account-actions");
    let hoverOpened = false;
    let leaveTimer;

    function closeAccount() {
        clearTimeout(leaveTimer);
        account.open = false;
        hoverOpened = false;
    }
    account.addEventListener("pointerenter", event => {
        clearTimeout(leaveTimer);
        if (event.pointerType === "mouse" && !account.open) {
            account.open = true;
            hoverOpened = true;
        }
    });
    account.addEventListener("pointerleave", event => {
        if (event.pointerType === "mouse" && !actions.contains(document.activeElement))
            leaveTimer = setTimeout(closeAccount, 180);
    });
    trigger.addEventListener("click", event => {
        // A mouse click immediately following hover should keep the menu open.
        if (hoverOpened && event.detail > 0) event.preventDefault();
        hoverOpened = false;
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && account.open) {
            closeAccount();
            trigger.focus();
        }
    });
    function dismissAccount(event) {
        if (!account.contains(event.target)) closeAccount();
    }
    document.addEventListener("pointerdown", dismissAccount);
    document.addEventListener("focusin", dismissAccount);
    window.addEventListener("pagehide", closeAccount);
}

for (const input of document.querySelectorAll("input[type=password]")) {
    const wrapper = document.createElement("div");
    wrapper.className = "secret";
    input.before(wrapper);
    const toggle = document.createElement("button");
    toggle.type = "button";
    function render() {
        const concealed = input.type === "password";
        toggle.title = concealed ? "显示密码" : "隐藏密码";
        toggle.setAttribute("aria-label", toggle.title);
        toggle.innerHTML = '<svg class="icon" aria-hidden="true"><use href="/icons.svg#' + (concealed ? "eye" : "hide") + '"/></svg>';
    }
    toggle.addEventListener("click", () => {
        input.type = input.type === "password" ? "text" : "password";
        render();
    });
    window.addEventListener("pagehide", () => { input.type = "password"; render(); });
    render();
    wrapper.append(input, toggle);
}

for (const input of document.querySelectorAll("textarea[maxlength]")) {
    const counter = document.createElement("small");
    counter.className = "counter";
    input.after(counter);
    const update = () => counter.textContent = input.value.length + " / " + input.maxLength;
    input.addEventListener("input", update);
    window.addEventListener("pageshow", update);
    update();
}

function showMessage(text) {
    feedback.textContent = text;
    feedback.hidden = false;
}
const offline = () => showMessage("网络已断开。请保留当前页面，恢复连接后再提交。");
window.addEventListener("offline", offline);
window.addEventListener("online", () => {
    showMessage("网络已恢复，请核对内容后再提交。");
    setTimeout(() => { if (navigator.onLine) feedback.hidden = true; }, 3500);
});

let approvedForm;
let busyForm;
confirmation.querySelector("button").addEventListener("click", () => confirmation.close());
function ask(form, button) {
    const label = button?.textContent.trim() || "提交";
    confirmation.querySelector("h2").textContent = "确认" + label;
    confirmation.querySelector("p").textContent = form.dataset.confirm;
    confirmAction.textContent = label;
    for (const intent of ["approve", "publish"])
        confirmAction.classList.toggle(intent, button?.classList.contains(intent) ?? false);
    confirmAction.onclick = () => {
        confirmation.close();
        // Re-run normal validation and keep the original submitter's name and value.
        approvedForm = form;
        try { form.requestSubmit(button ?? undefined); }
        finally { approvedForm = null; }
    };
    confirmation.showModal();
}

function showLoading() {
    if (loading) loading.hidden = false;
    else showMessage("正在加载…");
}
document.addEventListener("submit", event => {
    if (event.defaultPrevented) return;
    const form = event.target;
    const button = event.submitter;
    if (busyForm || !navigator.onLine) {
        event.preventDefault();
        if (!navigator.onLine) offline();
        return;
    }
    if (form.dataset.confirm) {
        if (approvedForm !== form) {
            event.preventDefault();
            ask(form, button);
            return;
        }
        form.addEventListener("formdata", e => e.formData.set("confirmed", "true"), { once: true });
    }
    busyForm = form;
    form.setAttribute("aria-busy", "true");
    if (form.method === "get") showLoading();
    else showMessage("正在提交…");
    if (button && !button.name && !button.disabled) {
        button.disabled = true;
        button.dataset.locked = "true";
    }
});
document.querySelectorAll("main nav a[href]").forEach(link => {
    link.addEventListener("click", event => {
        if (!event.defaultPrevented && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey)
            showLoading();
    });
});
window.addEventListener("pageshow", () => {
    closeMenu();
    busyForm?.removeAttribute("aria-busy");
    busyForm = null;
    if (loading) loading.hidden = true;
    feedback.hidden = true;
    document.querySelectorAll("button[data-locked]").forEach(button => {
        button.disabled = false;
        delete button.dataset.locked;
    });
    if (!navigator.onLine) offline();
});
