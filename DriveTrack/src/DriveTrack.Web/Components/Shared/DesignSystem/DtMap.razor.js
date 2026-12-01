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

// A route draws its two ends as lettered pins rather than two identical default markers. The
// pin's look lives in DtMap.razor.css under ::deep, as Leaflet's DOM carries no scope attribute.
const pinSize = 28;

function pin(L, letter, modifier) {
    return L.divIcon({
        className: "dt-route-pin" + (modifier ? " " + modifier : ""),
        html: letter,
        iconSize: [pinSize, pinSize],
        iconAnchor: [pinSize / 2, pinSize / 2],
    });
}

// Padding in pixels so neither pin sits on the map's edge.
const routePadding = [40, 40];

function fitRoute(handle) {
    handle.map.fitBounds(
        [handle.marker.getLatLng(), handle.second.getLatLng()],
        { padding: routePadding, maxZoom: 16 });
}

// `second` is { latitude, longitude } or null; null keeps the single-marker map every picker uses.
export async function create(containerId, dotNetRef, latitude, longitude, zoom, picker, second = null) {
    const L = await library();
    const container = document.getElementById(containerId);

    if (!container) {
        return null;
    }

    const map = L.map(container).setView([latitude, longitude], zoom);

    L.tileLayer(tileUrl, { attribution: tileAttribution, maxZoom }).addTo(map);

    const marker = second
        ? L.marker([latitude, longitude], { icon: pin(L, "A", null), keyboard: false }).addTo(map)
        : L.marker([latitude, longitude]).addTo(map);
    const handle = { map, marker };

    if (second) {
        handle.second = L.marker(
            [second.latitude, second.longitude],
            { icon: pin(L, "B", "dt-route-pin--b"), keyboard: false }).addTo(map);

        fitRoute(handle);
    }

    // Leaflet measures the container once. Pickers are created inside a display:none dialog, so
    // re-measure whenever the element is resized (dialog open, responsive reflow, window resize).
    if (typeof ResizeObserver === "function") {
        handle.resizeObserver = new ResizeObserver(() => {
            // A closed dialog measures zero; re-measuring then would cache the wrong size.
            if (container.clientWidth === 0 || container.clientHeight === 0) {
                return;
            }

            map.invalidateSize();

            // Fitted against the real size: a fit made while the element measured differently is off.
            if (handle.second) {
                fitRoute(handle);
            }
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

export function setView(handle, latitude, longitude, second = null) {
    if (!handle) {
        return;
    }

    handle.marker.setLatLng([latitude, longitude]);

    if (handle.second && second) {
        handle.second.setLatLng([second.latitude, second.longitude]);
        fitRoute(handle);

        return;
    }

    handle.map.setView([latitude, longitude]);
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
