// After a refusal, scrolls the first error into view and focuses it.

// One selector so the browser returns both kinds in document order.
const errorSelector = ".dt-field-error, .dt-banner[role=\"alert\"]";

const controlSelector = ":scope > :is(.form-control, .form-select, textarea), :scope > .input-group > .form-control";

// Every banner bound to the same list asks; only the active region's banner reveals, and requests
// before the next frame collapse into one.
let pending = false;

export function reveal(anchor) {
    // Scoped before de-duplication, so a banner that stands down cannot swallow the owner's request.
    const scope = scopeOf(anchor);

    if (!scope || pending) {
        return;
    }

    pending = true;

    requestAnimationFrame(() => {
        pending = false;
        revealIn(scope);
    });
}

// The open dialog the banner is in, else its main. Null when a modal dialog is open elsewhere.
function scopeOf(anchor) {
    if (!anchor || !anchor.isConnected) {
        return null;
    }

    const dialog = anchor.closest("dialog[open]");

    if (dialog) {
        return dialog;
    }

    if (document.querySelector("dialog[open]")) {
        return null;
    }

    return anchor.closest("main");
}

// Skips errors in closed dialogs: their markup is always rendered and bound to the same list.
function firstError(scope) {
    for (const element of scope.querySelectorAll(errorSelector)) {
        const dialog = element.closest("dialog");

        if (dialog && !dialog.open) {
            continue;
        }

        if (element.getClientRects().length === 0) {
            continue;
        }

        return element;
    }

    return null;
}

function revealIn(scope) {
    const error = firstError(scope);

    if (!error) {
        return;
    }

    const isFieldError = error.classList.contains("dt-field-error");
    const wrapper = isFieldError ? error.parentElement : null;
    const target = isFieldError ? wrapper : error;
    // A box with no input (signature pad, photo picker) focuses the sentence itself.
    const focusTarget = isFieldError ? (wrapper?.querySelector(controlSelector) ?? error) : error;

    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const behavior = reduceMotion ? "auto" : "smooth";

    // Focus without scrolling, then scroll once, so reduced motion is respected.
    focusTarget.focus({ preventScroll: true });
    (target ?? error).scrollIntoView({ behavior, block: "center" });
}
