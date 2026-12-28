(function () {
  "use strict";

  // Mobile navigation drawer
  var navToggle = document.getElementById("nav-toggle");
  var mobileNav = document.getElementById("mobile-nav");

  if (navToggle && mobileNav) {
    navToggle.addEventListener("click", function () {
      var expanded = navToggle.getAttribute("aria-expanded") === "true";
      navToggle.setAttribute("aria-expanded", String(!expanded));
      mobileNav.hidden = expanded;
    });

    mobileNav.querySelectorAll("a").forEach(function (link) {
      link.addEventListener("click", function () {
        navToggle.setAttribute("aria-expanded", "false");
        mobileNav.hidden = true;
      });
    });
  }

  // Interactive MCP Quick-Start tabs
  var tabButtons = Array.prototype.slice.call(document.querySelectorAll(".mcp-tab"));
  var tabPanels = Array.prototype.slice.call(document.querySelectorAll(".mcp-tab-panel"));

  function activateTab(button, moveFocus) {
    var targetId = button.getAttribute("aria-controls");

    tabButtons.forEach(function (btn) {
      var isSelected = btn === button;
      btn.classList.toggle("is-active", isSelected);
      btn.setAttribute("aria-selected", String(isSelected));
      btn.setAttribute("tabindex", isSelected ? "0" : "-1");
    });

    tabPanels.forEach(function (panel) {
      var isMatch = panel.id === targetId;
      panel.hidden = !isMatch;
      panel.classList.toggle("is-active", isMatch);
    });

    if (moveFocus) {
      button.focus();
    }
  }

  tabButtons.forEach(function (button, index) {
    button.addEventListener("click", function () {
      activateTab(button, false);
    });

    button.addEventListener("keydown", function (event) {
      var nextIndex = null;
      if (event.key === "ArrowRight") {
        nextIndex = (index + 1) % tabButtons.length;
      } else if (event.key === "ArrowLeft") {
        nextIndex = (index - 1 + tabButtons.length) % tabButtons.length;
      } else if (event.key === "Home") {
        nextIndex = 0;
      } else if (event.key === "End") {
        nextIndex = tabButtons.length - 1;
      }

      if (nextIndex !== null) {
        event.preventDefault();
        activateTab(tabButtons[nextIndex], true);
      }
    });
  });

  // Clipboard copy buttons
  function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      return navigator.clipboard.writeText(text);
    }

    return new Promise(function (resolve, reject) {
      var textarea = document.createElement("textarea");
      textarea.value = text;
      textarea.setAttribute("readonly", "");
      textarea.style.position = "fixed";
      textarea.style.top = "-9999px";
      textarea.style.left = "-9999px";
      document.body.appendChild(textarea);
      textarea.select();

      try {
        var ok = document.execCommand("copy");
        document.body.removeChild(textarea);
        if (ok) {
          resolve();
        } else {
          reject(new Error("Copy command failed"));
        }
      } catch (err) {
        document.body.removeChild(textarea);
        reject(err);
      }
    });
  }

  document.querySelectorAll(".copy-trigger").forEach(function (button) {
    var resetTimer = null;

    button.addEventListener("click", function () {
      var text = button.getAttribute("data-copy");
      var targetId = button.getAttribute("data-copy-target");

      if (!text && targetId) {
        var targetEl = document.getElementById(targetId);
        if (targetEl) {
          text = targetEl.textContent || "";
        }
      }

      if (!text) {
        return;
      }

      var labelEl = button.querySelector("[data-copy-label]");
      var originalLabel = labelEl ? labelEl.getAttribute("data-original-label") || labelEl.textContent : "";

      if (labelEl && !labelEl.getAttribute("data-original-label")) {
        labelEl.setAttribute("data-original-label", originalLabel);
      }

      copyText(text.trim()).then(function () {
        button.classList.add("is-copied");
        if (labelEl) {
          labelEl.textContent = "Copied";
        }

        if (resetTimer) {
          window.clearTimeout(resetTimer);
        }

        resetTimer = window.setTimeout(function () {
          button.classList.remove("is-copied");
          if (labelEl) {
            labelEl.textContent = originalLabel;
          }
        }, 1800);
      }).catch(function () {
        if (labelEl) {
          labelEl.textContent = "Failed";
          window.setTimeout(function () {
            labelEl.textContent = originalLabel;
          }, 1800);
        }
      });
    });
  });
})();
