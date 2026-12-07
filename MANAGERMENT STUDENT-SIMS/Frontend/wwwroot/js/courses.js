(() => {
  const dialog = document.getElementById("courseDialog");
  const form = document.getElementById("courseForm");
  if (!dialog || !form) return;
  const fields = { originalCode: document.getElementById("courseOriginalCode"), code: document.getElementById("courseCode"), namevi: document.getElementById("courseNameVi"), nameen: document.getElementById("courseNameEn"), credits: document.getElementById("courseCredits"), attendance: document.getElementById("courseAttendance"), practical: document.getElementById("coursePractical"), midterm: document.getElementById("courseMidterm"), final: document.getElementById("courseFinal") };
  const fieldError = document.getElementById("coursePrerequisiteError");
  // Majors the course belongs to; prerequisites themselves are set per major in Major Management.
  const majorBoxes = [...form.querySelectorAll("[data-course-major]")];
  const setMajors = codes => {
    const wanted = new Set(codes.map(code => code.trim().toUpperCase()).filter(Boolean));
    majorBoxes.forEach(box => { box.checked = wanted.has(box.value.toUpperCase()); });
    if (fieldError) fieldError.textContent = "";
  };
  // Prerequisite select: hide the course itself and any course that already depends on it (would make a cycle).
  const prerequisite = document.getElementById("coursePrerequisite");
  const prerequisiteOptions = prerequisite ? [...prerequisite.options].filter(option => option.value) : [];
  const dependencies = new Map(prerequisiteOptions.map(option => [option.value.toUpperCase(),
    (option.dataset.prerequisites || "").split(/[;,|]/).map(code => code.trim().toUpperCase()).filter(Boolean)]));
  const reaches = (start, target, visited = new Set()) => {
    if (start === target) return true;
    if (visited.has(start)) return false;
    visited.add(start);
    return (dependencies.get(start) || []).some(next => reaches(next, target, visited));
  };
  const updatePrerequisites = () => {
    if (!prerequisite) return;
    const current = fields.code.value.trim().toUpperCase();
    const original = fields.originalCode.value.trim().toUpperCase();
    for (const option of prerequisiteOptions) {
      const code = option.value.toUpperCase();
      const forbidden = (current && (code === current || reaches(code, current))) || (original && (code === original || reaches(code, original)));
      option.hidden = forbidden; option.disabled = forbidden;
    }
    if (prerequisite.selectedOptions[0]?.disabled) prerequisite.value = "";
  };
  fields.code.addEventListener("input", updatePrerequisites);
  const weightFields =[fields.attendance, fields.practical, fields.midterm, fields.final];
  const updateTotal = () => { const total = weightFields.reduce((sum, item) => sum + Number(item.value || 0), 0); const target = document.querySelector("[data-weight-total]"); target.textContent = `${total}%`; target.classList.toggle("is-invalid", total !== 100); };
  document.querySelector("[data-course-create]")?.addEventListener("click", () => { form.reset(); fields.originalCode.value = ""; fields.code.value = ""; fields.namevi.value = ""; fields.nameen.value = ""; fields.credits.value = 3; fields.attendance.value = 10; fields.practical.value = 20; fields.midterm.value = 20; fields.final.value = 50; setMajors([]); if (prerequisite) prerequisite.value = ""; updatePrerequisites(); form.action = "/Admin/Courses/Create"; document.getElementById("courseDialogTitle").textContent = "Add course"; updateTotal(); dialog.showModal(); });
  document.querySelectorAll("[data-course-edit]").forEach(button => button.addEventListener("click", () => { Object.keys(fields).forEach(key => fields[key].value = button.dataset[key] || ""); fields.originalCode.value = button.dataset.code; setMajors((button.dataset.majors || "").split(";")); updatePrerequisites(); if (prerequisite) { prerequisite.value = (button.dataset.prerequisite || "").split(/[;,|]/)[0].trim(); if (prerequisite.selectedOptions[0]?.disabled) prerequisite.value = ""; } form.action = "/Admin/Courses/Edit"; document.getElementById("courseDialogTitle").textContent = `Update ${button.dataset.code}`; updateTotal(); dialog.showModal(); }));
  if (form.dataset.openOnError === "true") { updateTotal(); dialog.showModal(); }
  weightFields.forEach(item => item.addEventListener("input", updateTotal));
  document.querySelectorAll("[data-course-close]").forEach(button => button.addEventListener("click", () => dialog.close()));
  document.querySelectorAll("[data-course-delete]").forEach(deleteForm => deleteForm.addEventListener("submit", event => { if (!window.confirm(`Delete course ${deleteForm.dataset.courseName}? This action cannot be undone.`)) event.preventDefault(); }));
})();
