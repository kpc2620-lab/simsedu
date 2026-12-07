// Bảng dữ liệu → dạng thẻ trên điện thoại (dùng chung mọi trang).
// Chỉ gắn nhãn cột (data-label) cho từng ô and class "sims-stack"; CSS below 768px mới đổi cách hiển thị.
// No đổi dữ liệu, thứ tự, liên kết hay nút trong bảng. Bỏ qua các bảng nhập liệu theo cột
// (nhập points, points danh, ma trận phân quyền) – các bảng này vẫn cuộn ngang để giữ thao tác theo cột.
(() => {
  const skip = '.grade-table, .attendance-table, .permission-table-wrap table, .week-grid, [data-no-stack]';
  const label = cell => (cell?.innerText || cell?.textContent || '').replace(/\s+/g, ' ').trim();

  const stack = table => {
    if (table.matches(skip)) return;
    const headRows = table.tHead ? [...table.tHead.rows] : [];
    const head = headRows[headRows.length - 1];
    if (!head || head.cells.length < 2) return;
    // Nhãn theo vị trí cột thật (tính cả colspan của ô tiêu đề).
    const labels = [];
    for (const th of head.cells) for (let i = 0; i < (th.colSpan || 1); i++) labels.push(label(th));
    for (const body of table.tBodies) {
      for (const row of body.rows) {
        let col = 0;
        for (const cell of row.cells) {
          if (cell.colSpan > 1 && row.cells.length === 1) { cell.classList.add('sims-stack__full'); col += cell.colSpan; continue; }
          const text = labels[col] ?? '';
          if (text) cell.dataset.label = text; else cell.classList.add('sims-stack__nolabel');
          if (cell.querySelector('input[type="checkbox"]') && !text) cell.classList.add('sims-stack__select');
          col += cell.colSpan || 1;
        }
      }
    }
    table.classList.add('sims-stack');
  };

  const run = root => root.querySelectorAll('.sims-content table').forEach(stack);
  run(document);
  // Bảng được vẽ lại bằng JS (lọc, phân trang, cập nhật trực tiếp) vẫn được gắn nhãn.
  const content = document.querySelector('.sims-content');
  let pending = false;
  if (content) new MutationObserver(() => {
    if (pending) return;
    pending = true;
    requestAnimationFrame(() => { pending = false; run(document); });
  }).observe(content, { childList: true, subtree: true });
})();
