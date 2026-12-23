// Навигация: закрытие мобильного меню по ссылке и подтверждение выхода.
// Делегирование на document переживает интерактивную гидратацию Blazor:
// при ней узлы меню и диалога могут пересоздаваться, а прямые слушатели теряются.
let logoutReturnFocus = null;

function trapDialogFocus(dialog, event) {
    if (event.key !== 'Tab') {
        return;
    }

    const focusable = [...dialog.querySelectorAll('button:not([disabled]), a[href], input:not([disabled]):not([type="hidden"]), select, textarea')]
        .filter(element => element.getClientRects().length > 0);
    if (focusable.length === 0) {
        return;
    }

    const first = focusable[0];
    const last = focusable[focusable.length - 1];

    if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
    }
}

function bindLogoutDialog(dialog) {
    if (dialog.dataset.focusBound === 'true') {
        return;
    }

    dialog.dataset.focusBound = 'true';
    dialog.addEventListener('keydown', event => trapDialogFocus(dialog, event));
    dialog.addEventListener('close', () => {
        logoutReturnFocus?.focus?.();
        logoutReturnFocus = null;
    });
}

document.addEventListener('click', event => {
    const target = event.target instanceof Element ? event.target : null;
    if (!target) {
        return;
    }

    const toggle = document.getElementById('nav-toggle');
    if (toggle && target.closest('#app-sidebar a.side-link')) {
        toggle.checked = false;
    }

    const openButton = target.closest('[data-logout-open]');
    if (openButton) {
        event.preventDefault();
        const dialog = document.getElementById('logout-dialog');
        if (dialog && !dialog.open) {
            bindLogoutDialog(dialog);
            logoutReturnFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
            if (typeof dialog.showModal === 'function') {
                dialog.showModal();
            } else {
                dialog.setAttribute('open', '');
            }
            requestAnimationFrame(() => {
                dialog.querySelector('[data-logout-close]')?.focus();
            });
        }
        return;
    }

    const closeButton = target.closest('#logout-dialog [data-logout-close]');
    if (closeButton) {
        closeButton.closest('dialog')?.close();
        return;
    }

    // Клик по затемнению (вне карточки) закрывает диалог.
    if (target instanceof HTMLDialogElement && target.id === 'logout-dialog') {
        target.close();
    }
});
