document.querySelectorAll("[data-material-form]").forEach(form => {
  const type = form.querySelector('[name="type"]');
  const file = form.querySelector('[name="file"]');
  const url = form.querySelector('[name="url"]');
  const sync = () => {
    const isFile = type.value === "File";
    file.disabled = !isFile;
    file.required = isFile && form.dataset.existingFile !== "true";
    url.disabled = isFile;
    url.required = !isFile;
  };
  type.addEventListener("change", sync);
  sync();
});
