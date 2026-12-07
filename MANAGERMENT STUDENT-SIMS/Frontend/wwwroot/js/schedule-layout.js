(() => {
  const knownCourses = { IT1010: 205, IT2125: 170, IT3030: 215, CS2004: 265, WEB3010: 135, SE4001: 30, INT3306: 325 };
  const hash = text => {
    let value = 2166136261;
    for (const char of text.toUpperCase()) {
      value ^= char.charCodeAt(0);
      value = Math.imul(value, 16777619);
    }
    return value >>> 0;
  };
  window.simsCourseHue = code => knownCourses[code.toUpperCase()] ?? hash(code) % 360;

  document.querySelectorAll('.week-grid').forEach(grid => {
    if (grid.dataset.layout === 'lanes') return;
    const periodHeight = 150;
    const periodCount = grid.querySelectorAll('.period').length;
    const cells = new Map();
    for (const event of [...grid.querySelectorAll('.class-event')]) {
      const code = (event.dataset.courseCode || '').trim().toUpperCase();
      const hue = String(window.simsCourseHue(code));
      const title = [event.dataset.code, event.dataset.course, event.dataset.time, event.dataset.room, event.dataset.faculty].filter(Boolean).join(' · ');
      const day = Number(event.dataset.day);
      const start = Number(event.dataset.start);
      const end = Number(event.dataset.end);
      if (!Number.isInteger(day) || day < 2 || day > 8 || !Number.isInteger(start) || start < 1 || !Number.isInteger(end) || end < start) continue;
      for (let period = start; period <= Math.min(end, periodCount); period++) {
        const tile = period === start ? event : event.cloneNode(true);
        if (tile !== event) {
          tile.removeAttribute('data-class-detail');
          tile.addEventListener('click', () => event.click());
          grid.appendChild(tile);
        }
        tile.classList.add('is-period-tile');
        tile.style.setProperty('--event-hue', hue);
        tile.style.gridColumn = String(day);
        tile.style.gridRow = String(period + 1);
        tile.title = title;
        const key = `${day}:${period}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(tile);
      }
    }
    const rowHeights = Array.from({ length: periodCount }, () => periodHeight);
    for (const [key, tiles] of cells) {
      const period = Number(key.split(':')[1]);
      rowHeights[period - 1] = Math.max(rowHeights[period - 1], tiles.length * periodHeight);
      tiles.sort((a, b) => (a.dataset.code || '').localeCompare(b.dataset.code || '', 'vi'));
      tiles.forEach((tile, index) => { tile.style.top = `${index * periodHeight + 11}px`; });
    }
    grid.style.gridTemplateRows = `58px ${rowHeights.map(height => `${height}px`).join(' ')}`;
  });
})();
