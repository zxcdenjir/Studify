// QR-код для настройки приложения-аутентификатора.
// Рендерим локальной библиотекой qrcodejs и повторяем при enhanced-навигации.
function getCssColor(name) {
    return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
}

function renderQrCodes() {
    if (typeof QRCode === 'undefined') {
        return;
    }

    document.querySelectorAll('[data-qr]').forEach(element => {
        if (element.dataset.qrReady === 'true') {
            return;
        }

        const text = element.getAttribute('data-qr');
        if (!text) {
            return;
        }

        const options = {
            text,
            width: 220,
            height: 220,
            correctLevel: QRCode.CorrectLevel.M
        };

        const colorDark = getCssColor('--qr-dark');
        if (colorDark) {
            options.colorDark = colorDark;
        }

        const colorLight = getCssColor('--qr-light');
        if (colorLight) {
            options.colorLight = colorLight;
        }

        element.innerHTML = '';
        element.removeAttribute('title');

        new QRCode(element, options);

        element.dataset.qrReady = 'true';
        element.removeAttribute('title');
        element.querySelectorAll('canvas, img').forEach(node => {
            node.removeAttribute('title');
            node.style.width = '100%';
            node.style.height = '100%';
        });
    });
}

function containsQr(node) {
    return node.nodeType === 1
        && (node.matches('[data-qr]') || Boolean(node.querySelector('[data-qr]')));
}

function observeQrCodes() {
    if (typeof MutationObserver === 'undefined' || !document.body) {
        return;
    }

    const observer = new MutationObserver(records => {
        for (const record of records) {
            for (const node of record.addedNodes) {
                if (containsQr(node)) {
                    renderQrCodes();
                    return;
                }
            }
        }
    });

    observer.observe(document.body, { childList: true, subtree: true });
}

renderQrCodes();
document.addEventListener('DOMContentLoaded', renderQrCodes);
document.addEventListener('enhancedload', renderQrCodes);
observeQrCodes();
