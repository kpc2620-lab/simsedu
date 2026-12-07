/* Keyboard and focus behavior for the existing navigation drawer. */
(() => {
  if (!document.body.classList.contains('sims-tailwind')) return;
  const toggle = document.querySelector('[data-sidebar-toggle]');
  const sidebar = document.getElementById('simsSidebar');
  const backdrop = document.querySelector('[data-sidebar-close]');
  if (!toggle || !sidebar) return;
  const smallScreen = matchMedia('(max-width: 900px)');
  const isOpen = () => smallScreen.matches && document.body.classList.contains('sims-sidebar-open');
  const focusables = () => [...sidebar.querySelectorAll('a,button,summary,input,select,[tabindex]')]
    .filter(element => !element.disabled && element.tabIndex >= 0 && element.getClientRects().length);
  let wasOpen = false;
  function sync(focusFirst = false) {
    const opened = isOpen();
    sidebar.inert = smallScreen.matches && !opened;
    toggle.setAttribute('aria-expanded', String(opened));
    if (opened && focusFirst) (sidebar.querySelector('.is-active') || focusables()[0])?.focus({ preventScroll: true });
    if (!opened && wasOpen) toggle.focus();
    wasOpen = opened;
  }
  toggle.addEventListener('click', () => queueMicrotask(() => sync(true)));
  backdrop?.addEventListener('click', () => queueMicrotask(() => sync()));
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape') { queueMicrotask(() => sync()); return; }
    if (event.key !== 'Tab' || !isOpen()) return;
    const items = [toggle, ...focusables()];
    const index = items.indexOf(document.activeElement);
    if (event.shiftKey && index <= 0) { event.preventDefault(); items.at(-1)?.focus(); }
    if (!event.shiftKey && (index < 0 || index === items.length - 1)) { event.preventDefault(); toggle.focus(); }
  });
  sidebar.querySelectorAll('a').forEach(link => link.addEventListener('click', () => queueMicrotask(() => sync())));
  smallScreen.addEventListener('change', () => {
    document.body.classList.remove('sims-sidebar-open');
    if (backdrop) backdrop.hidden = true;
    sync();
  });
  sync();
  document.querySelectorAll('.sims-content [class*="table-wrap"]').forEach(wrap => {
    if (!wrap.hasAttribute('tabindex')) wrap.tabIndex = 0;
  });
})();

