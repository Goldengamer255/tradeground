// The only JavaScript in Tradeground: a few browser features C# can't reach on its own.
// Everything else is C# (Blazor), which calls these through JS interop (IJSRuntime).

window.tradeground = {
  // sessionStorage / localStorage. Storage can be blocked (private mode, site settings), so every
  // call is wrapped: the app then simply forgets things on refresh instead of crashing.
  storageGet(kind, key) {
    try {
      return window[kind].getItem(key);
    } catch {
      return null;
    }
  },

  storageSet(kind, key, value) {
    try {
      if (value === null) window[kind].removeItem(key);
      else window[kind].setItem(key, value);
    } catch {
      // Storage blocked: nothing to do.
    }
  },

  // The native <dialog> element: the browser handles focus, Escape and the backdrop.
  showDialog(dialog) {
    if (dialog && !dialog.open) dialog.showModal();
  },

  closeDialog(dialog) {
    dialog?.close();
  },

  isDialogOpen() {
    return !!document.querySelector("dialog[open]");
  },

  prefersReducedMotion() {
    return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  },

  // Keyboard shortcuts for a page. Keys typed into fields or while a dialog is open are ignored.
  listenForKeys(dotNetPage, keys) {
    const handler = (event) => {
      if (event.ctrlKey || event.metaKey || event.altKey) return;
      if (event.target.closest?.("input, textarea, select")) return;
      if (document.querySelector("dialog[open]")) return;
      if (!keys.includes(event.key)) return;
      // Arrow keys on a focused button, link or button group belong to that control (and to scrolling).
      if (event.key.startsWith("Arrow") && event.target.closest?.("button, a, [role=group], summary")) return;
      if (event.key !== "Enter" || !event.target.closest?.("button, a")) {
        event.preventDefault();
        dotNetPage.invokeMethodAsync("OnShortcut", event.key);
      }
    };
    document.addEventListener("keydown", handler);
    return { dispose: () => document.removeEventListener("keydown", handler) };
  },

  scrollIntoView(element) {
    element?.scrollIntoView({ behavior: window.tradeground.prefersReducedMotion() ? "auto" : "smooth", block: "start" });
  },

  // After moving to another page, jump to the #section the link pointed at (Blazor doesn't).
  scrollToId(id) {
    document.getElementById(id)?.scrollIntoView({ block: "start" });
  },

  // Copies text (a room link) to the clipboard. Returns false where the browser doesn't allow it.
  async copyText(text) {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      return false;
    }
  },

  // ---------- Motion ----------
  // Short animations that CSS can't time on its own. They use the Web Animations API (allowed by the
  // security policy, unlike inline styles) and do nothing when the player prefers reduced motion.

  // Deals a chart: its candles print left to right in about half a second.
  revealCandles(root) {
    if (!root || window.tradeground.prefersReducedMotion()) return;
    const candles = root.querySelectorAll(".candle");
    const step = Math.min(14, 520 / Math.max(candles.length, 1));
    candles.forEach((candle, i) => {
      candle.animate(
        [{ opacity: 0, transform: "scaleY(0.15)" }, { opacity: 1, transform: "none" }],
        { duration: 320, delay: i * step, easing: "cubic-bezier(0.23, 1, 0.32, 1)", fill: "backwards" },
      );
    });
  },

  // The newest candle on a live chart grows into place (Blazor reuses the element, so CSS can't replay it).
  printLastCandle(root) {
    if (!root || window.tradeground.prefersReducedMotion()) return;
    const candles = root.querySelectorAll(".candle");
    candles[candles.length - 1]?.animate(
      [{ opacity: 0, transform: "scaleY(0.15)" }, { opacity: 1, transform: "none" }],
      { duration: 280, easing: "cubic-bezier(0.23, 1, 0.32, 1)" },
    );
  },

  // The native <dialog>, with an entrance (CSS) and an exit: Escape and the close button both
  // fade it out before it really closes.
  showDialogAnimated(dialog) {
    if (!dialog) return;
    if (!dialog.dataset.animated) {
      dialog.dataset.animated = "1";
      dialog.addEventListener("cancel", (event) => {
        event.preventDefault();
        window.tradeground.closeDialogAnimated(dialog);
      });
    }
    dialog.classList.remove("closing");
    if (!dialog.open) dialog.showModal();
  },

  closeDialogAnimated(dialog) {
    if (!dialog?.open) return Promise.resolve();
    if (window.tradeground.prefersReducedMotion()) {
      dialog.close();
      return Promise.resolve();
    }
    return new Promise((resolve) => {
      let finished = false;
      const done = () => {
        if (finished) return;
        finished = true;
        dialog.removeEventListener("animationend", onEnd);
        dialog.classList.remove("closing");
        dialog.close();
        resolve();
      };
      const onEnd = (event) => event.target === dialog && done();
      dialog.classList.add("closing");
      dialog.addEventListener("animationend", onEnd);
      setTimeout(done, 300); // In case the animation never runs (hidden tab, unsupported).
    });
  },

  // ---------- Dashboard ----------

  // The dashboard's one big moment, once, when the numbers arrive: the stat values count up from zero,
  // the activity calendar deals in a week at a time and the accuracy bars grow from the left.
  // Blazor has already written the final values; this only animates towards them, so with reduced
  // motion (or no JavaScript) the page simply shows the numbers.
  dashboardIntro(root) {
    if (!root || window.tradeground.prefersReducedMotion()) return;
    const easeOut = "cubic-bezier(0.23, 1, 0.32, 1)";

    root.querySelectorAll("[data-count-up]").forEach((element) => window.tradeground.countUp(element, 900));

    root.querySelectorAll(".calendar-chart .calendar-day").forEach((cell) => {
      const week = Number(cell.dataset.week ?? 0);
      cell.animate(
        [{ opacity: 0, transform: "scale(0.4)" }, { opacity: 1, transform: "none" }],
        { duration: 320, delay: 120 + week * 40, easing: easeOut, fill: "backwards" },
      );
    });

    root.querySelectorAll(".acc-fill").forEach((bar, i) => {
      bar.animate(
        [{ transform: "scaleX(0)" }, { transform: "none" }],
        { duration: 600, delay: 200 + i * 50, easing: easeOut, fill: "backwards" },
      );
    });
  },

  // Counts a number up from zero to the text already in the element ("1,234", "62.5%", "+12.40%"),
  // keeping its sign, separators, decimals and suffix. Only the text node's value changes, never the
  // node itself, so Blazor still owns it and its later updates land normally.
  countUp(element, duration) {
    const node = element.firstChild;
    if (!node || node.nodeType !== Node.TEXT_NODE) return;
    const finalText = node.nodeValue;
    const match = /^([^0-9]*)([0-9][0-9,]*(?:\.([0-9]+))?)(.*)$/.exec(finalText);
    if (!match) return;
    const [, prefix, digits, decimals = "", suffix] = match;
    const target = Number(digits.replaceAll(",", ""));
    if (!Number.isFinite(target) || target === 0) return;
    const format = new Intl.NumberFormat("en-US", {
      minimumFractionDigits: decimals.length,
      maximumFractionDigits: decimals.length,
      useGrouping: digits.includes(","),
    });

    const start = performance.now();
    const step = (now) => {
      const t = Math.min(1, (now - start) / duration);
      const eased = 1 - Math.pow(1 - t, 3); // ease-out: fast at first, settling on the value
      node.nodeValue = t < 1 ? prefix + format.format(target * eased) + suffix : finalText;
      if (t < 1) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  },

  // ---------- Trade Through History ----------

  // Whether a CSS media query matches now, e.g. to start the order book folded away on a phone.
  matchesMedia(query) {
    return window.matchMedia(query).matches;
  },

  // The time-left bar: shrinks smoothly from "now" to empty over the time that is left. Called again
  // whenever the server tells us the time (every candle), so it never drifts from the real clock.
  // The bar is scaled with transform (no layout work). Under reduced motion it just jumps to the
  // right length on each call.
  runTimeBar(bar, leftMs, totalMs) {
    if (!bar) return;
    const from = Math.max(0, Math.min(1, totalMs > 0 ? leftMs / totalMs : 0));
    bar.getAnimations().forEach((animation) => animation.cancel());
    const start = { transform: `scaleX(${from})` };
    if (leftMs <= 0 || window.tradeground.prefersReducedMotion()) {
      bar.animate([start, start], { duration: 1, fill: "forwards" });
      return;
    }
    bar.animate([start, { transform: "scaleX(0)" }], { duration: leftMs, easing: "linear", fill: "forwards" });
  },

  // A list whose items change order (live standings): each item glides from where it was to where it
  // is now, so you can follow a trader overtaking another. Items need a data-key. This is the "FLIP"
  // technique: remember the First positions, the browser lays out the Last ones, Invert the
  // difference with a transform, then Play it back to zero.
  flipList(list) {
    if (!list) return;
    const before = window.tradeground._flipPositions.get(list) ?? new Map();
    const after = new Map();
    const reduced = window.tradeground.prefersReducedMotion();
    for (const item of list.children) {
      const key = item.dataset.key;
      if (!key) continue;
      // Offsets inside the list (which is position: relative), so scrolling the page doesn't count as moving.
      const box = { left: item.offsetLeft, top: item.offsetTop };
      after.set(key, box);
      const was = before.get(key);
      if (!was || reduced) continue;
      const dx = was.left - box.left;
      const dy = was.top - box.top;
      if (Math.abs(dx) < 1 && Math.abs(dy) < 1) continue;
      item.animate(
        [{ transform: `translate(${dx}px, ${dy}px)` }, { transform: "none" }],
        { duration: 420, easing: "cubic-bezier(0.65, 0, 0.35, 1)" },
      );
    }
    window.tradeground._flipPositions.set(list, after);
  },

  // Positions remembered between flipList calls; a WeakMap forgets a list once it leaves the page.
  _flipPositions: new WeakMap(),

  // ---------- Site shell and home ----------

  // The phone menu just opened: move focus to its first link, so keyboard and screen reader users
  // land inside it. (Escape and closing are handled in C#, in NavBar.razor.)
  focusFirstLink(container) {
    container?.querySelector("a[href]")?.focus();
  },

  // Things marked data-reveal play their entrance once, when they first scroll into view (the home
  // page's level path draws itself). The root gets "reveal-ready" first: only then does CSS hide
  // them, so without JavaScript (or with reduced motion) everything is simply shown.
  revealOnScroll(root) {
    if (!root) return;
    const items = root.querySelectorAll("[data-reveal]");
    if (window.tradeground.prefersReducedMotion() || !("IntersectionObserver" in window)) {
      items.forEach((item) => item.classList.add("is-visible"));
      return;
    }
    root.classList.add("reveal-ready");
    const observer = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (!entry.isIntersecting) continue;
          entry.target.classList.add("is-visible");
          observer.unobserve(entry.target);
        }
      },
      { threshold: 0.15 },
    );
    items.forEach((item) => observer.observe(item));
  },
};
