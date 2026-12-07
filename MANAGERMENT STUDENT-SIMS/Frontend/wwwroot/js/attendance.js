(() => {
  const form = document.getElementById("attendanceForm");
  if (!form) return;
  const radios = [...form.querySelectorAll('input[type="radio"][name$=".Status"]')];
  const refreshStats = () => {
    const checked = radios.filter(item => item.checked).map(item => item.value);
    const present = checked.filter(value => value === "Present").length;
    const late = checked.filter(value => value === "Late").length;
    const absent = checked.filter(value => value === "Absent" || value === "Excused").length;
    document.querySelector("[data-stat-present]").textContent = present;
    document.querySelector("[data-stat-late]").textContent = late;
    document.querySelector("[data-stat-absent]").textContent = absent;
    document.querySelector("[data-stat-rate]").textContent = checked.length ? (((present + late) * 100) / checked.length).toFixed(1).replace(".0", "") : "0";
  };
  radios.forEach(item => item.addEventListener("change", refreshStats));
  document.querySelector("[data-mark-all]")?.addEventListener("click", () => {
    form.querySelectorAll('input[type="radio"][value="Present"]:not(:disabled)').forEach(item => { item.checked = true; });
    refreshStats();
  });
  form.querySelector('button[value="true"]')?.addEventListener("click", event => {
    if (!window.confirm("Finalize this session? Attendance cannot be edited after finalizing.")) event.preventDefault();
  });
  const live = document.querySelector("[data-attendance-live]");
  const countdown = document.querySelector("[data-attendance-countdown]");
  if (live && countdown) {
    const tick = () => {
      const seconds = Math.max(0, Math.ceil((new Date(countdown.dataset.expires).getTime() - Date.now()) / 1000));
      countdown.textContent = `${String(Math.floor(seconds / 60)).padStart(2, "0")}:${String(seconds % 60).padStart(2, "0")}`;
    };
    tick();
    setInterval(tick, 1000);
    setInterval(async () => {
      try {
        const response = await fetch(live.dataset.statusUrl, { cache: "no-store" });
        if (!response.ok) return;
        const data = await response.json();
        if (!data.isOpen) { window.location.reload(); return; }
        document.querySelector("[data-self-count]").textContent = data.entries.length;
        for (const entry of data.entries) {
          const row = form.querySelector(`[data-enrollment-id="${entry.enrollmentId}"]`);
          if (!row) continue;
          const source = row.querySelector("[data-attendance-source]");
          if (source.textContent !== "Not recorded") continue;
          const radio = row.querySelector(`input[type="radio"][value="${entry.status}"]`);
          if (radio) radio.checked = true;
          source.textContent = "Self check-in";
        }
        refreshStats();
      } catch { /* Next poll will retry. */ }
    }, 10000);
  }
})();
