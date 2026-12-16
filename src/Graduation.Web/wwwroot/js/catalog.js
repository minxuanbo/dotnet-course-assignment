const loading = document.getElementById('loading');
document.querySelector('.catalog-filters').addEventListener('submit', () => loading.hidden = false);
document.querySelectorAll('.catalog nav a').forEach(link =>
    link.addEventListener('click', () => loading.hidden = false));
window.addEventListener('pageshow', () => loading.hidden = true);
