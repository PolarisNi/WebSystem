/* ==========================================================================
   答题交卷、跳题确认与倒计时自动提交逻辑
   ========================================================================== */
(() => {
    const form = document.getElementById("quiz-form");
    const optionInputs = Array.from(document.querySelectorAll(".quiz-option input"));
    const progressBar = document.querySelector("[data-quiz-progress]");
    const progressFill = document.querySelector("[data-quiz-progress-fill]");
    const answeredEl = document.querySelector("[data-answered-count]");
    const answeredPillEl = document.querySelector("[data-answered-pill]");
    const remainingEl = document.querySelector("[data-remaining-count]");
    const navButtons = Array.from(document.querySelectorAll("[data-quiz-num]"));
    const currentNavBtn = navButtons.find((btn) => btn.classList.contains("current"));
    const nextBtn = document.querySelector("[data-quiz-next]");
    const submitBtns = Array.from(document.querySelectorAll("[data-quiz-submit]"));
    const modal = document.querySelector("[data-quiz-modal]");
    const modalTitle = document.querySelector("[data-quiz-modal-title]");
    const modalDesc = document.querySelector("[data-quiz-modal-desc]");
    const modalCancel = document.querySelector("[data-quiz-modal-cancel]");
    const confirmSkipBtn = document.querySelector("[data-quiz-confirm-skip]");
    const confirmSubmitBtn = document.querySelector("[data-quiz-confirm-submit]");
    const closeBtns = Array.from(document.querySelectorAll("[data-quiz-modal-close]"));

    const total = Number(progressBar?.getAttribute("data-total") || "0");
    const otherAnswered = Number(progressBar?.getAttribute("data-other-answered") || "0");
    let autoSubmitting = false;

    const hasCurrentAnswer = () => optionInputs.some((input) => input.checked);

    const closeModal = () => {
        if (!modal) {
            return;
        }
        modal.hidden = true;
    };

    const openModal = (mode, title, desc, cancelLabel) => {
        if (!modal) {
            return;
        }
        if (modalTitle) {
            modalTitle.textContent = title;
        }
        if (modalDesc) {
            modalDesc.textContent = desc;
        }
        if (modalCancel) {
            modalCancel.textContent = cancelLabel;
        }
        if (confirmSkipBtn) {
            confirmSkipBtn.hidden = mode !== "skip";
        }
        if (confirmSubmitBtn) {
            confirmSubmitBtn.hidden = mode !== "submit";
        }
        modal.hidden = false;
        modalCancel?.focus();
    };

    /* 同步当前题作答状态及顶部进度条 */
    const syncProgress = () => {
        const currentAnswered = hasCurrentAnswer();
        if (total > 0 && answeredEl && remainingEl) {
            const answered = otherAnswered + (currentAnswered ? 1 : 0);
            const remaining = Math.max(0, total - answered);
            answeredEl.textContent = String(answered);
            remainingEl.textContent = String(remaining);
            if (answeredPillEl) {
                answeredPillEl.textContent = String(answered);
            }
            if (progressFill) {
                const pct = Math.round((answered * 100) / total);
                progressFill.style.width = `${pct}%`;
            }
        }

        if (currentNavBtn) {
            currentNavBtn.classList.toggle("answered", currentAnswered);
            const num = currentNavBtn.getAttribute("data-quiz-num") || "";
            currentNavBtn.title = `第 ${num} 题${currentAnswered ? "（已答）" : "（未答）"}`;
        }

        if (currentAnswered) {
            closeModal();
        }
    };

    const syncOption = (input) => {
        if (input.type === "radio") {
            document.querySelectorAll(`input[name="${input.name}"]`).forEach((other) => {
                other.closest(".quiz-option")?.classList.toggle("selected", other.checked);
            });
        } else {
            input.closest(".quiz-option")?.classList.toggle("selected", input.checked);
        }

        syncProgress();
    };

    optionInputs.forEach((input) => {
        input.addEventListener("change", () => syncOption(input));
    });

    const getUnansweredNumbers = () => {
        const numbers = [];
        navButtons.forEach((btn) => {
            const isCurrent = btn.classList.contains("current");
            const answered = isCurrent ? hasCurrentAnswer() : btn.classList.contains("answered");
            if (!answered) {
                const number = Number(btn.getAttribute("data-quiz-num"));
                if (!Number.isNaN(number) && number > 0) {
                    numbers.push(number);
                }
            }
        });
        return numbers;
    };

    nextBtn?.addEventListener("click", (event) => {
        if (hasCurrentAnswer()) {
            return;
        }

        event.preventDefault();
        openModal(
            "skip",
            "本题尚未作答",
            "跳过后可随时通过顶部题号导航返回补答，确定进入下一题吗？",
            "留在当前题");
    });

    submitBtns.forEach((btn) => {
        btn.addEventListener("click", (event) => {
            if (autoSubmitting) {
                return;
            }

            const unanswered = getUnansweredNumbers();
            if (unanswered.length === 0) {
                return;
            }

            event.preventDefault();
            const preview = unanswered.length <= 8
                ? unanswered.join("、")
                : `${unanswered.slice(0, 8).join("、")} 等`;
            openModal(
                "submit",
                `还有 ${unanswered.length} 题尚未作答`,
                `未作答题号：第 ${preview} 题。未作答题目按 0 分计入，确认现在交卷吗？`,
                "返回补答");
        });
    });

    closeBtns.forEach((btn) => {
        btn.addEventListener("click", closeModal);
    });

    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape" && modal && !modal.hidden) {
            closeModal();
        }
    });

    syncProgress();

    /* 考试截止时间倒计时，归零后自动触发交卷 */
    const timer = document.querySelector("[data-quiz-deadline]");
    if (!timer || !form) {
        return;
    }

    const deadline = Number(timer.getAttribute("data-quiz-deadline"));
    let submitted = false;
    const paint = () => {
        const left = Math.max(0, Math.floor((deadline - Date.now()) / 1000));
        const minutes = Math.floor(left / 60);
        const seconds = left % 60;
        timer.textContent = `${minutes}:${String(seconds).padStart(2, "0")}`;
        timer.classList.toggle("is-warn", left > 0 && left <= 300 && left > 60);
        timer.classList.toggle("is-urgent", left > 0 && left <= 60);
        if (left > 0) {
            window.setTimeout(paint, 250);
            return;
        }

        if (submitted) {
            return;
        }

        submitted = true;
        autoSubmitting = true;
        const submit = form.querySelector("[data-quiz-confirm-submit]") || form.querySelector("[data-quiz-submit]");
        if (submit instanceof HTMLElement) {
            submit.click();
        } else {
            form.submit();
        }
    };

    paint();
})();
