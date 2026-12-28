// Minimal interop for the Swarm dashboard: follow-the-latest scrolling, clipboard copy, fullscreen and keyboard shortcuts.
const threshold = 56;

function setFollowing(element, following) {
    element.dataset.follow = following ? "true" : "false";
    element.closest(".sd-board")?.classList.toggle("sd-board--detached", !following);
}

export function attachBoard(element) {
    if (!element || element.dataset.sdAttached) {
        return;
    }

    element.dataset.sdAttached = "true";
    setFollowing(element, true);
    element.addEventListener("scroll", () => {
        const distance = element.scrollHeight - element.scrollTop - element.clientHeight;
        setFollowing(element, distance < threshold);
    }, { passive: true });
}

export function follow(element) {
    if (element && element.dataset.follow !== "false") {
        element.scrollTop = element.scrollHeight;
    }
}

export function latest(element) {
    if (element) {
        element.scrollTop = element.scrollHeight;
        setFollowing(element, true);
    }
}

export async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        return false;
    }
}

export function showDocument(dialog) {
    if (dialog && !dialog.open) {
        dialog.showModal();
    }
}

let detach = null;

// Fullscreen is requested directly from the key or click handler because browsers require a user gesture.
function toggleFullscreen() {
    if (!document.fullscreenEnabled) {
        return;
    }

    const request = document.fullscreenElement
        ? document.exitFullscreen()
        : document.documentElement.requestFullscreen();
    request.catch(() => { });
}

function isTyping(target) {
    return target instanceof Element
        && (target.isContentEditable || target.closest("input, textarea, select, [contenteditable]") !== null);
}

// F toggles fullscreen and D switches modes. Typing, modified keys and Escape keep their normal behavior.
export function attachShortcuts(dotnet, defaultAvatar) {
    detachShortcuts();
    const fallback = image => {
        if (!image?.matches?.(".sd-studio [data-sd-avatar]")) return;
        const attribute = image instanceof SVGImageElement ? "href" : "src";
        if (image.getAttribute(attribute) !== defaultAvatar) image.setAttribute(attribute, defaultAvatar);
    };
    const onError = event => fallback(event.target);
    // Prerendered avatars may have failed before this module loaded.
    document.querySelectorAll(".sd-studio img[data-sd-avatar]").forEach(image => {
        if (image.complete && !image.naturalWidth) fallback(image);
    });
    const onKey = event => {
        if (event.defaultPrevented || event.repeat || event.ctrlKey || event.altKey || event.metaKey
            || isTyping(event.target) || document.querySelector(".sd-playground__dialog[open]")) {
            return;
        }

        const key = event.key.toLowerCase();
        if ((key === "enter" || key === " ") && event.target instanceof Element
            && event.target.matches(".sd-studio :is(.sd-node, .sd-agent)[role=button]")) {
            event.preventDefault();
            event.target.dispatchEvent(new MouseEvent("click", { bubbles: true }));
        } else if (key === "f") {
            event.preventDefault();
            toggleFullscreen();
        } else if (key === "d") {
            event.preventDefault();
            dotnet.invokeMethodAsync("ToggleMode");
        }
    };
    const onClick = event => {
        if (event.target instanceof Element && event.target.closest("[data-sd-fullscreen]")) {
            toggleFullscreen();
        }
    };
    const onChange = () => document.documentElement.classList.toggle("sd-fullscreen", !!document.fullscreenElement);

    document.addEventListener("error", onError, true);
    document.addEventListener("keydown", onKey);
    document.addEventListener("click", onClick);
    document.addEventListener("fullscreenchange", onChange);
    detach = () => {
        document.removeEventListener("error", onError, true);
        document.removeEventListener("keydown", onKey);
        document.removeEventListener("click", onClick);
        document.removeEventListener("fullscreenchange", onChange);
    };
}

export function detachShortcuts() {
    detach?.();
    detach = null;
}

// The theme choice is a browser preference. The html attribute lets a host head script apply it before Blazor renders.
const themeKey = "elbruno.maf.swarm.dashboard.theme";
const themes = ["light", "dark", "system"];

export function loadTheme() {
    try {
        const theme = localStorage.getItem(themeKey);
        return themes.includes(theme) ? theme : null;
    } catch {
        return null;
    }
}

export function saveTheme(theme) {
    if (!themes.includes(theme)) {
        return;
    }

    document.documentElement.dataset.sdTheme = theme;
    try {
        localStorage.setItem(themeKey, theme);
    } catch {
    }
}