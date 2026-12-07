// SIMS – toast tự ẩn sau 4 giây (Bước 3).
// Chỉ ẩn thông báo successfully/thông tin. Notifications lỗi and toast có nút/liên kết/ô nhập được giữ lại để users kịp đọc.
(() => {
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  document.querySelectorAll('.sims-toast').forEach(toast => {
    if (toast.matches('.sims-toast--error, .sims-toast--warning')) return;
    if (toast.querySelector('a, button, input, form, code')) return;
    setTimeout(() => {
      if (reduce) { toast.remove(); return; }
      toast.classList.add('is-leaving');
      toast.addEventListener('transitionend', () => toast.remove(), { once: true });
      setTimeout(() => toast.remove(), 400);
    }, 4000);
  });
})();
