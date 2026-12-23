// Автоматическое применение фильтров-списков: меняем select — отправляем GET-форму.
// Делегирование на document переживает гидратацию и enhanced-навигацию Blazor.
document.addEventListener('change', event => {
    const select = event.target.closest('select[data-auto-submit]');
    if (!select) {
        return;
    }

    const form = select.form;
    if (!form) {
        return;
    }

    if (typeof form.requestSubmit === 'function') {
        form.requestSubmit();
    } else {
        form.submit();
    }
});
