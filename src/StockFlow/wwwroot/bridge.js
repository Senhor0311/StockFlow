(() => {
    const desk = document.querySelector("#desk");
    const login = desk.dataset.login;
    const light = document.querySelector("#network");
    const channel = new BroadcastChannel("stockflow-login");
    let clearing = false;
    function clear() {
        clearing = true;
        desk.hidden = true;
        document.querySelector(".session")?.remove();
        location.replace("/SignIn");
    }
    function status(online) {
        light.textContent = online ? "Connected" : "Disconnected · saves unconfirmed";
        light.classList.toggle("offline", !online);
    }
    channel.onmessage = e => { if (e.data !== login) clear(); };
    channel.postMessage(login);
    document.querySelector(".session").addEventListener("submit", () => {
        clearing = true;
        desk.hidden = true;

    });
    addEventListener("pagehide", () => { desk.hidden = true; });
    addEventListener("pageshow", e => { if (e.persisted) location.reload(); });
    async function call(expected, path, body) {
        if (expected !== login || clearing) return [401, ""];
        if (!navigator.onLine) { status(false); return [0, ""]; }
        try {
            const response = await fetch("/api/stock" + path, {
                credentials: "same-origin", mode: "same-origin", cache: "no-store", redirect: "error",
                signal: AbortSignal.timeout(22000),
                method: body == null ? "GET" : "POST",
                headers: { "X-Stock-CSRF": desk.dataset.csrf, "X-Stock-Login": login, "Content-Type": "application/json" },
                body
            });
            if (response.status === 401) { clear(); return [401, ""]; }
            const text = await response.text();
            if (clearing) return [401, ""];
            status(true);
            return [response.status, text];
        } catch {
            status(false);
            return [0, ""];
        }
    }
    window.stockFlow = async (...args) => {
        const response = await call(...args);
        return new Blob([JSON.stringify(response)], {type:"application/json"});
    };
    const check = async () => {
        const [code, text] = await call(login, "/session", null);
        if (code === 200 && JSON.parse(text).login !== login) clear();
    };
    addEventListener("offline", () => status(false));
    addEventListener("online", check);
    addEventListener("focus", check);
    setInterval(check, 8000);
    new MutationObserver(() => {
        if (document.querySelector(".components-reconnect-hide")) check();
        else status(false);
    }).observe(document.querySelector("#components-reconnect-modal"), { attributes: true, attributeFilter: ["class"] });
})();
