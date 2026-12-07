(() => {
  document.querySelectorAll('[data-close]').forEach(button => button.addEventListener('click', () =>
    document.getElementById(button.dataset.close)?.close()));
  document.querySelector('[data-random]')?.addEventListener('click', () => {
    const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789';
    const bytes = new Uint32Array(12);
    crypto.getRandomValues(bytes);
    document.querySelector('#faculty-create input[name=InitialPassword]').value = [...bytes].map(n => alphabet[n % alphabet.length]).join('');
  });
  document.querySelector('[data-show]')?.addEventListener('click', () => {
    const input = document.querySelector('#faculty-create input[name=InitialPassword]');
    input.type = input.type === 'password' ? 'text' : 'password';
  });
  document.querySelectorAll('[data-faculty]').forEach(button => button.addEventListener('click', () => {
    const dialog = document.getElementById('faculty-detail');
    const set = (selector, value) => { const el = dialog.querySelector(selector); if (el) el.value = value; };
    dialog.querySelector('[data-detail-name]').textContent = button.dataset.name;
    dialog.querySelector('[data-detail-code]').textContent = button.dataset.faculty + ' · ' + button.dataset.degree + ' · ' + button.dataset.department;
    set('[data-edit-code]', button.dataset.faculty); set('[data-disable-code]', button.dataset.faculty); set('[data-delete-code]', button.dataset.faculty);
    set('[data-password-code]', button.dataset.faculty);
    dialog.querySelectorAll('input[name=newPassword], input[name=confirmPassword]').forEach(x => x.value = '');
    set('[data-edit-name]', button.dataset.name); set('[data-edit-degree]', button.dataset.degree);
    set('[data-edit-department]', button.dataset.department); set('[data-edit-email]', button.dataset.email);
    set('[data-edit-phone]', button.dataset.phone);
    const classes = [...dialog.querySelectorAll('[data-owner]')];
    const owned = classes.filter(x => x.dataset.owner === button.dataset.faculty);
    classes.forEach(x => x.hidden = !owned.includes(x));
    dialog.querySelector('[data-class-count]').textContent = owned.length;
    dialog.querySelector('[data-period-count]').textContent = owned.reduce((sum, x) => {
      const match = x.querySelector('span').textContent.match(/period (\d+)–(\d+)/);
      return sum + (match ? Number(match[2]) - Number(match[1]) + 1 : 0);
    }, 0);
    dialog.querySelector('#faculty-schedule').href = '/Admin/Schedules?kind=faculty&code=' + encodeURIComponent(button.dataset.faculty);
    dialog.querySelector('[data-disable-button]').disabled = button.dataset.status !== 'Active';
    dialog.showModal();
  }));
})();
