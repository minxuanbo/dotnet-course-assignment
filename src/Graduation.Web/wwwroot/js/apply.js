const form = document.getElementById('apply');
const statement = document.getElementById('statement');
const error = document.getElementById('statement-error');
const submit = form.querySelector('button');
form.noValidate = true;
function validate() {
    const value = statement.value.trim();
    error.textContent = !value ? '请填写个人陈述。' : value.length > 2000 ? '个人陈述不能超过 2000 字。' : '';
    statement.setAttribute('aria-invalid', String(!!error.textContent));
    return !error.textContent;
}
if (error.textContent) statement.focus();
statement.addEventListener('blur', validate);
statement.addEventListener('input', () => { if (error.textContent) validate(); });
form.addEventListener('submit', event => {
    if (!validate()) {
        event.preventDefault();
        statement.focus();
        return;
    }
    submit.disabled = true;
    submit.textContent = '正在提交…';
});
window.addEventListener('pageshow', () => {
    submit.disabled = false;
    submit.textContent = '提交报名';
});
