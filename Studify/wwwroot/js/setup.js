// Фокус на заголовке текущего шага мастера настройки.
window.studifySetup = {
    focusHeading(id) {
        requestAnimationFrame(() => {
            const heading = document.getElementById(id);
            if (heading) {
                heading.focus({ preventScroll: false });
            }
        });
    }
};
