// Every failure (no API, refused prompt, timeout) resolves null: the panel has one answer for all of them.

export function currentPosition() {
    if (!navigator.geolocation) {
        return Promise.resolve(null);
    }

    return new Promise((resolve) => {
        navigator.geolocation.getCurrentPosition(
            (position) => resolve([position.coords.latitude, position.coords.longitude]),

            // Resolved, not rejected, so .NET does not have to catch a JSException to get the same null.
            () => resolve(null),
            {
                // A doorstep fix: high accuracy costs seconds standing still.
                enableHighAccuracy: false,
                timeout: 10000,

                // A fix from the last 30 seconds is the same doorstep.
                maximumAge: 30000,
            });
    });
}
