const loading = document.getElementById('loading');
document.querySelector('.catalog-filters').addEventListener('submit', () => loading.hidden = false);
document.querySelectorAll('.catalog nav a').forEach(link =>
    link.addEventListener('click', () => loading.hidden = false));
window.addEventListener('pageshow', () => loading.hidden = true);

for (const form of document.querySelectorAll('form[data-review], form[data-disable-on-submit]')) {
    const button = form.querySelector('button');
    form.addEventListener('submit', event => {
        if (button.disabled) event.preventDefault();
        else button.disabled = true;
    });
    window.addEventListener('pageshow', () => button.disabled = false);
}
