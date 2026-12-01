// Pointer events cover finger, stylus and mouse; pointer capture keeps a stroke attached when it
// leaves the canvas. State is per element in a WeakMap so two pads never share a stroke.
// The first inked move is reported to .NET once, never every move.

const pads = new WeakMap();

export function attach(element, component) {
    if (!element || pads.has(element)) {
        return;
    }

    const context = element.getContext("2d");
    const state = { context, component, drawing: false, marked: false, lastPoint: null, listeners: {} };

    // Without sizing the backing store, a canvas defaults to 300x150 and strokes drift from the finger.
    resize(element, state);

    context.lineWidth = 2;
    context.lineCap = "round";
    context.lineJoin = "round";
    context.strokeStyle = readInk(element);

    // The box is passed in so many coalesced samples cost one layout read.
    const point = (event, box = element.getBoundingClientRect()) =>
        ({ x: event.clientX - box.left, y: event.clientY - box.top });

    const onDown = (event) => {
        state.drawing = true;

        // A press alone marks nothing: a bare tap leaves no ink and would send a blank PNG.
        state.lastPoint = point(event);

        element.setPointerCapture(event.pointerId);

        event.preventDefault();
    };

    const onMove = (event) => {
        if (!state.drawing) {
            return;
        }

        // Draw every coalesced sample so fast curves stay curves; each segment is its own short path
        // so stroke() cost does not grow with the signature.
        const samples = event.getCoalescedEvents?.() ?? [event];
        const box = element.getBoundingClientRect();
        let inked = false;

        for (const sample of samples.length ? samples : [event]) {
            const next = point(sample, box);
            const from = state.lastPoint ?? next;

            // Jitter at the press point draws nothing and must not mark the pad.
            if (next.x === from.x && next.y === from.y) {
                continue;
            }

            context.beginPath();
            context.moveTo(from.x, from.y);
            context.lineTo(next.x, next.y);
            context.stroke();

            state.lastPoint = next;
            inked = true;
        }

        if (inked && !state.marked) {
            state.marked = true;

            report(state);
        }

        event.preventDefault();
    };

    const onUp = (event) => {
        if (!state.drawing) {
            return;
        }

        state.drawing = false;
        state.lastPoint = null;

        if (element.hasPointerCapture(event.pointerId)) {
            element.releasePointerCapture(event.pointerId);
        }
    };

    state.listeners = { onDown, onMove, onUp };

    element.addEventListener("pointerdown", onDown);
    element.addEventListener("pointermove", onMove);
    element.addEventListener("pointerup", onUp);
    element.addEventListener("pointercancel", onUp);

    pads.set(element, state);
}

export function read(element) {
    const state = element && pads.get(element);

    // Null rather than a blank PNG, which the validator would accept.
    if (!state || !state.marked) {
        return null;
    }

    const url = element.toDataURL("image/png");
    const comma = url.indexOf(",");

    return comma < 0 ? null : url.slice(comma + 1);
}

export function marked(element) {
    const state = element && pads.get(element);

    return Boolean(state && state.marked);
}

export function clear(element) {
    const state = element && pads.get(element);

    if (!state) {
        return;
    }

    state.context.clearRect(0, 0, element.width, element.height);
    state.marked = false;

    // End any stroke in progress, or the next move would draw from a wiped point and re-mark the pad.
    state.drawing = false;
    state.lastPoint = null;
}

export function detach(element) {
    const state = element && pads.get(element);

    if (!state) {
        return;
    }

    element.removeEventListener("pointerdown", state.listeners.onDown);
    element.removeEventListener("pointermove", state.listeners.onMove);
    element.removeEventListener("pointerup", state.listeners.onUp);
    element.removeEventListener("pointercancel", state.listeners.onUp);

    pads.delete(element);
}

function report(state) {
    if (!state.component) {
        return;
    }

    state.component.invokeMethodAsync("NotifyMarkedAsync").catch(() => {
        // The circuit is gone; the drawing does not depend on the server hearing about it.
    });
}

function resize(element, state) {
    const box = element.getBoundingClientRect();
    const ratio = window.devicePixelRatio || 1;

    // Zero inside a not-yet-shown dialog: fall back to the attribute size.
    element.width = Math.max(1, Math.round((box.width || element.clientWidth || 300) * ratio));
    element.height = Math.max(1, Math.round((box.height || element.clientHeight || 150) * ratio));

    state.context.setTransform(ratio, 0, 0, ratio, 0, 0);
}

function readInk(element) {
    const value = getComputedStyle(element).getPropertyValue("--dt-signature-ink").trim();

    // A canvas does not understand currentColor; fall back to the computed text colour.
    return value || getComputedStyle(element).color;
}
