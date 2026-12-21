export function labelInput(container) {
    const label = () => {
        const input = container.querySelector("textarea");
        if (input instanceof HTMLTextAreaElement) {
            input.setAttribute("aria-label", "Instructions");
        }
    };
    const observer = new MutationObserver(label);
    observer.observe(container, { childList: true, subtree: true });
    label();
    return observer;
}
