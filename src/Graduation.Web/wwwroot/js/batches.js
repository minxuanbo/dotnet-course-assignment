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

function validateOrder(start, end, allowEqual = false) {
    const update = () => {
        const delta = end.valueAsNumber - start.valueAsNumber;
        const reversed = allowEqual ? delta < 0 : delta <= 0;
        const message = allowEqual ? "审核开始不得早于报名结束。" : "结束须晚于开始。";
        end.setCustomValidity(reversed ? message : "");
    };
    start.addEventListener("input", () => {
        update();
        if (end.value) showFieldError(end);
    });
    end.addEventListener("input", update);
    update();
}

const { RegStart, RegEnd, ReviewStart, ReviewEnd } = batchForm.elements;
validateOrder(RegStart, RegEnd);
validateOrder(ReviewStart, ReviewEnd);
if (document.querySelector("#review-order")) validateOrder(RegEnd, ReviewStart, true);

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
