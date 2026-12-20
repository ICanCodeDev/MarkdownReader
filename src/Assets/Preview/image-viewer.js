// Opens links to local images in an overlay on top of the document.
// MarkdownRenderer marks those links with data-image-src, the address the app serves the image from.
(() => {
    const styleId = "markdown-reader-image-viewer-styles";
    const openClass = "image-viewer-open";

    function ensureStyles() {
        if (document.getElementById(styleId)) {
            return;
        }

        const style = document.createElement("style");
        style.id = styleId;
        style.textContent = `
            /* Keep the document still while the viewer is open. */
            html.${openClass} { overflow: hidden; }

            .image-viewer {
                box-sizing: border-box;
                width: 100%;
                height: 100%;
                max-width: none;
                max-height: none;
                margin: 0;
                padding: 0;
                border: 0;
                background: transparent;
                color: #ffffff;
                color-scheme: dark;
                outline: none;
            }

            .image-viewer[open] { display: flex; flex-direction: column; }
            .image-viewer::backdrop { background: rgba(0, 0, 0, 0.82); }

            .image-viewer-bar {
                display: flex;
                flex: none;
                align-items: center;
                gap: 8px;
                padding: 8px 12px 8px 18px;
                background: #1e1e1e;
                font-size: 13.5px;
            }

            .image-viewer-caption {
                flex: 1;
                min-width: 0;
                overflow: hidden;
                text-overflow: ellipsis;
                white-space: nowrap;
            }

            .image-viewer-bar button {
                flex: none;
                padding: 5px 12px;
                border: 1px solid rgba(255, 255, 255, 0.25);
                border-radius: 5px;
                background: rgba(255, 255, 255, 0.08);
                color: inherit;
                font: inherit;
            }

            .image-viewer-bar button:hover { background: rgba(255, 255, 255, 0.2); }
            .image-viewer-bar button:focus-visible { outline: 2px solid #60cdff; outline-offset: 1px; }
            .image-viewer-bar button[hidden] { display: none; }

            .image-viewer-stage {
                display: flex;
                flex: 1;
                min-height: 0;
                padding: 20px;
                overflow: auto;
            }

            /* Auto margins center the image without cutting off its top left corner when it overflows. */
            .image-viewer-stage img {
                flex: none;
                max-width: 100%;
                max-height: 100%;
                margin: auto;
                border-radius: 0;
            }

            .image-viewer.can-zoom img { cursor: zoom-in; }
            .image-viewer.actual-size img { max-width: none; max-height: none; cursor: zoom-out; }
            .image-viewer-error { margin: auto; }
        `;
        document.head.append(style);
    }

    function createElement(tag, className, text = "") {
        const element = document.createElement(tag);
        element.className = className;
        element.textContent = text;
        return element;
    }

    function fileName(source) {
        const path = new URL(source).searchParams.get("path") ?? "";
        return path.split(/[\\/]/).pop();
    }

    function open(anchor) {
        ensureStyles();

        const name = fileName(anchor.dataset.imageSrc);
        const label = anchor.textContent.trim();
        const caption = label && label !== name ? `${label} — ${name}` : name;

        // A modal dialog closes on Esc, keeps keyboard focus inside, and returns it to the link afterwards.
        const dialog = createElement("dialog", "image-viewer");
        dialog.setAttribute("aria-label", caption);
        const bar = createElement("div", "image-viewer-bar");
        const captionElement = createElement("span", "image-viewer-caption", caption);
        captionElement.title = caption;
        const sizeButton = createElement("button", "image-viewer-size", "Actual size");
        sizeButton.hidden = true;
        const closeButton = createElement("button", "image-viewer-close", "Close");
        closeButton.title = "Close (Esc)";
        closeButton.autofocus = true;
        bar.append(captionElement, sizeButton, closeButton);

        const stage = createElement("div", "image-viewer-stage");
        const image = document.createElement("img");
        image.alt = caption;
        stage.append(image);
        dialog.append(bar, stage);

        const isActualSize = () => dialog.classList.contains("actual-size");

        // Offer actual size only when fitting the window made the image smaller.
        function updateZoom() {
            const canZoom = isActualSize()
                || image.naturalWidth > image.clientWidth + 1
                || image.naturalHeight > image.clientHeight + 1;
            dialog.classList.toggle("can-zoom", canZoom);
            sizeButton.hidden = !canZoom;
        }

        // Keeps the clicked point of the image in view; the button zooms on the center.
        function toggleSize(x = 0.5, y = 0.5) {
            const actual = dialog.classList.toggle("actual-size");
            sizeButton.textContent = actual ? "Fit to window" : "Actual size";
            stage.scrollTo(
                x * image.clientWidth - stage.clientWidth / 2,
                y * image.clientHeight - stage.clientHeight / 2);
            updateZoom();
        }

        image.addEventListener("load", updateZoom);
        image.addEventListener("error", () => {
            image.replaceWith(createElement("p", "image-viewer-error", `The image could not be opened: ${name}`));
        });
        image.addEventListener("click", (event) => {
            if (dialog.classList.contains("can-zoom")) {
                const bounds = image.getBoundingClientRect();
                toggleSize((event.clientX - bounds.left) / bounds.width, (event.clientY - bounds.top) / bounds.height);
            }
        });
        sizeButton.addEventListener("click", () => toggleSize());
        closeButton.addEventListener("click", () => dialog.close());
        stage.addEventListener("click", (event) => {
            if (event.target === stage) {
                dialog.close();
            }
        });

        globalThis.addEventListener("resize", updateZoom);
        dialog.addEventListener("close", () => {
            globalThis.removeEventListener("resize", updateZoom);
            document.documentElement.classList.remove(openClass);
            document.documentElement.style.paddingRight = "";
            dialog.remove();
        });

        document.body.append(dialog);
        // Padding replaces the hidden scrollbar, so the document does not reflow behind the viewer.
        const scrollbarWidth = globalThis.innerWidth - document.documentElement.clientWidth;
        document.documentElement.style.paddingRight = `${scrollbarWidth}px`;
        document.documentElement.classList.add(openClass);
        dialog.showModal();
        image.src = anchor.dataset.imageSrc;
    }

    function handleClick(event) {
        // Left or middle button; the right button opens the context menu.
        if (event.button > 1 || !(event.target instanceof Element)) {
            return;
        }

        const anchor = event.target.closest("a[data-image-src]");
        if (anchor) {
            event.preventDefault();
            open(anchor);
        }
    }

    document.addEventListener("click", handleClick);
    document.addEventListener("auxclick", handleClick);
})();
