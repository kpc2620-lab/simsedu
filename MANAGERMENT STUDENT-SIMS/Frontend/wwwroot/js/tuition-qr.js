// Tuition payment by bank QR (demo): the Payment button opens the QR popup, tells the server the student started
// paying, then asks every 3 seconds whether the transfer was received. When it is, the page shows success and reloads.
(function () {
    const script = document.currentScript;
    const dialog = document.getElementById("tuition-qr");
    if (!dialog || !script) return;
    const startUrl = script.dataset.startUrl;
    const statusUrl = script.dataset.statusUrl;
    const statusBox = dialog.querySelector("[data-qr-status]");
    const token = dialog.querySelector("#tuition-qr-token input[name='__RequestVerificationToken']")?.value ?? "";
    let timer = null;
    let semester = "";

    function setStatus(html, kind) {
        statusBox.innerHTML = html;
        statusBox.className = "tuition-qr-status" + (kind ? " tuition-qr-status--" + kind : "");
    }

    function stop() {
        if (timer) clearInterval(timer);
        timer = null;
    }

    async function check() {
        try {
            const response = await fetch(statusUrl + "?semesterName=" + encodeURIComponent(semester), { headers: { "Accept": "application/json" } });
            if (!response.ok) return;
            const data = await response.json();
            if (data.status === "paid") {
                stop();
                setStatus("✓ Payment received. Thank you!", "success");
                setTimeout(() => window.location.reload(), 1800);
            } else if (data.status === "error") {
                stop();
                setStatus(data.message || "The payment could not be recorded.", "error");
            }
        } catch {
            // Network hiccup: try again on the next tick.
        }
    }

    document.querySelectorAll("[data-qr-open]").forEach(button => button.addEventListener("click", async () => {
        semester = button.dataset.semester;
        dialog.querySelector("[data-qr-amount]").textContent = button.dataset.amount;
        dialog.querySelector("[data-qr-content]").textContent = button.dataset.content;
        setStatus('<span class="tuition-qr-spinner" aria-hidden="true"></span> Waiting for the transfer…');
        dialog.showModal();
        const body = new URLSearchParams({ semesterName: semester, __RequestVerificationToken: token });
        const response = await fetch(startUrl, { method: "POST", body, headers: { "RequestVerificationToken": token } });
        if (!response.ok) { setStatus("Could not start the payment. Please reload the page.", "error"); return; }
        stop();
        timer = setInterval(check, 3000);
    }));

    dialog.querySelector("[data-qr-close]").addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", stop);
})();
