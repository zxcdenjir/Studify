// Тёмная и светлая тема: по умолчанию светлая (как и раньше), выбор хранится
// в localStorage. Скрипт подключён в <head>, поэтому data-theme появляется
// на <html> до отрисовки и страница не мигает.
// Какая иконка у кнопки видна, решает CSS — JS подписи не меняет.
(() => {
    const key = 'studify-theme';
    const root = document.documentElement;

    const saved = () => {
        try {
            const value = localStorage.getItem(key);
            return value === 'dark' || value === 'light' ? value : null;
        } catch {
            return null;
        }
    };

    const apply = theme => {
        root.dataset.theme = theme;
        root.dataset.bsTheme = theme;
    };

    apply(saved() ?? 'light');

    document.addEventListener('click', event => {
        const button = event.target instanceof Element
            ? event.target.closest('[data-theme-toggle]')
            : null;
        if (!button) {
            return;
        }

        const theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
        apply(theme);

        try {
            localStorage.setItem(key, theme);
        } catch {
            // Приватный режим может запрещать localStorage — тема просто не запомнится.
        }
    });
})();
