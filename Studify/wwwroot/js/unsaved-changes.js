// Защита несохранённых изменений в редакторах: помечаем форму с data-unsaved-guard
// при вводе и предупреждаем при уходе по ссылке или закрытии вкладки.
function dirtyGuardedForms() {
    return [...document.querySelectorAll('form[data-unsaved-guard][data-dirty="true"]')];
}

function clearGuardedForms() {
    document.querySelectorAll('form[data-unsaved-guard]').forEach(form => {
        form.dataset.dirty = 'false';
    });
}

function markDirty(event) {
    const target = event.target;
    if (!(target instanceof Element)) {
        return;
    }

    const form = target.closest('form[data-unsaved-guard]');
    if (!form) {
        return;
    }

    form.dataset.dirty = 'true';
}

document.addEventListener('input', markDirty);
document.addEventListener('change', markDirty);

// Отправка формы — это намеренное сохранение: снимаем защиту, чтобы
// не мешать обычному POST или интерактивному сохранению.
document.addEventListener('submit', event => {
    const form = event.target instanceof Element
        ? event.target.closest('form[data-unsaved-guard]')
        : null;
    if (form) {
        form.dataset.dirty = 'false';
    }
}, true);

document.addEventListener('click', event => {
    const target = event.target instanceof Element ? event.target : null;
    if (!target || dirtyGuardedForms().length === 0) {
        return;
    }

    const link = target.closest('a[href]');
    if (!link) {
        return;
    }

    const href = link.getAttribute('href') || '';
    if (href.startsWith('#')) {
        return;
    }

    if (!window.confirm('В форме есть несохранённые изменения. Уйти со страницы без сохранения?')) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
    }

    clearGuardedForms();
}, true);

window.addEventListener('beforeunload', event => {
    if (dirtyGuardedForms().length === 0) {
        return;
    }

    event.preventDefault();
    event.returnValue = '';
});
