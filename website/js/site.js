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
      src: "assets/studio/distributed-presentation.webp",
      alt: "Four agents around the Blackboard as the Coordinator opens a task",
      caption: "Presentation · real Foundry run, deployment masked.",
      description: "Watch the in-process Coordinator open a task. The three remote agents use the same Blackboard to claim work, share findings and review drafts."
    },
    developer: {
      src: "assets/studio/distributed-developer.webp",
      alt: "Reviewer Inspector showing remote execution, service and provider beside the live timeline",
      caption: "Developer · real Foundry run, deployment and trace ID masked.",
      description: "Select an agent to see where it runs, its service and its configured model alias. An in-process agent can still call a cloud model. A deployment name is not a model revision."
    },
    observer: {
      src: "assets/studio/distributed-observer.webp",
      alt: "Independent read-only observer following the Coordinator in the same run",
      caption: "Observer · same real execution, identifiers and deployment masked.",
      description: "A separate viewer follows authorized state over HTTPS and Server-Sent Events. Text is withheld by default and was approved for this example. Disconnecting the viewer leaves the run alone."
    },
    multi: {
      src: "assets/studio/distributed-multi-swarm.webp",
      alt: "Application and run selectors above ten synthetic agents in the offline demonstration",
      caption: "Multi-Swarm · deterministic offline demonstration. Synthetic metrics, no inference.",
      description: "Choose a configured producer, then select a retained run. Each producer keeps up to four projections in memory. Switching replaces the roster, metadata and trace. A stale warning marks interrupted updates."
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
      document.querySelector("[data-image-viewer]")?.setAttribute("aria-label", `Enlarge Swarm Studio ${button.textContent} screenshot`);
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
