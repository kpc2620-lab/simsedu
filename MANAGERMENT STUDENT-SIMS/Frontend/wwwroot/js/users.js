(() => {
  const rows = [...document.querySelectorAll('[data-user-row]')];
  const detail = document.querySelector('[data-user-detail]');
  if (detail) {
    const set = (selector, value) => { const node = detail.querySelector(selector); if (node) node.textContent = value; };
    const selectUser = row => {
      rows.forEach(item => item.classList.toggle('is-active', item === row));
      detail.querySelector('[data-user-empty]').hidden = true;
      detail.querySelector('[data-user-content]').hidden = false;
      const data = row.dataset;
      set('[data-detail-avatar]', data.name.trim().charAt(0).toUpperCase());
      set('[data-detail-name]', data.name);
      set('[data-detail-username]', data.username);
      set('[data-detail-email]', data.email);
      set('[data-detail-department]', data.department || 'Undetermined');
      set('[data-detail-last-login]', data.lastLogin);
      set('[data-detail-status]', data.status === 'Active' ? 'Active' : 'Locked');
      detail.querySelector('[data-role-id]').value = data.id;
      detail.querySelector('[data-lock-id]').value = data.id;
      detail.querySelector('[data-reset-id]').value = data.id;
      const roleOptions = [...detail.querySelectorAll('[data-role-radio]')];
      roleOptions.forEach(option => { option.checked = option.value === data.role; });
      const self = data.self === 'true';
      roleOptions.forEach(option => { option.disabled = self; });
      detail.querySelector('[data-role-submit]').disabled = self;
      detail.querySelector('[data-reset-button]').disabled = self;
      const lockButton = detail.querySelector('[data-lock-button]');
      lockButton.disabled = self;
      lockButton.textContent = data.status === 'Locked' ? 'Unlock account' : 'Lock account';
      lockButton.classList.toggle('sims-button--danger', data.status !== 'Locked');
      detail.querySelector('[data-self-note]').hidden = !self;
    };
    rows.forEach(row => {
      row.addEventListener('click', event => { if (!event.target.closest('button, a, input')) selectUser(row); else selectUser(row); });
      row.addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); selectUser(row); } });
    });
    if (rows.length) selectUser(rows[0]);
  }

  const dialog = document.getElementById('userDialog');
  document.querySelector('[data-reset-form]')?.addEventListener('submit', event => {
    const name = document.querySelector('[data-user-row].is-active')?.dataset.username || 'this account';
    if (!window.confirm(`Reset password for ${name}? The temporary password is shown only once.`)) event.preventDefault();
  });
  document.querySelector('[data-ldap-sync]')?.addEventListener('click', () => window.alert('LDAP/SSO sync is not supported yet.'));
  document.querySelector('[data-user-create]')?.addEventListener('click', () => dialog?.showModal());
  document.querySelectorAll('[data-user-close]').forEach(button => button.addEventListener('click', () => dialog?.close()));
  dialog?.addEventListener('click', event => { if (event.target === dialog) dialog.close(); });
})();
