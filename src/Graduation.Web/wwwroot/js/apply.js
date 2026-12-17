for (const form of document.querySelectorAll("form[data-statement]")) {
    const statement = form.elements.Statement;
    const pdf = form.elements.Pdf;
    const [error, fileError] = form.querySelectorAll(".field-error");
    form.noValidate = true;
    function validate() {
        const value = statement.value.trim();
        error.textContent = !value ? "请填写个人陈述。" : value.length > 2000 ? "个人陈述不能超过 2000 字。" : "";
        statement.setAttribute("aria-invalid", String(!!error.textContent));
        return !error.textContent;
    }
    function validateFile() {
        const file = pdf.files[0];
        let message = "";
        if (file) {
            if (!/\.pdf$/i.test(file.name)) message = "请选择 PDF 格式的文件。";
            else if (!file.size) message = "附件为空，请重新选择。";
            else if (file.size > 5 * 1024 * 1024) message = "附件不能超过 5 MB，请压缩后重新选择。";
        }
        fileError.textContent = message;
        pdf.setAttribute("aria-invalid", String(!!message));
        return !message;
    }
    if (error.textContent) statement.focus();
    else if (fileError.textContent) pdf.focus();
    statement.addEventListener("blur", validate);
    statement.addEventListener("input", () => { if (error.textContent) validate(); });
    pdf.addEventListener("change", validateFile);
    form.addEventListener("submit", event => {
        const textOk = validate();
        const fileOk = validateFile();
        if (!textOk || !fileOk) {
            event.preventDefault();
            (textOk ? pdf : statement).focus();
        }
    });
}
