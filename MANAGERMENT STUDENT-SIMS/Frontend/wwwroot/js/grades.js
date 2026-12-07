(() => {
    const form = document.querySelector('#gradeForm');
    const inputs = [...document.querySelectorAll('.grade-score')];
    const validate = input => {
        const error = input.parentElement.querySelector('.grade-field-error');
        const raw = input.value.trim();
        const number = Number(raw);
        const invalid = raw !== '' && (!Number.isFinite(number) || number < 0 || number > 10);
        input.classList.toggle('is-invalid', invalid);
        if (error) error.textContent = invalid ? 'Enter 0–10' : '';
        return !invalid;
    };
    inputs.forEach(input => input.addEventListener('input', () => validate(input)));
    form?.addEventListener('submit', event => {
        if (!inputs.every(validate)) event.preventDefault();
    });

    const picker = document.querySelector('[data-grade-file]');
    const trigger = document.querySelector('[data-grade-import]');
    trigger?.addEventListener('click', () => picker?.click());
    picker?.addEventListener('change', () => {
        if (picker.files?.length) picker.closest('form')?.submit();
    });

    const rows = [...document.querySelectorAll('[data-grade-row]')];
    const search = document.querySelector('[data-grade-search]');
    const filters = [...document.querySelectorAll('[data-grade-filter]')];
    let activeFilter = 'all';
    const applyFilter = () => {
        const keyword = (search?.value || '').trim().toLocaleLowerCase('vi');
        rows.forEach(row => {
            const textMatch = !keyword || row.textContent.toLocaleLowerCase('vi').includes(keyword);
            const stateMatch = activeFilter === 'all'
                || (activeFilter === 'missing' && row.dataset.entered === 'false')
                || (activeFilter === 'failed' && row.dataset.failed === 'true');
            row.hidden = !(textMatch && stateMatch);
        });
    };
    search?.addEventListener('input', applyFilter);
    filters.forEach(button => button.addEventListener('click', () => {
        activeFilter = button.dataset.gradeFilter;
        filters.forEach(item => item.classList.toggle('is-active', item === button));
        applyFilter();
    }));
    document.querySelector('#lockForm')?.addEventListener('submit', event => {
        // Locking publishes immediately (there is no approval step): say so before the lecturer confirms.
        if (!window.confirm("Lock and publish this grade sheet?\n\nStudents will see these grades right away, and their CPA and credits will be updated. Only an administrator can unlock it.")) event.preventDefault();
    });
})();
