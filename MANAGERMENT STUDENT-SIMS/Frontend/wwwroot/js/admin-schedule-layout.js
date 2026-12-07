(() => {
  const grid = document.querySelector('.admin-week-grid[data-layout="lanes"]');
  const search = document.getElementById('schedule-search');
  const room = document.querySelector('.admin-schedule-filters select[name="room"]');
  for (const button of document.querySelectorAll('[data-schedule-mode]')) {
    button.addEventListener('click', () => {
      document.querySelectorAll('[data-schedule-mode]').forEach(item => item.classList.toggle('is-active', item === button));
      const mode = button.dataset.scheduleMode;
      if (mode === 'room') { room?.focus(); return; }
      if (!search) return;
      search.dataset.kindFilter = mode;
      search.placeholder = mode === 'class' ? 'Enter class code...' : mode === 'student' ? 'Enter student ID or name...' : 'Enter lecturer code or name...';
      search.focus();
    });
  }
  if (!grid) return;

  const byDay = new Map();
  for (const event of grid.querySelectorAll('.class-event')) {
    const day = Number(event.dataset.day);
    const start = Number(event.dataset.start);
    const end = Number(event.dataset.end);
    if (day < 2 || day > 8 || start < 1 || end < start) continue;
    event.style.setProperty('--event-hue', String(window.simsCourseHue(event.dataset.courseCode || '')));
    event.title = [event.dataset.code, event.dataset.course, event.dataset.faculty, event.dataset.room, event.dataset.time].filter(Boolean).join(' · ');
    event.classList.toggle('is-short', start === end);
    if (!byDay.has(day)) byDay.set(day, []);
    byDay.get(day).push({ event, day, start, end });
  }

  const openMore = (hidden, day) => {
    const dialog = document.createElement('dialog');
    dialog.className = 'admin-schedule-overflow';
    const heading = document.createElement('h2');
    heading.textContent = `Other classes · Day ${day}`;
    const close = document.createElement('button');
    close.type = 'button';
    close.textContent = 'Close';
    close.addEventListener('click', () => dialog.close());
    dialog.append(heading, close);
    for (const item of hidden) {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = `${item.event.dataset.code} · ${item.event.dataset.course} · Period ${item.start}–${item.end} · ${item.event.dataset.room}`;
      button.addEventListener('click', () => { dialog.close(); item.event.click(); });
      dialog.append(button);
    }
    dialog.addEventListener('close', () => dialog.remove(), { once: true });
    document.body.append(dialog);
    dialog.showModal();
  };

  for (const [day, events] of byDay) {
    events.sort((a, b) => a.start - b.start || a.end - b.end || a.event.dataset.code.localeCompare(b.event.dataset.code));
    let group = [];
    let groupEnd = -1;
    const placeGroup = () => {
      if (!group.length) return;
      const laneEnds = [];
      for (const item of group) {
        let lane = laneEnds.findIndex(end => end < item.start);
        if (lane < 0) lane = laneEnds.length;
        laneEnds[lane] = item.end;
        item.lane = lane;
      }
      const visibleLanes = Math.min(laneEnds.length, 3);
      const hidden = group.filter(item => item.lane >= 3);
      for (const item of group) {
        if (item.lane >= 3) {
          item.event.style.display = 'none';
          continue;
        }
        item.event.style.setProperty('--event-width', `${100 / visibleLanes}%`);
        item.event.style.setProperty('--event-offset', `${100 * item.lane / visibleLanes}%`);
      }
      if (hidden.length) {
        const more = document.createElement('button');
        more.type = 'button';
        more.className = 'admin-schedule-more';
        more.textContent = `+${hidden.length} classes`;
        more.style.gridColumn = String(day);
        more.style.gridRow = String(Math.min(...hidden.map(item => item.start)) + 1);
        more.style.setProperty('--event-width', `${100 / visibleLanes}%`);
        more.style.setProperty('--event-offset', `${100 * (visibleLanes - 1) / visibleLanes}%`);
        more.addEventListener('click', () => openMore(hidden, day));
        grid.append(more);
      }
    };
    for (const item of events) {
      if (group.length && item.start > groupEnd) {
        placeGroup();
        group = [];
        groupEnd = -1;
      }
      group.push(item);
      groupEnd = Math.max(groupEnd, item.end);
    }
    placeGroup();
  }

})();
