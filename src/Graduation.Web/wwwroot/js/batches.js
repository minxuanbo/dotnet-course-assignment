const batchForm = document.querySelector("#batch-form");
const wishLimit = batchForm.elements.WishLimit;
const confirmZero = document.querySelector("#ConfirmZero");
const zeroWishes = document.querySelector("#zero-wishes");
const capacity = document.querySelector("#wish-capacity");

function updateWishLimit() {
    const limit = wishLimit.valueAsNumber;
    const confirm = limit === 1;
    capacity.textContent = `实际可报 ${wishLimit.validity.valid ? limit - 1 : "—"} 份`;
    zeroWishes.hidden = !confirm;
    confirmZero.required = confirm;
}

function showFieldError(input) {
    const error = batchForm.querySelector(`[data-valmsg-for="${input.name}"]`);
    error.textContent = input.validationMessage;
    input.setAttribute("aria-invalid", String(!input.validity.valid));
}

for (const prefix of ["Reg", "Review"]) {
    const start = batchForm.elements[`${prefix}Start`];
    const end = batchForm.elements[`${prefix}End`];
    const update = () => {
        const reversed = start.value && end.value && end.valueAsNumber <= start.valueAsNumber;
        end.setCustomValidity(reversed ? "结束须晚于开始。" : "");
    };
    start.addEventListener("input", () => {
        update();
        if (end.value) showFieldError(end);
    });
    end.addEventListener("input", update);
    update();
}

wishLimit.addEventListener("input", updateWishLimit);
updateWishLimit();

for (const input of batchForm.querySelectorAll("input:not([type=hidden])")) {
    input.addEventListener("blur", () => showFieldError(input));
    input.addEventListener("invalid", () => showFieldError(input));
    input.addEventListener("input", () => {
        if (input.hasAttribute("aria-invalid")) showFieldError(input);
    });
}

batchForm.querySelector(".input-validation-error")?.focus();
