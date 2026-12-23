// Лайтбокс для изображений теории: делегирование клика работает и на статических страницах.
let gallery;
let galleryImage;
let galleryCaption;
let galleryClose;
let galleryReturnFocus = null;

function trapGalleryFocus(event) {
    if (event.key !== 'Tab') {
        return;
    }

    event.preventDefault();
    galleryClose?.focus();
}

function ensureGallery() {
    if (gallery) {
        return;
    }

    gallery = document.createElement('dialog');
    gallery.className = 'gallery-dialog';
    gallery.setAttribute('aria-label', 'Просмотр изображения');
    gallery.innerHTML = `
        <div class="gallery-frame">
            <button type="button" class="gallery-close" aria-label="Закрыть просмотр" title="Закрыть">
                <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor"
                     stroke-width="1.8" stroke-linecap="round" aria-hidden="true">
                    <path d="M6 6l12 12M18 6 6 18"/>
                </svg>
            </button>
            <img class="gallery-image" alt=""/>
            <p class="gallery-caption"></p>
        </div>`;
    document.body.appendChild(gallery);

    galleryImage = gallery.querySelector('.gallery-image');
    galleryCaption = gallery.querySelector('.gallery-caption');
    galleryClose = gallery.querySelector('.gallery-close');

    gallery.addEventListener('click', event => {
        if (event.target === gallery) {
            gallery.close();
        }
    });

    galleryClose.addEventListener('click', () => gallery.close());
    galleryImage.addEventListener('click', event => event.stopPropagation());
    gallery.addEventListener('keydown', trapGalleryFocus);
    gallery.addEventListener('close', () => {
        galleryReturnFocus?.focus?.();
        galleryReturnFocus = null;
    });
}

document.addEventListener('click', event => {
    const trigger = event.target.closest('[data-lightbox]');
    if (!trigger) {
        return;
    }

    event.preventDefault();
    ensureGallery();

    const source = trigger.dataset.lightboxSrc || trigger.getAttribute('href');
    if (!source) {
        return;
    }

    const caption = trigger.dataset.lightboxCaption || '';
    galleryImage.src = source;
    galleryImage.alt = caption || 'Увеличенное изображение';
    galleryCaption.textContent = caption;
    galleryCaption.hidden = caption.length === 0;

    if (typeof gallery.showModal === 'function') {
        if (!gallery.open) {
            galleryReturnFocus = trigger instanceof HTMLElement ? trigger : null;
            gallery.showModal();
        }
    } else {
        gallery.setAttribute('open', '');
    }

    requestAnimationFrame(() => galleryClose?.focus());
});
