(() => {
  const dialog = document.getElementById("studentDialog");
  const form = document.getElementById("studentForm");
  if (!dialog || !form) return;

  const fields = {
    id: document.getElementById("studentId"), code: document.getElementById("studentCode"),
    name: document.getElementById("studentName"), birth: document.getElementById("studentBirth"),
    gender: document.getElementById("studentGender"), email: document.getElementById("studentEmail"),
    phone: document.getElementById("studentPhone"), major: document.getElementById("studentMajor"),
    cohort: document.getElementById("studentCohort"),
    status: document.getElementById("studentStatus"), username: document.getElementById("studentUsername"),
    password: document.getElementById("studentPassword")
  };
  const accountSection = document.querySelector("[data-account-section]");
  const studentCodes = JSON.parse(document.getElementById("studentCodesData")?.textContent || "[]");
  const nextStudentCode = cohort => {
    const digits = (cohort || "").replace(/\D/g, "");
    const year = digits.length >= 4 ? digits.slice(0, 4) : digits.length === 2 ? `20${digits}` : new Date().getFullYear().toString();
    const prefix = `SV${year}`;
    const next = Math.max(0, ...studentCodes.filter(code => code.toUpperCase().startsWith(prefix)).map(code => Number.parseInt(code.slice(prefix.length), 10) || 0)) + 1;
    return `${prefix}${next.toString().padStart(3, "0")}`;
  };
  const refreshStudentCode = () => {
    const oldCode = fields.code.value;
    const newCode = nextStudentCode(fields.cohort.value);
    fields.code.value = newCode;
    // Preview only: the server regenerates the code and always uses it as the username.
    fields.username.value = newCode;
  };
  const setAccountMode = enabled => {
    accountSection.hidden = !enabled;
    fields.username.disabled = !enabled; fields.password.disabled = !enabled;
    fields.password.required = enabled;
  };

  document.querySelector("[data-student-create]")?.addEventListener("click", () => {
    form.reset(); fields.id.value = ""; fields.status.value = "Studying";
    // Default to this year's cohort (e.g. K26); the field is free text with suggestions.
    fields.cohort.value = `K${String(new Date().getFullYear() % 100).padStart(2, "0")}`;
    setAccountMode(true); refreshStudentCode();
    const setPassword = document.querySelector("[data-set-password]");
    if (setPassword) { setPassword.hidden = true; setPassword.reset(); }
    form.action = "/Admin/Students/Create";
    document.getElementById("studentDialogTitle").textContent = "Add new student";
    dialog.showModal();
  });

  document.querySelectorAll("[data-student-edit]").forEach(button => button.addEventListener("click", () => {
    ["id", "code", "name", "birth", "gender", "email", "phone", "major", "cohort", "status"].forEach(key => fields[key].value = button.dataset[key] || "");
    // Records saved with English gender words (after the UI translation) still select the right option.
    const genderKey = { male: "Nam", female: "Nữ", other: "Khác" }[(button.dataset.gender || "").trim().toLowerCase()];
    if (genderKey) fields.gender.value = genderKey;
    setAccountMode(false);
    const setPassword = document.querySelector("[data-set-password]");
    if (setPassword) { setPassword.reset(); setPassword.hidden = false; setPassword.querySelector("[data-set-password-code]").value = button.dataset.code || ""; }
    form.action = "/Admin/Students/Edit";
    document.getElementById("studentDialogTitle").textContent = `Update ${button.dataset.code}`;
    dialog.showModal();
  }));

  ["change", "input"].forEach(type => fields.cohort.addEventListener(type, () => { if (!fields.id.value) refreshStudentCode(); }));
  document.querySelector("[data-password-generate]")?.addEventListener("click", () => {
    const chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
    const bytes = crypto.getRandomValues(new Uint8Array(12));
    fields.password.value = [...bytes].map(value => chars[value % chars.length]).join("");
    fields.password.type = "text";
    document.querySelector("[data-password-toggle]").textContent = "Hide";
  });
  document.querySelector("[data-password-toggle]")?.addEventListener("click", event => {
    fields.password.type = fields.password.type === "password" ? "text" : "password";
    event.currentTarget.textContent = fields.password.type === "password" ? "Show" : "Hide";
  });

  document.querySelectorAll("[data-dialog-close]").forEach(button => button.addEventListener("click", () => dialog.close()));
  dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
  document.querySelectorAll("[data-delete-form]").forEach(deleteForm => deleteForm.addEventListener("submit", event => {
    if (!window.confirm(`Delete student profile ${deleteForm.dataset.studentName}? This action cannot be undone.`)) event.preventDefault();
  }));

  const selectAll = document.querySelector("[data-select-all]");
  const rowChecks = [...document.querySelectorAll("[data-row-select]")];
  const bulkBar = document.querySelector("[data-bulk-bar]");
  const selectedCount = document.querySelector("[data-selected-count]");
  const refreshSelection = () => {
    const count = rowChecks.filter(item => item.checked).length;
    if (selectedCount) selectedCount.textContent = count;
    if (bulkBar) bulkBar.hidden = count === 0;
    if (selectAll) {
      selectAll.checked = count > 0 && count === rowChecks.length;
      selectAll.indeterminate = count > 0 && count < rowChecks.length;
    }
    rowChecks.forEach(item => item.closest("tr")?.classList.toggle("is-selected", item.checked));
  };
  selectAll?.addEventListener("change", () => { rowChecks.forEach(item => item.checked = selectAll.checked); refreshSelection(); });
  rowChecks.forEach(item => item.addEventListener("change", refreshSelection));
  document.querySelector("[data-clear-selection]")?.addEventListener("click", () => { rowChecks.forEach(item => item.checked = false); refreshSelection(); });
})();
