// Every dismissal (Escape, backdrop, close action) reaches .NET through the element's close event.

const listeners = new WeakMap();

export function open(element, dotNetRef) {
    if (!element || element.open) {
        return;
    }

    // Attached once per element: re-registering would notify .NET twice for one dismissal.
    if (!listeners.has(element)) {
        const onClose = () => dotNetRef.invokeMethodAsync("NotifyClosedAsync");

        // A backdrop press targets the dialog itself; a press in the panel targets a descendant.
        // The press, the release and the click must all be on the backdrop: a drag between panel and
        // backdrop dispatches its click to the dialog and must not discard a half-filled form.
        let pressedOnBackdrop = false;
        let releasedOnBackdrop = false;

        const onPointerDown = (event) => {
            pressedOnBackdrop = event.target === element;
        };

        const onPointerUp = (event) => {
            releasedOnBackdrop = event.target === element;
        };

        const onClick = (event) => {
            const backdropPress = pressedOnBackdrop && releasedOnBackdrop;

            pressedOnBackdrop = false;
            releasedOnBackdrop = false;

            if (backdropPress && event.target === element) {
                element.close();
            }
        };

        element.addEventListener("close", onClose);
        element.addEventListener("pointerdown", onPointerDown);
        element.addEventListener("pointerup", onPointerUp);
        element.addEventListener("click", onClick);
        listeners.set(element, { onClose, onPointerDown, onPointerUp, onClick });
    }

    element.showModal();
}

export function close(element) {
    if (element && element.open) {
        element.close();
    }
}
