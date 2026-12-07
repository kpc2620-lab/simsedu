(() => {
  const table = document.getElementById('at-classes');
  if (!table) return;
  const rows = [...table.querySelectorAll('.at-class-row')];
  const bulk = document.getElementById('at-bulk');
  const selectAll = document.getElementById('at-select-all');
  let openMenu = null;
  let menuButton = null;
  const rosterPanel = document.querySelector('.at-panel');
  const rosterDialog = document.getElementById('at-roster-dialog');
  rosterDialog?.querySelector('.at-roster-close')?.addEventListener('click', () => rosterDialog.close());
  rosterDialog?.addEventListener('click', event => { if (event.target === rosterDialog) rosterDialog.close(); });

  async function showRoster(row) {
    if (!row.dataset.rosterUrl || !rosterPanel) return;
    try {
      const response = await fetch(row.dataset.rosterUrl, { credentials: 'same-origin' });
      if (!response.ok) throw new Error('Could not load the student list.');
      const page = new DOMParser().parseFromString(await response.text(), 'text/html');
      const updated = page.querySelector('.at-panel');
      if (!updated) throw new Error('Student list not found.');
      rosterPanel.replaceChildren(...updated.cloneNode(true).childNodes);
      if (rosterDialog && !rosterDialog.open) rosterDialog.showModal();
      rows.forEach(item => item.classList.toggle('is-selected', item === row));
      const url = new URL(row.dataset.rosterUrl);
      history.replaceState(null, '', url.pathname + url.search);
    } catch (error) {
      alert(error.message);
    }
  }

  function openEdit(row, focusFaculty = false) {
    closeMenu();
    const token = row.querySelector('input[name="__RequestVerificationToken"]')?.value;
    if (!token) { alert('Form verification token not found.'); return; }
    const dialog = document.createElement('dialog');
    dialog.className = 'at-edit-dialog';
    dialog.innerHTML = `<div class="at-edit-heading"><h2>Edit class <span></span></h2><button type="button" aria-label="Close">×</button></div>
      <form method="post" action="/Admin/Registrations/UpdateCapacity">
        <input type="hidden" name="__RequestVerificationToken"><input type="hidden" name="sectionCode"><input type="hidden" name="returnToTeaching" value="true">
        <h3>Class size</h3><div class="at-edit-fields"><label>Minimum<input name="minCapacity" type="number" min="0" required></label><label>Maximum<input name="maxCapacity" type="number" min="1" required></label></div>
        <button type="submit" class="sims-button sims-button--primary">Save capacity</button>
      </form>
      <form method="post" action="/Admin/Registrations/AssignFaculty">
        <input type="hidden" name="__RequestVerificationToken"><input type="hidden" name="sectionCode"><input type="hidden" name="returnToTeaching" value="true">
        <h3>Change lecturer</h3><label>Lecturer<select name="facultyCode" required></select></label>
        <label class="at-edit-check"><input type="checkbox" name="confirmConflict" value="true"> Confirm even if the lecturer has a clash</label>
        <button type="submit" class="sims-button sims-button--primary">Save lecturer</button>
      </form>`;
    dialog.querySelector('.at-edit-heading span').textContent = row.dataset.code;
    dialog.querySelector('.at-edit-heading button').addEventListener('click', () => dialog.close());
    dialog.addEventListener('close', () => dialog.remove());
    dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close(); });
    dialog.querySelectorAll('input[name="__RequestVerificationToken"]').forEach(input => { input.value = token; });
    dialog.querySelectorAll('input[name="sectionCode"]').forEach(input => { input.value = row.dataset.code; });
    dialog.querySelector('input[name="minCapacity"]').value = row.dataset.min;
    dialog.querySelector('input[name="maxCapacity"]').value = row.dataset.max;
    const facultySelect = dialog.querySelector('select[name="facultyCode"]');
    const filterSelect = document.querySelector('.at-filters select[name="facultyCode"]');
    for (const option of filterSelect?.options || []) {
      if (!option.value) continue;
      facultySelect.append(option.cloneNode(true));
    }
    const current = [...facultySelect.options].find(option => option.textContent.trim() === row.dataset.faculty);
    if (current) facultySelect.value = current.value;
    document.body.append(dialog);
    dialog.showModal();
    if (focusFaculty) facultySelect.focus();
  }

  function closeMenu() {
    if (openMenu) openMenu.remove();
    if (menuButton) menuButton.setAttribute('aria-expanded', 'false');
    openMenu = null;
    menuButton = null;
  }
  function selectedRows() { return rows.filter(row => row.querySelector('.at-select-row').checked); }
  function refreshBulk() {
    const selected = selectedRows();
    bulk.hidden = selected.length === 0;
    document.getElementById('at-selected-count').textContent = `${selected.length} selected classes`;
    document.getElementById('at-bulk-approve').disabled = !selected.some(row => row.dataset.pending === 'true');
    selectAll.checked = rows.length > 0 && selected.length === rows.length;
    selectAll.indeterminate = selected.length > 0 && selected.length < rows.length;
  }
  async function approve(row, reason, useFetch) {
    const token = row.querySelector('input[name="__RequestVerificationToken"]')?.value;
    if (!token) throw new Error('Form verification token not found.');
    const body = new URLSearchParams({
      __RequestVerificationToken: token, sectionCode: row.dataset.code, reason: reason || ''
    });
    if (!useFetch) {
      const form = document.createElement('form');
      form.method = 'post';
      form.action = table.dataset.approveUrl;
      for (const [name, value] of body) {
        const input = document.createElement('input');
        input.type = 'hidden'; input.name = name; input.value = value; form.append(input);
      }
      document.body.append(form); form.submit(); return;
    }
    const response = await fetch(table.dataset.approveUrl, { method: 'POST', body, credentials: 'same-origin' });
    if (!response.ok) throw new Error(`Cannot approve ${row.dataset.code} (HTTP ${response.status}).`);
    const documentResult = new DOMParser().parseFromString(await response.text(), 'text/html');
    const error = documentResult.querySelector('.at-error');
    if (error) throw new Error(`${row.dataset.code}: ${error.textContent.trim()}`);
  }
  function reasonFor(row) {
    if (Number(row.dataset.count) >= Number(row.dataset.min)) return '';
    const reason = prompt(`Class ${row.dataset.code} has ${row.dataset.count}/${row.dataset.min} students, below the minimum enrollment. Enter an approval reason:`);
    return reason === null ? null : reason.trim();
  }
  function approveOne(row) {
    const reason = reasonFor(row);
    if (reason === null) return;
    if (Number(row.dataset.count) < Number(row.dataset.min) && !reason) {
      alert('A reason is required when the class is below minimum enrollment.'); return;
    }
    if (confirm(`Approve class ${row.dataset.code} with ${row.dataset.count} students?`)) approve(row, reason, false);
  }

  rows.forEach(row => {
    const cells = row.cells;
    const originalForm = cells[10].querySelector('form');
    const originalLinks = [...cells[10].querySelectorAll('a')];
    const pending = cells[7].textContent.trim() === 'Open';
    row.dataset.pending = String(pending);
    row.dataset.rosterUrl = cells[1].querySelector('a')?.href || '';
    row.dataset.course = cells[2].textContent.trim();
    row.dataset.faculty = cells[3].textContent.trim();
    row.dataset.schedule = cells[4].textContent.trim();
    row.dataset.room = cells[5].textContent.trim();
    row.dataset.status = pending ? 'Pending' : cells[7].textContent.trim() === 'Closed' ? 'Approved' : cells[7].textContent.trim() === 'Cancelled' ? 'Cancelled' : cells[7].textContent.trim();
    row.dataset.sessions = cells[8].textContent.trim();
    row.dataset.grades = cells[9].textContent.trim();
        if (row.dataset.credits) {
      const credits = document.createElement('span'); credits.className = 'at-credit-chip';
      credits.textContent = `${row.dataset.credits} Credits`; cells[1].append(credits);
    }
    row.tabIndex = 0;
    row.classList.add('at-row-link');
    cells[4].innerHTML = `<span class="at-schedule"></span>`;
    cells[4].firstElementChild.textContent = row.dataset.schedule;
    const count = Number(row.dataset.count), min = Number(row.dataset.min), max = Number(row.dataset.max);
    const kind = count >= max ? 'full' : count < min ? 'under' : count === min ? 'near' : 'enough';
    cells[6].innerHTML = `<div class="at-capacity ${kind}"><span></span><div class="at-capacity-track"><i></i><b></b></div></div>`;
    const capacity = cells[6].firstElementChild;
    capacity.title = `Current ${count}, minimum ${min}, max ${max}`;
    capacity.querySelector('span').textContent = `${count} / ${max} (${Math.round(100 * count / Math.max(1, max))}%)`;
    capacity.querySelector('i').style.width = `${Math.min(100, 100 * count / Math.max(1, max))}%`;
    capacity.querySelector('b').style.left = `${Math.min(100, 100 * min / Math.max(1, max))}%`;
    const state = row.dataset.status;
    const stateKind = pending ? 'pending' : state === 'Approved' ? 'approved' : state === 'Cancelled' ? 'cancelled' : 'ended';
    cells[7].innerHTML = `<span class="at-status ${stateKind}"></span>`;
    cells[7].firstElementChild.textContent = state;
    if (count < min && state !== 'Cancel') {
      const badge = document.createElement('span'); badge.className = 'at-status shortage';
      badge.textContent = 'Under-enrolled'; cells[7].append(badge);
    }
    cells[10].replaceChildren();
    const actions = document.createElement('div'); actions.className = 'at-actions';
    if (pending) {
      const primary = document.createElement('button'); primary.type = 'button';
      primary.className = 'at-approve'; primary.textContent = 'Approve';
      primary.addEventListener('click', () => approveOne(row)); actions.append(primary);
    }
    const more = document.createElement('button'); more.type = 'button'; more.className = 'at-more';
    more.textContent = '⋯'; more.setAttribute('aria-label', `Actions for class ${row.dataset.code}`);
    more.setAttribute('aria-haspopup', 'menu'); more.setAttribute('aria-expanded', 'false');
    more.addEventListener('click', event => {
      event.stopPropagation();
      if (menuButton === more) { closeMenu(); return; }
      closeMenu();
      const menu = document.createElement('div'); menu.className = 'at-menu'; menu.setAttribute('role', 'menu');
      function addLink(text, href) {
        const link = document.createElement('a'); link.textContent = text; link.href = href;
        link.setAttribute('role', 'menuitem'); menu.append(link);
      }
      function addAction(text, action) {
        const button = document.createElement('button'); button.type = 'button';
        button.textContent = text; button.setAttribute('role', 'menuitem');
        button.addEventListener('click', action); menu.append(button);
      }
      if (state === 'Pending' || state === 'Approved') {
        addAction('Edit class', () => openEdit(row));
        addAction('Change lecturer', () => openEdit(row, true));
        addLink('Reschedule', originalLinks[1]?.href || '#');
      }
      const exportUrl = new URL('/Admin/Registrations/ExportSection', location.origin);
      exportUrl.searchParams.set('sectionCode', row.dataset.code);
      exportUrl.searchParams.set('format', 'csv');
      addLink('Export list', exportUrl.href);
      if (pending && count === 0 && originalForm) {
        originalForm.querySelector('select[name="status"]')?.remove();
        if (!originalForm.querySelector('input[name="status"]')) {
          const status = document.createElement('input'); status.type = 'hidden'; status.name = 'status'; status.value = 'Cancelled';
          originalForm.append(status);
        }
        originalForm.className = 'at-status-form';
        const button = originalForm.querySelector('button'); button.textContent = 'Cancel class';
        button.className = 'at-danger'; button.setAttribute('role', 'menuitem');
        originalForm.onsubmit = () => confirm(`Cancel class ${row.dataset.code}? This action cannot be undone.`);
        menu.append(originalForm);
      }
      document.body.append(menu);
      const rect = more.getBoundingClientRect();
      menu.style.left = `${Math.max(8, Math.min(rect.right - menu.offsetWidth, innerWidth - menu.offsetWidth - 8))}px`;
      menu.style.top = `${Math.min(rect.bottom + 4, innerHeight - menu.offsetHeight - 8)}px`;
      openMenu = menu; menuButton = more; more.setAttribute('aria-expanded', 'true');
      menu.querySelector('[role="menuitem"]')?.focus();
    });
    actions.append(more);
    const links = document.createElement('div'); links.className = 'at-card-links';
    const roster = document.createElement('button'); roster.type = 'button'; roster.textContent = 'Class list';
    roster.addEventListener('click', () => showRoster(row)); links.append(roster);
    for (const [label, action] of [['Attendance','Attendance'],['Grade Entry','Grades']]) {
      const link = document.createElement('a'); const url = new URL(`/Admin/Teaching/${action}`, location.origin);
      url.searchParams.set('sectionCode', row.dataset.code); link.href = url.href; link.textContent = label; links.append(link);
    }
    cells[10].append(links, actions);
    // Keep the existing antiforgery token available for approval requests.
    if (originalForm && !originalForm.isConnected) {
      const token = originalForm.querySelector('input[name="__RequestVerificationToken"]')?.cloneNode(true);
      if (token) cells[10].append(token);
    }
    row.addEventListener('click', event => {
      if (event.target.closest('button,a,input,select,form')) return;
      showRoster(row);
    });
    row.querySelector('td:nth-child(2) a')?.addEventListener('click', event => { event.preventDefault(); showRoster(row); });
    row.addEventListener('keydown', event => {
      if (event.target !== row) return;
      if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); showRoster(row); }
    });
    row.querySelector('.at-select-row').addEventListener('change', refreshBulk);
    // Present a real card while keeping original action handlers and row data intact.
    const card = document.createElement('td'); card.className = 'at-visual-card';
    card.innerHTML = `<div class="av-top"><div><div class="av-tags"><span class="av-check"></span><button type="button" class="av-code"></button><span class="av-credit"></span></div><div class="av-status"></div></div><span class="av-room"></span></div>
      <h3 class="av-title"></h3><p class="av-schedule"></p>
      <div class="av-metrics"><div><div class="av-metric-head"><span>ENROLLMENT</span><b class="av-count"></b></div><progress class="av-capacity-progress"></progress><small class="av-capacity-note"></small></div>
      <div><div class="av-metric-head"><span>COURSE PROGRESS</span><b class="av-session-count"></b></div><progress class="av-session-progress"></progress><small class="av-session-note"></small></div></div>
      <footer class="av-footer"><div class="av-links"></div><a class="av-detail">Course details →</a><div class="av-manage"></div></footer>`;
    const put = (selector, text) => { card.querySelector(selector).textContent = text; };
    card.querySelector('.av-check').append(row.querySelector('.at-select-row'));
    put('.av-code', row.dataset.code); card.querySelector('.av-code').addEventListener('click', () => showRoster(row));
    put('.av-credit', row.dataset.credits ? `${row.dataset.credits} Credits` : 'No credits yet');
    put('.av-status', row.dataset.grades === 'Locked' ? '▣ Grades locked' : row.dataset.grades === 'Not entered' ? '▣ Grades not entered' : '▣ Grade entry open');
    put('.av-room', `▥ Room ${row.dataset.room}`); put('.av-title', row.dataset.course);
    put('.av-schedule', `◷ ${row.dataset.schedule} · ${row.dataset.faculty}`);
    put('.av-count', `${count} / ${max} (${Math.round(count * 100 / Math.max(1,max))}%)`);
    const cp = card.querySelector('.av-capacity-progress'); cp.max = Math.max(1,max); cp.value = count;
    put('.av-capacity-note', count < min ? `● Below minimum enrollment (${min} SV)` : count >= max ? '● Design capacity reached' : `Available ${max-count} seats`);
    const numbers = row.dataset.sessions.match(/\d+/g) || []; const completed = Number(numbers[0] || 0), total = Number(numbers[1] || 0);
    put('.av-session-count', total > 0 ? `Session ${completed} / ${total} (${Math.round(completed*100/total)}%)` : 'No data yet');
    const sp = card.querySelector('.av-session-progress'); sp.max = Math.max(1,total); sp.value = completed;
    put('.av-session-note', `Class status: ${row.dataset.status}`);
    card.querySelector('.av-links').append(...links.childNodes);
    card.querySelector('.av-manage').append(actions);
    card.querySelector('.av-detail').href = row.dataset.rosterUrl;
    card.querySelector('.av-detail').addEventListener('click', event => { event.preventDefault(); showRoster(row); });
    row.append(card);
  });
  selectAll.addEventListener('change', () => {
    rows.forEach(row => row.querySelector('.at-select-row').checked = selectAll.checked);
    refreshBulk();
  });
  document.addEventListener('click', event => {
    if (openMenu && !openMenu.contains(event.target) && event.target !== menuButton) closeMenu();
  });
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape') { closeMenu(); return; }
    if (openMenu && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) {
      const items = [...openMenu.querySelectorAll('[role="menuitem"]')];
      const index = items.indexOf(document.activeElement);
      items[(index + (event.key === 'ArrowDown' ? 1 : items.length - 1)) % items.length]?.focus();
      event.preventDefault();
    }
  });
  window.addEventListener('scroll', closeMenu, true);
  window.addEventListener('resize', closeMenu);
  document.getElementById('at-bulk-approve').addEventListener('click', async () => {
    const pending = selectedRows().filter(row => row.dataset.pending === 'true');
    const short = pending.filter(row => Number(row.dataset.count) < Number(row.dataset.min));
    if (!pending.length) return;
    if (!confirm(`Approve ${pending.length} selected classes? ${short.length} classes are below minimum enrollment and need a separate reason.`)) return;
    const reasons = [];
    for (const row of pending) {
      const reason = reasonFor(row);
      if (reason === null) return;
      if (Number(row.dataset.count) < Number(row.dataset.min) && !reason) {
        alert(`Class ${row.dataset.code} below minimum enrollment, reason required.`); return;
      }
      reasons.push(reason);
    }
    const button = document.getElementById('at-bulk-approve'); button.disabled = true;
    try {
      for (let index = 0; index < pending.length; index++) await approve(pending[index], reasons[index], true);
      location.reload();
    } catch (error) { alert(error.message); button.disabled = false; location.reload(); }
  });
  document.getElementById('at-bulk-export').addEventListener('click', () => {
    const selected = selectedRows();
    if (!selected.length) return;
    const quote = value => `"${String(value ?? '').replaceAll('"', '""')}"`;
    const fields = ['Class Code','Course','Lecturer','Schedule','Room','Enrollment','Status','Attendance','Grades'];
    const lines = [fields, ...selected.map(row => [row.dataset.code,row.dataset.course,row.dataset.faculty,row.dataset.schedule,row.dataset.room,`${row.dataset.count} / ${row.dataset.max}`,row.dataset.status,row.dataset.sessions,row.dataset.grades])];
    const blob = new Blob(['\uFEFF' + lines.map(line => line.map(quote).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob); const link = document.createElement('a');
    link.href = url; link.download = 'lop-hoc-phan-da-chon.csv'; link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  });
})();


