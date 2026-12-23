// Защита от двойной отправки и индикация «идёт экспорт/импорт…».
// Делегирование на document, чтобы работать и на статических SSR-страницах.
const resetForm = form => {
    delete form.dataset.submitting;
    for (const button of form.querySelectorAll('button[data-busy-text]')) {
        if (button.dataset.originalHtml) {
            button.innerHTML = button.dataset.originalHtml;
            delete button.dataset.originalHtml;
        }
        button.disabled = button.dataset.wasDisabled === 'true';
        delete button.dataset.wasDisabled;
        button.classList.remove('is-busy');
    }
};

document.addEventListener('submit', event => {
    const form = event.target instanceof HTMLFormElement ? event.target : null;
    if (!form || !form.matches('form[data-busy-submit]')) {
        return;
    }

    if (form.dataset.submitting === 'true') {
        event.preventDefault();
        return;
    }

    form.dataset.submitting = 'true';
    const submitter = event.submitter instanceof HTMLButtonElement ? event.submitter : null;
    const buttons = [...form.querySelectorAll('button[data-busy-text]')];
    window.setTimeout(() => {
        for (const button of buttons) {
            if (button.disabled) {
                continue;
            }

            button.dataset.wasDisabled = 'false';
            button.disabled = true;
            button.classList.add('is-busy');
            if (submitter === button && button.dataset.busyText) {
                button.dataset.originalHtml = button.innerHTML;
                button.textContent = button.dataset.busyText;
            }
        }
    }, 0);
});

window.addEventListener('pageshow', () => {
    for (const form of document.querySelectorAll('form[data-busy-submit]')) {
        resetForm(form);
    }
});
