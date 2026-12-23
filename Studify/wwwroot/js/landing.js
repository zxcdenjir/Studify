// Лёгкий параллакс композиции на гостевой главной: двигает карточки и ядро
// относительно курсора. При reduced-motion и на сенсорных экранах не активируется.
// Слушатель один на document: гидратация Blazor может пересоздать разметку героя,
// и прямые слушатели на элементах тогда перестали бы работать.
const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
const finePointer = window.matchMedia('(hover: hover) and (pointer: fine)');
const parallaxStates = new WeakMap();

function parallaxState(visual) {
    let state = parallaxStates.get(visual);
    if (!state) {
        state = { frame: 0, x: 0, y: 0 };
        parallaxStates.set(visual, state);
    }
    return state;
}

function applyParallax(visual, state) {
    state.frame = 0;
    visual.style.setProperty('--px', state.x.toFixed(3));
    visual.style.setProperty('--py', state.y.toFixed(3));
}

function scheduleParallax(visual, state) {
    if (!state.frame) {
        state.frame = requestAnimationFrame(() => applyParallax(visual, state));
    }
}

function moveParallax(visual, state, x, y) {
    state.x = x;
    state.y = y;
    scheduleParallax(visual, state);
}

document.addEventListener('pointermove', event => {
    const target = event.target instanceof Element ? event.target : null;
    if (!target) {
        return;
    }

    const visuals = document.querySelectorAll('[data-parallax]');
    if (visuals.length === 0) {
        return;
    }

    const active = !reduceMotion.matches && finePointer.matches;
    for (const visual of visuals) {
        const state = parallaxState(visual);
        const area = visual.closest('.landing') ?? visual;

        if (!active || !area.contains(target)) {
            if (state.x !== 0 || state.y !== 0) {
                moveParallax(visual, state, 0, 0);
            }
            continue;
        }

        const rect = visual.getBoundingClientRect();
        if (rect.width === 0 || rect.height === 0) {
            continue;
        }

        const x = (event.clientX - rect.left) / rect.width;
        const y = (event.clientY - rect.top) / rect.height;
        moveParallax(
            visual,
            state,
            Math.max(-0.5, Math.min(1.5, x * 2 - 1)),
            Math.max(-0.5, Math.min(1.5, y * 2 - 1)));
    }
}, { passive: true });

document.documentElement.addEventListener('pointerleave', () => {
    for (const visual of document.querySelectorAll('[data-parallax]')) {
        const state = parallaxState(visual);
        moveParallax(visual, state, 0, 0);
    }
}, { passive: true });
