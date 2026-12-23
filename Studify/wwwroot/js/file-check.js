// Проверка размера выбранных файлов до отправки формы и предпросмотр выбранных файлов.
// Сервер повторно проверяет лимиты: клиентская проверка только экономит время студента.
const sizeFormat = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 1 });

const formatSize = (bytes) => {
    if (bytes < 1024) {
        return `${bytes} Б`;
    }

    return bytes < 1024 * 1024
        ? `${sizeFormat.format(bytes / 1024)} КБ`
        : `${sizeFormat.format(bytes / (1024 * 1024))} МБ`;
};

const releasePreviewUrls = (input) => {
    for (const url of input._studifyPreviewUrls ?? []) {
        URL.revokeObjectURL(url);
    }

    input._studifyPreviewUrls = [];
};

const renderPreview = (input, files) => {
    const container = input.id
        ? document.querySelector(`[data-file-preview-for="${input.id}"]`)
        : null;

    if (!container) {
        return;
    }

    releasePreviewUrls(input);
    container.replaceChildren();

    if (files.length === 0) {
        container.hidden = true;
        return;
    }

    const maxBytes = Number(input.dataset.maxBytes || 0);
    const maxTotalBytes = Number(input.dataset.maxTotalBytes || 0);
    const total = files.reduce((sum, file) => sum + file.size, 0);

    for (const file of files) {
        const item = document.createElement("div");
        item.className = "file-preview-item";

        if ((maxBytes > 0 && file.size > maxBytes) || (maxTotalBytes > 0 && total > maxTotalBytes)) {
            item.classList.add("is-over");
        }

        const thumb = document.createElement("div");
        thumb.className = "file-preview-thumb";

        if (file.type.startsWith("image/")) {
            const url = URL.createObjectURL(file);
            input._studifyPreviewUrls.push(url);

            const image = document.createElement("img");
            image.src = url;
            image.alt = `Предпросмотр «${file.name}»`;
            image.loading = "lazy";
            thumb.append(image);
        } else {
            const extension = file.name.includes(".")
                ? file.name.split(".").pop().toUpperCase().slice(0, 4)
                : "FILE";
            const badge = document.createElement("span");
            badge.textContent = extension || "FILE";
            thumb.append(badge);
        }

        const info = document.createElement("div");
        info.className = "file-preview-info";

        const name = document.createElement("span");
        name.className = "file-preview-name";
        name.textContent = file.name;

        const meta = document.createElement("span");
        meta.className = "file-preview-meta";
        const overLimit = maxBytes > 0 && file.size > maxBytes;
        meta.textContent = overLimit
            ? `${formatSize(file.size)} · больше лимита`
            : formatSize(file.size);

        info.append(name, meta);
        item.append(thumb, info);
        container.append(item);
    }

    container.hidden = false;
};

document.addEventListener("change", (event) => {
    const input = event.target;

    if (!(input instanceof HTMLInputElement) || input.type !== "file") {
        return;
    }

    input.setCustomValidity("");

    const files = Array.from(input.files ?? []);
    const hint = input.id
        ? document.querySelector(`[data-file-hint-for="${input.id}"]`)
        : null;

    if (hint) {
        if (files.length === 0) {
            hint.textContent = "";
        } else {
            const total = files.reduce((sum, file) => sum + file.size, 0);

            hint.textContent = files.length === 1
                ? `Выбран файл «${files[0].name}» · ${formatSize(files[0].size)}`
                : `Выбрано файлов: ${files.length} · ${formatSize(total)}`;
        }
    }

    renderPreview(input, files);

    const maxBytes = Number(input.dataset.maxBytes || 0);
    const maxTotalBytes = Number(input.dataset.maxTotalBytes || 0);

    if (maxBytes > 0) {
        const oversized = files.find((file) => file.size > maxBytes);

        if (oversized) {
            const maxLabel = input.dataset.maxLabel || "лимит";
            input.setCustomValidity(`Файл «${oversized.name}» больше ${maxLabel}.`);
            input.reportValidity();
            return;
        }
    }

    if (maxTotalBytes > 0) {
        const total = files.reduce((sum, file) => sum + file.size, 0);

        if (total > maxTotalBytes) {
            const maxTotalLabel = input.dataset.maxTotalLabel || "лимит";
            input.setCustomValidity(`Суммарный размер файлов больше ${maxTotalLabel}.`);
            input.reportValidity();
            return;
        }
    }

    const maxFiles = Number(input.dataset.maxFiles || 0);
    const existingFiles = Number(input.dataset.maxFilesExisting || 0);

    if (maxFiles > 0 && existingFiles + files.length > maxFiles) {
        input.setCustomValidity(`Можно добавить не больше ${maxFiles} файлов.`);
        input.reportValidity();
    }
});

// Сброс формы очищает file input без события change — убираем и предпросмотр.
document.addEventListener("reset", (event) => {
    const form = event.target;

    if (!(form instanceof HTMLFormElement)) {
        return;
    }

    for (const input of form.querySelectorAll('input[type="file"]')) {
        releasePreviewUrls(input);

        const container = input.id
            ? document.querySelector(`[data-file-preview-for="${input.id}"]`)
            : null;

        if (container) {
            container.replaceChildren();
            container.hidden = true;
        }

        const hint = input.id
            ? document.querySelector(`[data-file-hint-for="${input.id}"]`)
            : null;

        if (hint) {
            hint.textContent = "";
        }
    }
});
