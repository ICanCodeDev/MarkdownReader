document.addEventListener("click", (event) => {
    if (!(event.target instanceof Element)) {
        return;
    }

    const anchor = event.target.closest("a[href]");
    const href = anchor?.getAttribute("href");
    if (!href || href.startsWith("#")) {
        return;
    }

    const source = document.querySelector('meta[name="markdown-source"]')?.content;
    if (!source || !globalThis.chrome?.webview) {
        return;
    }

    let target;
    try {
        target = new URL(href, source);
    } catch {
        return;
    }

    const path = target.pathname.toLowerCase();
    if (target.protocol !== "file:"
        || (!path.endsWith(".md") && !path.endsWith(".markdown"))) {
        return;
    }

    event.preventDefault();
    chrome.webview.postMessage({
        type: "open-markdown",
        uri: target.href
    });
});
