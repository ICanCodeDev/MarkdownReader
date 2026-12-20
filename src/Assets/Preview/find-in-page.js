// Find in file for the preview: searches the page as shown, not the Markdown source.
// The pattern matches DocumentFind.BuildPattern in the app, so view and edit modes agree on a match.
(() => {
    const resultsName = "markdown-reader-find-results";
    const currentName = "markdown-reader-find-current";
    const styleId = "markdown-reader-find-styles";
    const wordCharacter = "[\\p{L}\\p{N}_]";

    function clear() {
        if (!globalThis.CSS?.highlights) {
            return;
        }

        CSS.highlights.delete(resultsName);
        CSS.highlights.delete(currentName);
    }

    function ensureStyles() {
        if (document.getElementById(styleId)) {
            return;
        }

        const style = document.createElement("style");
        style.id = styleId;
        style.textContent = `
            ::highlight(${resultsName}) {
                background-color: #fde68a;
                color: #1b1b1f;
            }

            ::highlight(${currentName}) {
                background-color: #ff9632;
                color: #1b1b1f;
            }
        `;
        (document.head ?? document.documentElement).append(style);
    }

    function escapeRegExp(text) {
        // Only syntax characters: the "u" flag rejects escapes such as "\-".
        return text.replace(/[.*+?^${}()|[\]\\\/]/g, "\\$&");
    }

    function buildPattern(query, matchCase, wholeWord) {
        let source = escapeRegExp(query);
        if (wholeWord) {
            source = `(?<!${wordCharacter})${source}(?!${wordCharacter})`;
        }

        return new RegExp(source, matchCase ? "gu" : "giu");
    }

    function isSearchableText(node) {
        const parent = node.parentElement;
        return Boolean(node.nodeValue)
            && parent !== null
            && parent.closest("script, style, noscript, template, textarea, select, option") === null
            && (parent.checkVisibility?.() ?? true);
    }

    const blockDisplays = /^(block|flex|grid|table|table-row|table-cell|list-item|flow-root)/;

    function blockOf(node, cache) {
        let element = node.parentElement;
        while (element && element !== document.body) {
            let isBlock = cache.get(element);
            if (isBlock === undefined) {
                isBlock = blockDisplays.test(getComputedStyle(element).display) || element.tagName === "BR";
                cache.set(element, isBlock);
            }

            if (isBlock) {
                return element;
            }

            element = element.parentElement;
        }

        return document.body;
    }

    // All visible text as one string, so a match can cross inline markup such as "a **bold** word".
    // A line break separates blocks, so a match never joins two paragraphs.
    function collectText() {
        const root = document.body ?? document.documentElement;
        const segments = [];
        if (!root) {
            return { text: "", segments };
        }

        const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
        const blockCache = new Map();
        let text = "";
        let previousBlock = null;
        let node;
        while ((node = walker.nextNode())) {
            if (!isSearchableText(node)) {
                continue;
            }

            const block = blockOf(node, blockCache);
            if (previousBlock !== null && block !== previousBlock) {
                text += "\n";
            }

            previousBlock = block;
            segments.push({ node, start: text.length });
            text += node.nodeValue;
        }

        return { text, segments };
    }

    function locate(segments, offset, isEnd) {
        let low = 0;
        let high = segments.length - 1;
        while (low < high) {
            const middle = (low + high + 1) >> 1;
            if (segments[middle].start < offset || (!isEnd && segments[middle].start === offset)) {
                low = middle;
            } else {
                high = middle - 1;
            }
        }

        const segment = segments[low];
        return { node: segment.node, offset: Math.min(offset - segment.start, segment.node.nodeValue.length) };
    }

    function findRanges(query, matchCase, wholeWord) {
        const { text, segments } = collectText();
        if (segments.length === 0) {
            return [];
        }

        const ranges = [];
        for (const match of text.matchAll(buildPattern(query, matchCase, wholeWord))) {
            if (match[0].length === 0) {
                continue;
            }

            const start = locate(segments, match.index, false);
            const end = locate(segments, match.index + match[0].length, true);
            const range = document.createRange();
            range.setStart(start.node, start.offset);
            range.setEnd(end.node, end.offset);
            ranges.push(range);
        }

        return ranges;
    }

    function scrollRangeIntoView(range) {
        let ancestor = range.startContainer.parentElement?.parentElement;
        while (ancestor && ancestor !== document.body && ancestor !== document.documentElement) {
            const style = getComputedStyle(ancestor);
            if (/auto|scroll|overlay/.test(style.overflowY + style.overflowX)
                && (ancestor.scrollHeight > ancestor.clientHeight || ancestor.scrollWidth > ancestor.clientWidth)) {
                const rangeBounds = range.getBoundingClientRect();
                const ancestorBounds = ancestor.getBoundingClientRect();
                ancestor.scrollTop += rangeBounds.top - ancestorBounds.top - (ancestor.clientHeight - rangeBounds.height) / 2;
                ancestor.scrollLeft += rangeBounds.left - ancestorBounds.left - (ancestor.clientWidth - rangeBounds.width) / 2;
            }

            ancestor = ancestor.parentElement;
        }

        const bounds = range.getBoundingClientRect();
        if (bounds.top >= 0 && bounds.bottom <= globalThis.innerHeight) {
            return;
        }

        globalThis.scrollBy({ top: bounds.top - (globalThis.innerHeight - bounds.height) / 2, behavior: "auto" });
    }

    // index -1 picks the first match at or below the top of the window, so the page does not jump back to the start.
    function find(query, matchCase = false, wholeWord = false, index = -1, scroll = true) {
        clear();
        if (typeof query !== "string" || query.length === 0 || !globalThis.CSS?.highlights) {
            return { count: 0, index: -1 };
        }

        ensureStyles();
        const ranges = findRanges(query, matchCase, wholeWord);
        if (ranges.length === 0) {
            return { count: 0, index: -1 };
        }

        if (!Number.isInteger(index) || index < 0) {
            index = ranges.findIndex(range => range.getBoundingClientRect().bottom >= 0);
            if (index < 0) index = 0;
        }

        index = ((index % ranges.length) + ranges.length) % ranges.length;
        const results = new Highlight(...ranges);
        results.priority = 1;
        const current = new Highlight(ranges[index]);
        current.priority = 2;
        CSS.highlights.set(resultsName, results);
        CSS.highlights.set(currentName, current);
        if (scroll) {
            scrollRangeIntoView(ranges[index]);
        }

        return { count: ranges.length, index };
    }

    function selectedText() {
        return globalThis.getSelection?.()?.toString() ?? "";
    }

    globalThis.markdownReaderFind = Object.freeze({ clear, find, selectedText });
})();
