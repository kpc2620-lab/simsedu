// Schedule week dạng danh sách theo ngày cho điện thoại (dùng chung Admin / Lecturer / Student).
// Dựng from chính các ô lớp đang có trong .week-grid (data-day, data-start, data-end, data-room...),
// không gọi server and không đổi dữ liệu. Trên màn ≥768px phần này bị ẩn bằng CSS, lưới week giữ nguyên.
(() => {
  const grid = document.querySelector('.week-grid');
  if (!grid) return;

  const escape = value => String(value ?? '').replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[ch]);
  const svg = path => `<svg class="sims-glyph" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${path}</svg>`;
  const icons = {
    room: svg('<path d="M3 11 12 4l9 7"/><path d="M5 10v10h14V10"/>'),
    person: svg('<circle cx="12" cy="8" r="4"/><path d="M4 21c0-4 4-6 8-6s8 2 8 6"/>'),
    clock: svg('<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>')
  };

  // Giờ của từng periods lấy from cột "Tiết / Giờ" của lưới (vd. "07:00–07:50").
  const periodTimes = [...grid.querySelectorAll('.period')].map(p => {
    const text = p.querySelector('span')?.textContent ?? '';
    const [from, to] = text.split(/[–-]/).map(x => x.trim());
    return { from, to };
  });

  // Ngày trong week lấy from tiêu đề cột ("Monday" + "09/11"). Cột 2..8 = Monday..Sunday.
  const days = [...grid.querySelectorAll('.day-head')].map((head, index) => ({
    day: index + 2,
    name: head.querySelector('strong')?.textContent.trim() ?? '',
    date: head.querySelector('span')?.textContent.trim() ?? '',
    today: head.classList.contains('is-today'),
    sessions: []
  }));
  if (days.length === 0) return;

  // Chỉ lấy ô gốc (ô nhân bản theo từng periods do schedule-layout.js tạo none data-class-detail).
  for (const event of grid.querySelectorAll('.class-event[data-class-detail]')) {
    const day = Number(event.dataset.day);
    const start = Number(event.dataset.start);
    const end = Number(event.dataset.end || event.dataset.start);
    const target = days.find(d => d.day === day);
    if (!target || !Number.isInteger(start)) continue;
    target.sessions.push({ event, start, end });
  }

  // Narrow phone columns (~43px) only fit three letters: "Monday" -> "Mon". Full English names used to break
  // mid-word ("Monda|y"). Vietnamese headings ("Thứ 2", "Chủ nhật") and "Day N" keep their short forms.
  const englishShort = { monday: 'Mon', tuesday: 'Tue', wednesday: 'Wed', thursday: 'Thu', friday: 'Fri', saturday: 'Sat', sunday: 'Sun' };
  const shortDay = name => {
    const key = (name || '').trim().toLowerCase();
    if (englishShort[key]) return englishShort[key];
    return (name || '').replace(/^(Day|Thứ)\s*/i, 'T').replace(/^Chủ nhật$/i, 'CN');
  };
  const strip = days.map(d => `
    <button type="button" class="agenda-strip__day${d.today ? ' is-today' : ''}" data-agenda-jump="${d.day}" aria-label="${escape(d.name)} ${escape(d.date)}${d.sessions.length ? `, ${d.sessions.length} sessions` : ', no schedule'}">
      <span>${escape(shortDay(d.name))}</span><strong>${escape(d.date.split('/')[0])}</strong>${d.sessions.length ? '<i aria-hidden="true"></i>' : ''}
    </button>`).join('');

  const list = days.map(d => {
    const sessions = d.sessions.sort((a, b) => a.start - b.start || (a.event.dataset.code || '').localeCompare(b.event.dataset.code || '', 'vi'));
    const body = sessions.length === 0
      ? '<p class="agenda-day__empty">No classes</p>'
      : sessions.map(({ event, start, end }, index) => {
          const from = periodTimes[start - 1]?.from ?? '';
          const to = periodTimes[end - 1]?.to ?? '';
          const [code, ...nameParts] = (event.dataset.course || '').split(' · ');
          const hue = event.style.getPropertyValue('--event-hue') || (window.simsCourseHue ? window.simsCourseHue(event.dataset.courseCode || '') : 220);
          return `
            <button type="button" class="agenda-session${event.classList.contains('event-conflict') ? ' is-conflict' : ''}" style="--event-hue:${escape(hue)}" data-agenda-session="${index}" data-agenda-day="${d.day}">
              <span class="agenda-session__time">
                <b>Period ${start}${end > start ? '–' + end : ''}</b>
                <span>${escape(from)}</span><span>${escape(to)}</span>
              </span>
              <span class="agenda-session__info">
                <strong>${escape(code)}${nameParts.length ? ' · ' + escape(nameParts.join(' · ')) : ''}</strong>
                <span>${icons.room} Room ${escape(event.dataset.room)}</span>
                ${event.dataset.faculty ? `<span>${icons.person} ${escape(event.dataset.faculty)}</span>` : ''}
                <small>Class ${escape(event.dataset.code)}</small>
              </span>
            </button>`;
        }).join('');
    return `
      <section class="agenda-day${d.today ? ' is-today' : ''}${sessions.length === 0 ? ' is-empty' : ''}" id="agenda-day-${d.day}" aria-label="${escape(d.name)} ${escape(d.date)}">
        <header class="agenda-day__date"><strong>${escape(d.date)}</strong><span>${escape(shortDay(d.name))}</span></header>
        <div class="agenda-day__sessions">${body}</div>
      </section>`;
  }).join('');

  const agenda = document.createElement('div');
  agenda.className = 'schedule-agenda';
  agenda.setAttribute('aria-label', 'Schedule by day');
  agenda.innerHTML = `<nav class="agenda-strip" aria-label="Choose a day of the week">${strip}</nav><div class="agenda-list">${list}</div>`;
  grid.parentElement.insertBefore(agenda, grid);

  // Bấm một sessions → mở đúng panel chi periods đang có (giống bấm ô trên lưới).
  agenda.addEventListener('click', e => {
    const session = e.target.closest('[data-agenda-session]');
    if (session) {
      const day = days.find(d => d.day === Number(session.dataset.agendaDay));
      day?.sessions[Number(session.dataset.agendaSession)]?.event.click();
      return;
    }
    const jump = e.target.closest('[data-agenda-jump]');
    if (jump) {
      const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
      document.getElementById(`agenda-day-${jump.dataset.agendaJump}`)?.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'start' });
    }
  });
})();
