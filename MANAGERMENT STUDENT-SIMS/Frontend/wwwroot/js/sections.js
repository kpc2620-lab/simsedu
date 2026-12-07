(() => {
  const capacityForm = document.querySelector('[data-capacity-form]');
  const capacityInput = document.querySelector('[data-capacity-input]');
  capacityInput?.addEventListener('change', () => {
    if (!capacityForm || !capacityInput.reportValidity()) return;
    capacityForm.querySelector('[name="maxCapacity"]').value = capacityInput.value;
    capacityForm.requestSubmit();
  });
  const config = document.querySelector('[data-assignment-config]');
  const sectionPicker = config?.querySelector('[data-section-picker]');
  sectionPicker?.addEventListener('change', () => config.requestSubmit());
  config?.querySelectorAll('[data-section-filter]').forEach(filter => filter.addEventListener('change', () => {
    const key = filter.dataset.sectionFilter;
    const match = [...sectionPicker.options].find(option => option.dataset[key] === filter.value);
    if (match) { sectionPicker.value = match.value; config.requestSubmit(); }
    else {
      const feedback = config.querySelector('[data-config-feedback]');
      if (feedback) { feedback.hidden = false; feedback.textContent = 'No class sections for this selection.'; }
    }
  }));
  const importForm = document.querySelector('[data-assignment-import]');
  const importFile = importForm?.querySelector('input[type="file"]');
  importForm?.querySelector('[data-assignment-import-trigger]')?.addEventListener('click', () => importFile?.click());
  importFile?.addEventListener('change', () => { if (importFile.files.length) importForm.requestSubmit(); });
  const rows = [...document.querySelectorAll('[data-assignment-row]')];
  const overflowToggle = document.querySelector('[data-overflow-toggle]');
  const capacity = document.querySelector('[data-assignment-capacity]');
  const current = Number(capacity?.dataset.current ?? 0);
  const maximum = Number(capacity?.dataset.maximum ?? 0);
  const limit = Math.ceil(maximum * 1.1);
  const preview = document.querySelector('[data-capacity-preview]');
  const detail = document.querySelector('[data-capacity-detail]');
  const bar = document.querySelector('[data-capacity-bar]');
  const warning = document.querySelector('[data-overflow-warning]');
  const warningDescription = document.querySelector('[data-overflow-description]');
  const all = document.querySelector('[data-assignment-all]');
  const button = document.querySelector('[data-assign-button]');
  const label = document.querySelector('[data-selected-label]');
  const number = document.querySelector('[data-selected-number]');
  const tableRows = rows.map(row => row.closest('tr'));
  const pageSize = 6;
  let page = 0;
  const pageCount = Math.max(1, Math.ceil(tableRows.length / pageSize));
  const renderPage = () => {
    tableRows.forEach((row, index) => { row.hidden = Math.floor(index / pageSize) !== page; });
    const label = document.querySelector('[data-assignment-page-label]');
    if (label) label.textContent = `${tableRows.length ? page * pageSize + 1 : 0}–${Math.min((page + 1) * pageSize, tableRows.length)} / ${tableRows.length} students`;
    const pageNumber = document.querySelector('[data-assignment-page-number]');
    if (pageNumber) pageNumber.textContent = String(page + 1);
    const prev = document.querySelector('[data-assignment-prev]');
    const next = document.querySelector('[data-assignment-next]');
    if (prev) prev.disabled = page === 0;
    if (next) next.disabled = page >= pageCount - 1;
  };
  document.querySelector('[data-assignment-prev]')?.addEventListener('click', () => { page--; renderPage(); });
  document.querySelector('[data-assignment-next]')?.addEventListener('click', () => { page++; renderPage(); });
  const refresh = () => {
    rows.forEach(item => { if (item.dataset.overflowOnly?.toLowerCase() === 'true') { item.disabled = !overflowToggle?.checked; if (item.disabled) item.checked = false; } });
    const available = rows.filter(item => !item.disabled);
    const count = available.filter(item => item.checked).length;
    const projected = current + count;
    const exceeds = projected > maximum;
    const tooMany = projected > (overflowToggle?.checked ? limit : maximum);
    if (button) button.disabled = count === 0 || tooMany;
    if (label) label.textContent = `${count} / ${available.length} students selected`;
    if (number) number.textContent = count;
    if (preview) preview.textContent = String(projected);
    if (detail) detail.textContent = `Existing: ${current} · Overload: +${Math.max(0, projected - maximum)} students · Target: ${maximum}`;
    if (bar) { bar.style.width = `${maximum > 0 ? Math.min(100, projected * 100 / maximum) : 0}%`; bar.classList.toggle('is-overflow', exceeds); }
    if (warning) warning.hidden = !exceeds;
    if (warningDescription) warningDescription.textContent = tooMany ? `Over the limit ${overflowToggle?.checked ? '10%' : 'max capacity'}. Reduce the number of students.` : `Expected enrollment ${projected}/${maximum}. The excess needs approval.`;
    if (all) { all.checked = available.length > 0 && count === available.length; all.indeterminate = count > 0 && count < available.length; }
  };
  all?.addEventListener('change', () => { rows.filter(item => !item.disabled).forEach(item => item.checked = all.checked); refresh(); });
  rows.forEach(item => item.addEventListener('change', refresh));
  overflowToggle?.addEventListener('change', refresh);
  document.querySelector('[data-assignment-clear]')?.addEventListener('click', () => { rows.forEach(item => item.checked = false); refresh(); });
  document.querySelector('[data-assignment-form]')?.addEventListener('submit', event => { refresh(); if (button?.disabled) event.preventDefault(); });
  const dialog = document.querySelector('[data-cancel-dialog]');
  const dialogForm = dialog?.querySelector('form');
  document.querySelectorAll('[data-cancel-form]').forEach(form => form.addEventListener('submit', event => {
    event.preventDefault();
    if (!dialog || !dialogForm) return;
    dialog.querySelector('[data-cancel-name]').textContent = form.dataset.studentName;
    dialogForm.querySelector('[name="sectionCode"]').value = form.querySelector('[name="sectionCode"]').value;
    dialogForm.querySelector('[name="studentCode"]').value = form.querySelector('[name="studentCode"]').value;
    dialog.showModal();
  }));
  dialog?.querySelector('[data-dialog-close]')?.addEventListener('click', () => dialog.close());
  refresh();
  renderPage();
})();
