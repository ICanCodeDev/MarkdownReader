(async () => {
    const diagrams = Array.from(document.querySelectorAll("pre.mermaid"))
        .map((diagram) => ({
            diagram,
            source: diagram.textContent ?? ""
        }));
    if (diagrams.length === 0) {
        return;
    }

    if (!globalThis.mermaid) {
        for (const { diagram, source } of diagrams) {
            showError(diagram, source, "The Mermaid runtime could not be loaded.");
        }
        return;
    }

    mermaid.initialize({
        startOnLoad: false,
        securityLevel: "strict",
        theme: matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "default"
    });

    for (const { diagram, source } of diagrams) {
        try {
            await mermaid.parse(source);
            await mermaid.run({ nodes: [diagram] });
        } catch (error) {
            const message = error instanceof Error ? error.message : String(error);
            showError(diagram, source, message);
        }
    }

    function showError(diagram, source, message) {
        diagram.className = "mermaid-error";
        diagram.textContent = `Mermaid diagram could not be rendered.\n${message}\n\n${source}`;
    }
})();
