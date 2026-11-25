// The only JavaScript in the app: after each render, turn ```mermaid code blocks of an answer into diagrams and keep the log scrolled down.
window.fpvChat = (() => {
    let mermaidReady = false;

    function init() {
        if (mermaidReady) return true;
        if (!window.mermaid) return false;
        const dark = window.matchMedia("(prefers-color-scheme: dark)").matches;
        // securityLevel "strict" (the default) keeps diagram text from running HTML or script.
        window.mermaid.initialize({ startOnLoad: false, securityLevel: "strict", theme: dark ? "dark" : "default" });
        mermaidReady = true;
        return true;
    }

    async function renderDiagrams() {
        if (!init()) return;
        const nodes = [];
        document.querySelectorAll("pre > code.language-mermaid").forEach(code => {
            const holder = document.createElement("div");
            holder.className = "mermaid";
            holder.textContent = code.textContent; // text, never HTML
            code.parentElement.replaceWith(holder);
            nodes.push(holder);
        });
        if (nodes.length === 0) return;
        try {
            await window.mermaid.run({ nodes });
        } catch (e) {
            console.warn("mermaid render failed", e); // the diagram source stays visible as text
        }
    }

    return {
        afterRender: async () => {
            await renderDiagrams();
            window.scrollTo(0, document.body.scrollHeight);
        },
    };
})();
