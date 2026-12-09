// Auto-fade TempData toast banners after 6 seconds
document.addEventListener("DOMContentLoaded", () => {
    document.querySelectorAll(".uc-toast").forEach(el => {
        setTimeout(() => {
            el.style.transition = "opacity 0.4s ease";
            el.style.opacity = "0";
            setTimeout(() => el.remove(), 420);
        }, 6000);
    });

    // Animate seat progress bars cleanly on load
    document.querySelectorAll(".uc-bar-fill[data-pct]").forEach(bar => {
        const pct = bar.getAttribute("data-pct");
        requestAnimationFrame(() => { bar.style.width = pct + "%"; });
    });

    // Drag & drop + 5MB client check for Prerequisite Evidence Upload
    const drop = document.getElementById("evidenceDropzone");
    const input = document.getElementById("evidenceFileInput");
    const label = document.getElementById("evidenceFileName");
    if (drop && input && label) {
        drop.addEventListener("click", () => input.click());
        drop.addEventListener("dragover", e => { e.preventDefault(); drop.classList.add("dragover"); });
        drop.addEventListener("dragleave", () => drop.classList.remove("dragover"));
        drop.addEventListener("drop", e => {
            e.preventDefault();
            drop.classList.remove("dragover");
            if (e.dataTransfer.files.length) {
                input.files = e.dataTransfer.files;
                validateFile(input.files[0]);
            }
        });
        input.addEventListener("change", () => {
            if (input.files.length) validateFile(input.files[0]);
        });
        function validateFile(file) {
            const allowed = [".pdf", ".jpg", ".jpeg", ".png"];
            const ext = file.name.substring(file.name.lastIndexOf(".")).toLowerCase();
            if (!allowed.includes(ext)) {
                label.textContent = "Invalid file type. Allowed: PDF, JPG, PNG.";
                label.style.color = "#DC2626";
                input.value = "";
                return;
            }
            if (file.size > 5 * 1024 * 1024) {
                label.textContent = "File exceeds 5 MB limit.";
                label.style.color = "#DC2626";
                input.value = "";
                return;
            }
            label.textContent = `Selected: ${file.name} (${(file.size / 1024).toFixed(0)} KB)`;
            label.style.color = "#166534";
        }
    }

    // Immediate logout detection in open browser tabs if an admin deactivates the signed-in account.
    if (document.body?.dataset?.authenticated === "true") {
        let checkingSession = false;
        const verifySessionActive = async () => {
            if (checkingSession) return;
            checkingSession = true;
            try {
                const resp = await fetch("/Account/SessionStatus", {
                    method: "GET",
                    credentials: "same-origin",
                    headers: {
                        "Accept": "application/json",
                        "X-Requested-With": "XMLHttpRequest"
                    }
                });
                if (resp.status === 401) {
                    let target = "/Account/Login?deactivated=true";
                    try {
                        const data = await resp.json();
                        if (data && data.redirectUrl) target = data.redirectUrl;
                    } catch (_) { }
                    window.location.replace(target);
                }
            } catch (_) {
                // Ignore transient network errors; next request will still enforce auth server-side.
            } finally {
                checkingSession = false;
            }
        };

        setInterval(verifySessionActive, 10000);
        document.addEventListener("visibilitychange", () => {
            if (document.visibilityState === "visible") verifySessionActive();
        });
    }
});