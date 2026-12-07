// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

(() => {
  const semesterSelector = document.querySelector('[data-semester-selector]');
  if (semesterSelector && !new URLSearchParams(window.location.search).has('semester')) {
    try {
      const saved = sessionStorage.getItem('sims-selected-semester');
      if (saved && [...semesterSelector.options].some(option => option.value === saved)) semesterSelector.value = saved;
    } catch { /* The selector still works when browser storage is unavailable. */ }
  }
  semesterSelector?.addEventListener('change', () => {
    try { sessionStorage.setItem('sims-selected-semester', semesterSelector.value); } catch { /* Keep the current page usable. */ }
    if (semesterSelector.dataset.semesterAware !== 'true') return;
    const url = new URL(window.location.href);
    url.searchParams.set('semester', semesterSelector.value);
    window.location.assign(url);
  });
  const notificationMenu = document.querySelector('[data-notifications-menu]');
  if (notificationMenu) {
    const refreshNotifications = async () => {
      try {
        const response = await fetch(notificationMenu.dataset.latestUrl, { credentials: 'same-origin' });
        if (!response.ok) return;
        const data = await response.json();
        const badge = notificationMenu.querySelector('[data-notification-count]');
        badge.textContent = String(data.unread);
        badge.hidden = data.unread === 0;
        const list = notificationMenu.querySelector('[data-notification-items]');
        const token = notificationMenu.querySelector('[data-notification-token] input')?.value;
        if (!list || !token) return;
        list.replaceChildren();
        if (!data.items.length) {
          const empty = document.createElement('p');
          empty.textContent = 'You have no notifications.';
          list.append(empty);
        }
        for (const item of data.items) {
          const form = document.createElement('form');
          form.method = 'post';
          form.action = list.dataset.notificationOpenUrl;
          const id = document.createElement('input');
          id.type = 'hidden'; id.name = 'id'; id.value = item.id;
          const csrf = document.createElement('input');
          csrf.type = 'hidden'; csrf.name = '__RequestVerificationToken'; csrf.value = token;
          const button = document.createElement('button');
          button.type = 'submit'; button.className = 'sims-notification-row' + (item.isRead ? '' : ' is-unread');
          for (const [tag, value] of [['strong', item.title], ['span', item.message], ['small', item.createdAt]]) {
            const line = document.createElement(tag);
            line.textContent = value;
            button.append(line);
          }
          form.append(id, csrf, button);
          list.append(form);
        }
      } catch { /* A temporary network error must not block the rest of the page. */ }
    };
    window.setInterval(refreshNotifications, 30000);
    notificationMenu.addEventListener('toggle', () => { if (notificationMenu.open) refreshNotifications(); });
  }
  const approvalPanel = document.getElementById('ar-approve');
  document.querySelectorAll('[data-open="approve"]').forEach(button => button.addEventListener('click', () => {
    if (!approvalPanel) return;
    const count = Number(button.dataset.count);
    const minimum = Number(button.dataset.min);
    approvalPanel.querySelector('input[name="sectionCode"]').value = button.dataset.code || '';
    approvalPanel.querySelector('#ar-approve-code').textContent = button.dataset.code || '';
    approvalPanel.querySelector('#ar-approve-count').textContent = `Registered ${count} / minimum ${minimum} students. ${count < minimum ? 'Below minimum enrollment: a reason is required to approve.' : 'Minimum enrollment reached.'}`;
    const reason = approvalPanel.querySelector('#ar-approve-reason');
    reason.required = count < minimum;
    reason.value = '';
  }));
  approvalPanel?.querySelector('form')?.addEventListener('submit', event => {
    if (!confirm('Approve and launch the class for registered students?')) event.preventDefault();
  });

  const nav = document.querySelector('.sims-nav');
  const scrollKey = 'sims-sidebar-scroll-' + (document.body.dataset.sidebarRole || 'default');
  let restoringScroll = true;
  let savedScroll = 0;

  try { savedScroll = Math.max(0, Number(sessionStorage.getItem(scrollKey)) || 0); } catch {}
  const saveScroll = () => {
    if (!nav || restoringScroll) return;
    try { sessionStorage.setItem(scrollKey, String(nav.scrollTop)); } catch {}
  };
  const restoreScroll = () => {
    if (!nav) return;
    restoringScroll = true;
    nav.scrollTop = savedScroll;
    nav.removeAttribute('data-scroll-pending');
    restoringScroll = false;
  };
  nav?.addEventListener('scroll', saveScroll, { passive: true });
  window.addEventListener('pagehide', saveScroll);
  window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    try { savedScroll = Math.max(0, Number(sessionStorage.getItem(scrollKey)) || 0); } catch {}
    restoreScroll();
  });
  // Stylesheets above this script are loaded; restore before the next paint.
  restoreScroll();

  const toggle = document.querySelector('[data-sidebar-toggle]');
  const backdrop = document.querySelector('[data-sidebar-close]');
  const close = () => {
    document.body.classList.remove('sims-sidebar-open');
    toggle?.setAttribute('aria-expanded', 'false');
    if (backdrop) backdrop.hidden = true;
  };
  toggle?.addEventListener('click', () => {
    const open = !document.body.classList.contains('sims-sidebar-open');
    document.body.classList.toggle('sims-sidebar-open', open);
    toggle.setAttribute('aria-expanded', String(open));
    if (backdrop) backdrop.hidden = !open;
  });
  backdrop?.addEventListener('click', close);
  document.addEventListener('keydown', event => { if (event.key === 'Escape') close(); });
  document.querySelectorAll('.sims-sidebar a').forEach(link => link.addEventListener('click', () => { saveScroll(); close(); }));
})();



