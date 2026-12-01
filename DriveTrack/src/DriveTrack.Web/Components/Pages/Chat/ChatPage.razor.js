// SignalR is vendored as a UMD bundle that sets window.signalR, so it is injected as a classic script on first use.

const libraryHref = "/lib/signalr/signalr.js";
const hubUrl = "/hubs/chat";

let loading = null;

function library() {
    if (window.signalR) {
        return Promise.resolve(window.signalR);
    }

    // Remembered, so two components mounting in the same instant inject one script rather than two.
    if (loading === null) {
        loading = new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.src = libraryHref;

            // A loaded script with no global is a failure; resolving undefined would surface the error far from its cause.
            script.onload = () => {
                if (window.signalR) {
                    resolve(window.signalR);
                    return;
                }

                loading = null;
                reject(new Error("The SignalR client loaded but defined no global."));
            };

            // Forgotten before rejecting so the next caller retries; a cached rejection would leave chat dead for the page's life.
            script.onerror = () => {
                loading = null;
                reject(new Error("The SignalR client could not be loaded."));
            };

            document.head.appendChild(script);
        });
    }

    return loading;
}

export async function connect(dotNetRef) {
    const signalR = await library();

    const connection = new signalR.HubConnectionBuilder()
        // Relative and same-origin, so the existing session cookie authenticates the hub.
        .withUrl(hubUrl)
        .withAutomaticReconnect()
        .build();

    // Carries the stored row, so the sender's own line appears only once it is in the database.
    connection.on("ReceiveMessage", (driverId, message) =>
        dotNetRef.invokeMethodAsync("ReceiveMessageAsync", driverId, message));

    // Group membership is keyed on connection id and a reconnect gets a new one, so the handle remembers what to rejoin.
    // `closing` marks a stop this screen requested, so it is not reported as an outage.
    const handle = { connection, joined: null, closing: false };

    // withAutomaticReconnect retries silently, so the screen is told. The second argument is whether a retry is still expected.
    connection.onreconnecting(() =>
        dotNetRef.invokeMethodAsync("ConnectionChangedAsync", false, true));

    connection.onclose(() => {
        // Ignore a stop the component asked for: it would invoke a disposing DotNetObjectReference on every navigation.
        if (handle.closing) {
            return;
        }

        dotNetRef.invokeMethodAsync("ConnectionChangedAsync", false, false);
    });

    connection.onreconnected(async () => {
        // Before the rejoin, and its failure must not skip the rejoin: without it no broadcast would arrive again.
        try {
            await dotNetRef.invokeMethodAsync("ConnectionChangedAsync", true, true);
        } catch {
            // Cosmetic; the rejoin below still has to happen.
        }

        if (handle.joined === null) {
            return;
        }

        // Replay the rejoin's history through the broadcast callback (which dedupes by id) to fill the outage gap.
        const thread = await connection.invoke("JoinThread", handle.joined);

        for (const message of thread.messages) {
            await dotNetRef.invokeMethodAsync("ReceiveMessageAsync", thread.driverId, message);
        }
    });

    await connection.start();

    return handle;
}

export async function joinThread(handle, driverId) {
    const thread = await handle.connection.invoke("JoinThread", driverId);

    // Remembered only after the server accepts, so a refused thread is never rejoined after a reconnect.
    handle.joined = driverId;

    return thread;
}

export function leaveThread(handle, driverId) {
    if (handle.joined === driverId) {
        handle.joined = null;
    }

    return handle.connection.invoke("LeaveThread", driverId);
}

export function listThreads(handle) {
    return handle.connection.invoke("ListThreads");
}

// Nothing is rendered here: the server broadcasts the stored row back.
export function send(handle, driverId, text) {
    return handle.connection.invoke("Send", driverId, text);
}

// Asked before appending: a reader scrolled up into history should not be pulled to the bottom.
export function isAtBottom(elementId) {
    const list = document.getElementById(elementId);

    if (!list) {
        // No list yet counts as at the bottom, so the first load scrolls.
        return true;
    }

    // A small tolerance: fractional pixels and zoom leave the figure a hair short.
    return list.scrollHeight - list.scrollTop - list.clientHeight <= 4;
}

export function scrollToNewest(elementId) {
    const list = document.getElementById(elementId);

    if (list) {
        list.scrollTop = list.scrollHeight;
    }
}

export async function disconnect(handle) {
    if (handle && handle.connection) {
        // Set before stop(): onclose can fire before stop() returns.
        handle.closing = true;

        await handle.connection.stop();
    }
}
