(() => {
  const root = document.documentElement;
  const themeButtons = [...document.querySelectorAll("[data-theme-choice]")];
  const validThemes = new Set(["system", "light", "dark"]);

  const setTheme = (theme, persist) => {
    if (!validThemes.has(theme)) return;
    root.dataset.theme = theme;
    for (const button of themeButtons) {
      button.setAttribute("aria-pressed", String(button.dataset.themeChoice === theme));
    }
    if (persist) {
      try {
        localStorage.setItem("swarm-theme", theme);
      } catch {
        console.warn("Theme selection will not persist because local storage is unavailable.");
      }
    }
  };

  let savedTheme = "system";
  try {
    const stored = localStorage.getItem("swarm-theme");
    if (stored && validThemes.has(stored)) savedTheme = stored;
  } catch {
    console.warn("Local storage is unavailable. Using the system appearance.");
  }
  setTheme(savedTheme, false);
  themeButtons.forEach((button) => {
    button.addEventListener("click", () => setTheme(button.dataset.themeChoice, true));
  });

  const menuToggle = document.querySelector(".menu-toggle");
  const navigation = document.querySelector("#primary-nav");
  const closeMenu = () => {
    menuToggle?.setAttribute("aria-expanded", "false");
    navigation?.classList.remove("is-open");
  };
  menuToggle?.addEventListener("click", () => {
    const opening = menuToggle.getAttribute("aria-expanded") !== "true";
    menuToggle.setAttribute("aria-expanded", String(opening));
    navigation?.classList.toggle("is-open", opening);
  });
  navigation?.querySelectorAll("a").forEach((link) => link.addEventListener("click", closeMenu));
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape") closeMenu();
  });

  const navLinks = [...document.querySelectorAll(".primary-nav a")];
  const navSections = navLinks
    .map((link) => document.querySelector(link.getAttribute("href")))
    .filter(Boolean);
  if ("IntersectionObserver" in window) {
    const observer = new IntersectionObserver((entries) => {
      const visible = entries.filter((entry) => entry.isIntersecting)
        .sort((a, b) => b.intersectionRatio - a.intersectionRatio)[0];
      if (!visible) return;
      navLinks.forEach((link) => {
        if (link.getAttribute("href") === "#" + visible.target.id) {
          link.setAttribute("aria-current", "location");
        } else {
          link.removeAttribute("aria-current");
        }
      });
    }, { rootMargin: "-18% 0px -65% 0px", threshold: [0, .15, .4] });
    navSections.forEach((section) => observer.observe(section));
  }

  const announceCopy = (button, message, state = "success") => {
    const container = button.closest(".copy-line, .install-snippet, .code-title, .sample-command");
    const feedback = container?.querySelector(".copy-feedback");
    if (!feedback) return;
    feedback.textContent = message;
    feedback.dataset.state = state;
    window.setTimeout(() => {
      feedback.textContent = "";
      delete feedback.dataset.state;
    }, 2200);
  };
  const copyText = async (text) => {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return;
    }
    const temporary = document.createElement("textarea");
    temporary.value = text;
    temporary.setAttribute("readonly", "");
    temporary.style.position = "fixed";
    temporary.style.opacity = "0";
    document.body.append(temporary);
    temporary.select();
    const copied = document.execCommand("copy");
    temporary.remove();
    if (!copied) throw new Error("The browser could not copy the text.");
  };
  document.querySelectorAll(".copy-button").forEach((button) => {
    button.addEventListener("click", async () => {
      const target = button.dataset.copyTarget
        ? document.getElementById(button.dataset.copyTarget)
        : null;
      const text = button.dataset.copy ?? target?.textContent?.trim();
      if (!text) {
        announceCopy(button, "Nothing to copy", "error");
        return;
      }
      try {
        await copyText(text);
        announceCopy(button, "Copied");
      } catch (error) {
        console.error("Copy failed.", error);
        announceCopy(button, "Copy failed", "error");
      }
    });
  });

  const descriptions = {
    presentation: {
      src: "assets/studio/swarm-studio-presentation.png",
      alt: "Swarm Studio Presentation Mode, with agents around the Blackboard and their live messages",
      caption: "Presentation Mode · scripted offline simulation on the actual Swarm runtime.",
      description: "Bee agents surround a large Live Blackboard. Follow active agents, animated message routes, tasks and public events in a view designed for demos."
    },
    developer: {
      src: "assets/studio/swarm-studio-developer.png",
      alt: "Swarm Studio Developer Mode, with the agent graph, Blackboard messages, owned tasks, inspector, timeline and telemetry",
      caption: "Developer Mode · public runtime events, task owners, inspector, timeline and telemetry.",
      description: "Inspect the agent graph, Blackboard messages, task ownership, an agent or message inspector, execution activity and run telemetry."
    }
  };
  const screenshot = document.querySelector("#studio-screenshot");
  const studioDescription = document.querySelector("#studio-description");
  const studioCaption = document.querySelector("#studio-caption");
  document.querySelectorAll("[data-studio-mode]").forEach((button) => {
    button.addEventListener("click", () => {
      const mode = descriptions[button.dataset.studioMode];
      if (!mode || !screenshot) return;
      screenshot.src = mode.src;
      screenshot.alt = mode.alt;
      document.querySelector("[data-image-viewer]")?.setAttribute("aria-label", "Enlarge Swarm Studio " + (button.dataset.studioMode === "developer" ? "Developer" : "Presentation") + " Mode screenshot");
      studioDescription.textContent = mode.description;
      studioCaption.textContent = mode.caption;
      document.querySelectorAll("[data-studio-mode]").forEach((choice) =>
        choice.setAttribute("aria-pressed", String(choice === button)));
    });
  });

  const dialog = document.querySelector("#image-dialog");
  const dialogImage = document.querySelector("#dialog-image");
  const dialogCaption = document.querySelector("#dialog-caption");
  let lastViewer = null;
  document.querySelectorAll("[data-image-viewer]").forEach((button) => {
    button.addEventListener("click", () => {
      if (!dialog || !dialogImage || !screenshot) return;
      lastViewer = button;
      dialogImage.src = screenshot.currentSrc || screenshot.src;
      dialogImage.alt = screenshot.alt;
      dialogCaption.textContent = studioCaption.textContent;
      dialog.showModal();
      dialog.querySelector(".dialog-close")?.focus();
    });
  });
  dialog?.addEventListener("click", (event) => {
    if (event.target === dialog) dialog.close();
  });
  dialog?.addEventListener("close", () => lastViewer?.focus());

  const gifButton = document.querySelector("#load-studio-gif");
  const gif = document.querySelector("#studio-gif");
  gifButton?.addEventListener("click", () => {
    if (!gif || !gifButton) return;
    gif.src = "assets/studio/swarm-studio.gif";
    gif.hidden = false;
    gifButton.hidden = true;
  });

  const year = document.querySelector("#copyright-year");
  if (year) year.textContent = String(new Date().getFullYear());
})();
