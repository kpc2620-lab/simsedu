// Ô search nhanh trên header (chỉ Admin thấy): Ctrl+K / ⌘K đưa con trỏ vào ô, Esc thoát ra.
// Nhấn Enter gửi form GET sang trang kết quả chung Admin/Search (?q=...). Ô trống thì không gửi.
(() => {
  const input = document.querySelector('[data-global-search]');
  if (!input) return;
  const kbd = input.parentElement.querySelector('kbd');
  if (kbd && /Mac|iPhone|iPad/.test(navigator.platform)) kbd.textContent = '⌘K';

  document.addEventListener('keydown', e => {
    if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      input.focus();
      input.select();
    } else if (e.key === 'Escape' && document.activeElement === input) {
      input.blur();
    }
  });

  input.form?.addEventListener('submit', e => {
    if (!input.value.trim()) { e.preventDefault(); input.focus(); }
  });
})();
