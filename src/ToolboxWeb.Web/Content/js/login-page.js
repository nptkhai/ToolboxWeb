(function () {
  const root = document.querySelector('.auth-login-page');
  const tabs = root ? Array.from(root.querySelectorAll('.auth-login-method')) : [];
  // The web copy has one panel and no tabs: nothing to switch.
  if (!tabs.length) {
    return;
  }

  const panels = Array.from(root.querySelectorAll('[data-login-panel]'));
  const title = root.querySelector('[data-login-title]');
  // The tabs, the Register and Back buttons, and the header's Register link (outside the card).
  const switches = Array.from(document.querySelectorAll('[data-login-switch]'));
  const headerLink = switches.find((item) => !root.contains(item));

  function applyMode(mode) {
    const nextMode = mode === 'local' || mode === 'register' ? mode : 'jira';
    root.dataset.loginMode = nextMode;

    // Registering creates a Toolkit account, so it belongs to the Toolkit tab.
    tabs.forEach((tab) => {
      const active = tab.dataset.loginSwitch === (nextMode === 'jira' ? 'jira' : 'local');
      tab.classList.toggle('is-active', active);
      tab.setAttribute('aria-pressed', active ? 'true' : 'false');
    });

    // The panel that is slid out of view must not take the Tab key.
    panels.forEach((panel) => {
      panel.inert = panel.dataset.loginPanel !== nextMode;
    });

    const nextTitle = nextMode === 'register' ? title.dataset.register : title.dataset.signIn;
    document.title = document.title.replace(title.textContent, nextTitle);
    title.textContent = nextTitle;

    if (headerLink) {
      headerLink.hidden = nextMode === 'register';
    }
  }

  switches.forEach((item) => {
    item.addEventListener('click', function (event) {
      event.preventDefault();
      applyMode(item.dataset.loginSwitch);

      // Register and Back disappear with their panel: carry on in the first field of the new one.
      // Without preventScroll the browser would scroll the sliding track to reach the field.
      if (!tabs.includes(item)) {
        const panel = panels.find((candidate) => !candidate.inert);
        panel.querySelector('input:not([type="hidden"])').focus({ preventScroll: true });
        title.scrollIntoView({ block: 'nearest' });
      }
    });
  });

  applyMode(root.dataset.loginMode);
})();
