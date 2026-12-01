// Leaflet is vendored under wwwroot/lib/leaflet/. The stylesheet is injected here rather than linked
// in App.razor: DesignTokenTests pins the shell to two stylesheet links, and Leaflet's CSS resolves its
// images by relative url().

const stylesheetId = "dt-leaflet-stylesheet";
const stylesheetHref = "/lib/leaflet/leaflet.css";
const libraryHref = "/lib/leaflet/leaflet-src.esm.js";
const imagePath = "/lib/leaflet/images/";

const tileUrl = "https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png";
// The attribution wording is required by OpenStreetMap's terms.
const tileAttribution =
    '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors';
const maxZoom = 19;

let leaflet = null;

function ensureStylesheet() {
    if (document.getElementById(stylesheetId)) {
        return;
    }

    const link = document.createElement("link");
    link.id = stylesheetId;
    link.rel = "stylesheet";
    link.href = stylesheetHref;
    document.head.appendChild(link);
}

async function library() {
    if (leaflet === null) {
        ensureStylesheet();
        leaflet = await import(libraryHref);

        // Leaflet derives the image path from its script URL, which is wrong when imported as a module.
        leaflet.Icon.Default.imagePath = imagePath;
    }

    return leaflet;
}

export async function create(containerId, dotNetRef, latitude, longitude, zoom, picker) {
    const L = await library();
    const container = document.getElementById(containerId);

    if (!container) {
        return null;
    }

    const map = L.map(container).setView([latitude, longitude], zoom);

    L.tileLayer(tileUrl, { attribution: tileAttribution, maxZoom }).addTo(map);

    const marker = L.marker([latitude, longitude]).addTo(map);
    const handle = { map, marker };

    // Leaflet measures the container once. Pickers are created inside a display:none dialog, so
    // re-measure whenever the element is resized (dialog open, responsive reflow, window resize).
    if (typeof ResizeObserver === "function") {
        handle.resizeObserver = new ResizeObserver(() => {
            // A closed dialog measures zero; re-measuring then would cache the wrong size.
            if (container.clientWidth === 0 || container.clientHeight === 0) {
                return;
            }

            map.invalidateSize();
        });

        handle.resizeObserver.observe(container);
    }

    if (picker) {
        handle.onClick = (event) => {
            // Leaflet keeps counting longitude past the antimeridian (190 rather than -170), which
            // MapLocation rejects. wrap() fixes longitude; latitude is clamped because wrap() ignores it.
            const point = event.latlng.wrap();
            const latitude = Math.min(90, Math.max(-90, point.lat));

            marker.setLatLng([latitude, point.lng]);
            dotNetRef.invokeMethodAsync("OnPickedAsync", latitude, point.lng);
        };

        map.on("click", handle.onClick);
    }

    return handle;
}

export function setView(handle, latitude, longitude) {
    if (!handle) {
        return;
    }

    handle.map.setView([latitude, longitude]);
    handle.marker.setLatLng([latitude, longitude]);
}

export function destroy(handle) {
    if (!handle) {
        return;
    }

    if (handle.onClick) {
        handle.map.off("click", handle.onClick);
    }

    // A ResizeObserver holds its target, keeping a torn-down map alive until disconnected.
    if (handle.resizeObserver) {
        handle.resizeObserver.disconnect();
    }

    handle.map.remove();
}
