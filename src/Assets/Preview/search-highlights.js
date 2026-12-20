(() => {
    const resultsName = "markdown-reader-search-results";
    const selectionName = "markdown-reader-search-selection";
    const styleId = "markdown-reader-search-styles";

    function clear() {
        if (!globalThis.CSS?.highlights) {
            return;
        }

        CSS.highlights.delete(resultsName);
        CSS.highlights.delete(selectionName);
    }

    function ensureStyles() {
        if (document.getElementById(styleId)) {
            return;
        }

        const style = document.createElement("style");
        style.id = styleId;
        style.textContent = `
            ::highlight(${resultsName}) {
                background-color: #fff59d;
                color: inherit;
            }

            ::highlight(${selectionName}) {
                background-color: #ffbf47;
                color: inherit;
                text-decoration: underline 2px #9a5b00;
            }

            @media (prefers-color-scheme: dark) {
                ::highlight(${resultsName}),
                ::highlight(${selectionName}) {
                    color: #1b1b1f;
                }
            }
        `;
        (document.head ?? document.documentElement).append(style);
    }

    function isSearchableText(node) {
        const parent = node.parentElement;
        return Boolean(node.nodeValue)
            && parent !== null
            && parent.closest("script, style, noscript, textarea, select, option") === null;
    }

    function findRanges(query) {
        const root = document.body ?? document.documentElement;
        if (!root) {
            return [];
        }

        const normalizedQuery = query.toLocaleLowerCase();
        const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
        const ranges = [];
        let node;

        while ((node = walker.nextNode())) {
            if (!isSearchableText(node)) {
                continue;
            }

            const text = node.nodeValue;
            const normalizedText = text.toLocaleLowerCase();
            let startIndex = 0;

            while (startIndex <= text.length - query.length) {
                const matchIndex = normalizedText.indexOf(normalizedQuery, startIndex);
                if (matchIndex < 0) {
                    break;
                }

                const range = document.createRange();
                range.setStart(node, matchIndex);
                range.setEnd(node, matchIndex + query.length);
                ranges.push(range);
                startIndex = matchIndex + query.length;
            }
        }

        return ranges;
    }

    function scrollRangeIntoView(range) {
        const startElement = range.startContainer.parentElement;
        let ancestor = startElement?.parentElement;

        while (ancestor && ancestor !== document.body && ancestor !== document.documentElement) {
            const style = getComputedStyle(ancestor);
            if (/auto|scroll|overlay/.test(style.overflowY)
                && ancestor.scrollHeight > ancestor.clientHeight) {
                const rangeBounds = range.getBoundingClientRect();
                const ancestorBounds = ancestor.getBoundingClientRect();
                ancestor.scrollTop += rangeBounds.top
                    - ancestorBounds.top
                    - (ancestor.clientHeight - rangeBounds.height) / 2;
            }

            ancestor = ancestor.parentElement;
        }

        const bounds = range.getBoundingClientRect();
        globalThis.scrollBy({
            top: bounds.top - (globalThis.innerHeight - bounds.height) / 2,
            behavior: "auto"
        });
    }

    function highlight(query, selectedIndex = -1, scrollSelected = true) {
        clear();

        if (typeof query !== "string" || query.length === 0 || !globalThis.CSS?.highlights) {
            return 0;
        }

        ensureStyles();
        const ranges = findRanges(query);
        const results = new Highlight();
        for (const range of ranges) {
            results.add(range);
        }

        CSS.highlights.set(resultsName, results);

        if (Number.isInteger(selectedIndex) && selectedIndex >= 0 && ranges.length > 0) {
            const selectedRange = ranges[Math.min(selectedIndex, ranges.length - 1)];
            const selection = new Highlight();
            selection.add(selectedRange);
            CSS.highlights.set(selectionName, selection);
            if (scrollSelected) requestAnimationFrame(() => scrollRangeIntoView(selectedRange));
        }

        return ranges.length;
    }

    globalThis.markdownReaderSearch = Object.freeze({ clear, highlight });
})();
