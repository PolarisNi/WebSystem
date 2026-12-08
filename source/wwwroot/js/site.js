/* 密码输入框明文/密文切换 */
(() => {
  document.querySelectorAll("[data-password-toggle]").forEach(toggle => {
    const field = toggle.closest(".password-field");
    const input = field?.querySelector("[data-password-input]");
    if (!input) return;

    toggle.addEventListener("click", () => {
      const reveal = input.type === "password";
      const eye = toggle.querySelector("[data-eye]");
      const eyeOff = toggle.querySelector("[data-eye-off]");
      input.type = reveal ? "text" : "password";
      toggle.setAttribute("aria-label", reveal ? "隐藏密码" : "显示密码");
      toggle.setAttribute("aria-pressed", String(reveal));
      if (eye) eye.toggleAttribute("hidden", !reveal);
      if (eyeOff) eyeOff.toggleAttribute("hidden", reveal);
      input.focus();
    });
  });
})();

/* 左侧导航底部账号菜单弹窗交互 */
(() => {
  const trigger = document.querySelector("[data-account-trigger]");
  const popover = document.querySelector("[data-account-popover]");
  if (!trigger || !popover) return;

  trigger.addEventListener("click", event => {
    event.stopPropagation();
    const open = popover.classList.toggle("open");
    trigger.setAttribute("aria-expanded", String(open));
  });

  document.addEventListener("click", event => {
    if (!popover.contains(event.target) && !trigger.contains(event.target)) {
      popover.classList.remove("open");
      trigger.setAttribute("aria-expanded", "false");
    }
  });
})();

/* 表格协同邀请弹窗与成员权限管理菜单 */
(() => {
  const inviteMenus = [...document.querySelectorAll(".doc-invite-menu")];

  document.querySelectorAll(".doc-invite-panel").forEach(panel => {
    const details = panel.closest("details");
    const search = panel.querySelector("[data-doc-invite-search]");
    const users = [...panel.querySelectorAll("[data-doc-invite-user]")];
    const empty = panel.querySelector("[data-doc-invite-empty]");
    const filterTabs = [...panel.querySelectorAll("[data-doc-invite-filter]")];
    const deltaLabel = panel.querySelector("[data-doc-invite-delta]");
    const closeBtns = [...panel.querySelectorAll("[data-doc-invite-close]")];
    let activeTab = "all";

    const updateDelta = () => {
      if (!deltaLabel) return;
      let invited = 0;
      let revoked = 0;
      users.forEach(user => {
        if (user.dataset.locked === "true") return;
        const checkbox = user.querySelector("input[type='checkbox']");
        if (!(checkbox instanceof HTMLInputElement)) return;
        const initChecked = user.dataset.initialChecked === "true";
        if (checkbox.checked && !initChecked) invited += 1;
        if (!checkbox.checked && initChecked) revoked += 1;
        user.classList.toggle("invited", checkbox.checked);
        const roleBadge = user.querySelector("[data-doc-invite-role]");
        if (roleBadge) {
          roleBadge.textContent = checkbox.checked ? "可编辑" : "仅浏览";
          roleBadge.classList.toggle("is-editor", checkbox.checked);
          roleBadge.classList.toggle("is-viewer", !checkbox.checked);
        }
      });

      if (invited > 0 || revoked > 0) {
        const parts = [];
        if (invited > 0) parts.push(`+${invited} 邀请`);
        if (revoked > 0) parts.push(`-${revoked} 撤销`);
        deltaLabel.textContent = `待保存：${parts.join(" / ")}`;
        deltaLabel.classList.add("has-changes");
      } else {
        deltaLabel.textContent = "当前无权限变更";
        deltaLabel.classList.remove("has-changes");
      }
    };

    const applyFilter = () => {
      const query = (search?.value || "").trim().toLowerCase();
      let visibleCount = 0;

      users.forEach(user => {
        const checkbox = user.querySelector("input[type='checkbox']");
        const isChecked = checkbox instanceof HTMLInputElement ? checkbox.checked : false;
        const matchesTab = activeTab === "all" ||
          (activeTab === "edit" && isChecked) ||
          (activeTab === "view" && !isChecked);
        const text = (user.dataset.searchText || user.textContent || "").toLowerCase();
        const visible = matchesTab && (query.length === 0 || text.includes(query));
        user.hidden = !visible;
        if (visible) visibleCount += 1;
      });

      if (empty) {
        empty.hidden = visibleCount > 0;
      }
    };

    search?.addEventListener("input", applyFilter);
    filterTabs.forEach(tab => {
      tab.addEventListener("click", () => {
        activeTab = tab.dataset.docInviteFilter || "all";
        filterTabs.forEach(item => item.classList.toggle("is-active", item === tab));
        applyFilter();
      });
    });

    users.forEach(user => {
      const checkbox = user.querySelector("input[type='checkbox']");
      checkbox?.addEventListener("change", () => {
        updateDelta();
        if (activeTab !== "all") applyFilter();
      });
    });

    closeBtns.forEach(btn => {
      btn.addEventListener("click", () => {
        if (details) details.open = false;
      });
    });

    details?.addEventListener("toggle", event => {
      if (event.currentTarget.open) {
        setTimeout(() => search?.focus(), 0);
      }
    });

    updateDelta();
    applyFilter();
  });

  document.querySelectorAll("[data-doc-invite-toggle]").forEach(trigger => {
    const toggle = () => {
      const menu = document.querySelector("[data-doc-invite-menu]");
      if (menu instanceof HTMLDetailsElement) {
        menu.open = !menu.open;
      }
    };
    trigger.addEventListener("click", toggle);
    trigger.addEventListener("keydown", event => {
      if (event.key === "Enter" || event.key === " ") {
        event.preventDefault();
        toggle();
      }
    });
  });

  document.querySelectorAll("[data-sheet-toast]").forEach(toast => {
    const dismiss = () => {
      toast.classList.add("is-hiding");
      setTimeout(() => toast.remove(), 220);
    };
    toast.querySelector("[data-sheet-toast-close]")?.addEventListener("click", dismiss);
    setTimeout(dismiss, 4500);
  });

  if (inviteMenus.length > 0) {
    document.addEventListener("pointerdown", event => {
      const target = event.target;
      if (!(target instanceof Node)) return;

      inviteMenus.forEach(menu => {
        if (menu.open && !menu.contains(target) && !(target instanceof Element && target.closest("[data-doc-invite-toggle]"))) {
          menu.open = false;
        }
      });
    });

    document.addEventListener("keydown", event => {
      if (event.key !== "Escape") return;
      inviteMenus.forEach(menu => {
        menu.open = false;
      });
    });
  }
})();

/* 左侧导航栏固定/取消固定状态持久化与离栏自动缩回 */
(() => {
  const sidebar = document.querySelector("[data-sidebar]");
  const pinButton = document.querySelector("[data-sidebar-pin]");
  const storageKey = "websystem.sidebarPinned";
  const isTablePage = document.body.classList.contains("table-body");

  const readPinnedPref = () => {
    try {
      return localStorage.getItem(storageKey) === "1";
    } catch {
      return false;
    }
  };

  const releaseSidebarFocusIfUnpinned = () => {
    if (!sidebar || document.body.classList.contains("sidebar-pinned")) return;
    if (sidebar.querySelector(".account-popover.open")) return;
    const active = document.activeElement;
    if (active instanceof HTMLElement && sidebar.contains(active)) {
      active.blur();
    }
  };

  const syncSidebarPin = () => {
    const wantsPinned = readPinnedPref();
    const canPin = !isTablePage && window.innerWidth >= 1280;
    const active = wantsPinned && canPin;
    document.body.classList.toggle("sidebar-pinned", active);
    if (pinButton) {
      pinButton.classList.toggle("is-pinned", wantsPinned);
      pinButton.setAttribute("aria-pressed", active ? "true" : "false");
    }
  };

  if (sidebar) {
    sidebar.addEventListener("mouseleave", releaseSidebarFocusIfUnpinned);

    // 取消固定后若光标因布局回缩已落在导航栏外，移动光标时立即释放残留焦点以自动缩回（不影响纯键盘 Tab 聚焦）
    document.addEventListener("pointermove", event => {
      if (document.body.classList.contains("sidebar-pinned")) return;
      const active = document.activeElement;
      if (!(active instanceof HTMLElement) || !sidebar.contains(active)) return;
      if (sidebar.querySelector(".account-popover.open")) return;
      const rect = sidebar.getBoundingClientRect();
      const inside = event.clientX >= rect.left && event.clientX <= rect.right && event.clientY >= rect.top && event.clientY <= rect.bottom;
      if (!inside) {
        active.blur();
      }
    }, { passive: true });
  }

  if (pinButton && !isTablePage) {
    pinButton.addEventListener("click", () => {
      const next = !readPinnedPref();
      try {
        localStorage.setItem(storageKey, next ? "1" : "0");
      } catch {
        // 在受限浏览器环境下忽略本地存储异常
      }
      syncSidebarPin();
      if (!next) {
        // 取消固定时主动释放按钮焦点，避免 :focus-within 锁住侧边栏展开态
        pinButton.blur();
      }
    });
    window.addEventListener("resize", syncSidebarPin);
    syncSidebarPin();
  }
})();

/* 右侧信息栏（在线成员心跳刷新与公告列表展开收起） */
(() => {
  const rail = document.querySelector("[data-online-rail]");
  if (!rail) return;

  const card = rail.querySelector("[data-online-card]");
  const count = rail.querySelector("[data-online-count]");
  const list = rail.querySelector("[data-online-users]");
  const collapseBtn = rail.querySelector("[data-online-collapse]");
  const limit = Number(list?.getAttribute("data-online-limit") || "8") || 8;
  let onlineExpanded = false;
  let latestUsers = null;

  const avatarStyle = hue => {
    const safeHue = Number(hue) || 204;
    return `--avatar-bg:hsl(${safeHue}, 68%, 42%);--avatar-fg:#fff;--avatar-ring:hsl(${safeHue}, 78%, 34%);--avatar-ring-soft:hsla(${safeHue}, 78%, 42%, .18);`;
  };

  const applyOnlineExpandState = totalUsers => {
    const hasOverflow = totalUsers > limit;
    if (!hasOverflow) {
      onlineExpanded = false;
    }
    card?.classList.toggle("is-expanded", onlineExpanded && hasOverflow);
    const moreBtn = list?.querySelector("[data-online-expand]");
    if (moreBtn instanceof HTMLElement) {
      moreBtn.hidden = onlineExpanded || !hasOverflow;
    }
    if (collapseBtn instanceof HTMLElement) {
      collapseBtn.hidden = !onlineExpanded || !hasOverflow;
    }
  };

  const bindExpandButtons = () => {
    list?.querySelector("[data-online-expand]")?.addEventListener("click", () => {
      onlineExpanded = true;
      applyOnlineExpandState(latestUsers ? latestUsers.length : list.querySelectorAll(".online-member-chip").length);
    });
  };

  collapseBtn?.addEventListener("click", () => {
    onlineExpanded = false;
    applyOnlineExpandState(latestUsers ? latestUsers.length : (list?.querySelectorAll(".online-member-chip").length || 0));
  });

  bindExpandButtons();
  applyOnlineExpandState(list?.querySelectorAll(".online-member-chip").length || 0);

  const render = data => {
    if (!data || !Array.isArray(data.users)) return;
    latestUsers = data.users;
    if (count) {
      count.textContent = String(data.count ?? data.users.length);
    }

    if (!list) return;
    const nodes = data.users.map((user, index) => {
      const isMe = Boolean(user.isCurrentUser || user.IsCurrentUser);
      const displayName = user.displayName ?? user.DisplayName ?? "";
      const userName = user.userName ?? user.UserName ?? "";
      const chip = document.createElement("span");
      chip.className = `online-member-chip${isMe ? " current" : ""}${index >= limit ? " is-overflow" : ""}`;
      chip.title = `${displayName} (${userName})`;

      const avatar = document.createElement("span");
      avatar.className = `avatar online-avatar${isMe ? " current" : ""}`;
      avatar.style.cssText = avatarStyle(user.avatarHue ?? user.AvatarHue ?? 204);
      avatar.textContent = user.initial ?? user.Initial ?? "?";

      const nameEl = document.createElement("span");
      nameEl.className = "online-member-name";
      nameEl.textContent = displayName || userName;

      chip.append(avatar, nameEl);
      if (isMe) {
        const meTag = document.createElement("em");
        meTag.className = "online-member-me";
        meTag.textContent = "(我)";
        chip.append(meTag);
      }
      return chip;
    });

    const overflow = Math.max(0, data.users.length - limit);
    if (overflow > 0) {
      const moreBtn = document.createElement("button");
      moreBtn.type = "button";
      moreBtn.className = "online-more-pill";
      moreBtn.setAttribute("data-online-expand", "");
      moreBtn.textContent = `+${overflow} 人 ▾`;
      nodes.push(moreBtn);
    }

    list.replaceChildren(...nodes);
    bindExpandButtons();
    applyOnlineExpandState(data.users.length);
  };

  const annCard = rail.querySelector("[data-announcement-card]");
  const annToggle = rail.querySelector("[data-announcement-toggle]");
  if (annCard && annToggle) {
    let annExpanded = false;
    const restCount = annToggle.getAttribute("data-rest-count") || "";
    const totalCount = annToggle.getAttribute("data-total-count") || "";
    annToggle.addEventListener("click", () => {
      annExpanded = !annExpanded;
      annCard.classList.toggle("is-expanded", annExpanded);
      annToggle.textContent = annExpanded
        ? "收起历史公告（仅显示最新 3 条）▴"
        : `展开其余 ${restCount} 条公告（共 ${totalCount} 条）▾`;
    });
  }

  const heartbeat = async () => {
    try {
      const response = await fetch("/api/presence/heartbeat", {
        method: "POST",
        credentials: "same-origin",
        headers: { "Accept": "application/json" }
      });

      if (response.ok) {
        render(await response.json());
      }
    } catch {
      // 心跳接口暂时不可用时保留服务端渲染的初始状态
    }
  };

  heartbeat();
  window.setInterval(heartbeat, 30000);
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) {
      heartbeat();
    }
  });
})();

/* 公告详情预览弹窗与附件下载预览 */
(() => {
  const modal = document.querySelector("[data-announcement-modal]");
  if (!modal) return;

  if (modal.parentElement !== document.body) {
    document.body.append(modal);
  }

  const title = modal.querySelector("[data-announcement-dialog-title]");
  const body = modal.querySelector("[data-announcement-dialog-body]");
  const meta = modal.querySelector("[data-announcement-dialog-meta]");
  const imageList = modal.querySelector("[data-announcement-dialog-images]");
  const fileList = modal.querySelector("[data-announcement-dialog-files]");
  const closeButtons = modal.querySelectorAll("[data-announcement-close]");

  const close = () => {
    modal.hidden = true;
    modal.querySelectorAll(".collapsible-gallery.expanded").forEach(gallery => {
      gallery.classList.remove("expanded");
      gallery.classList.add("collapsed");
    });
    document.body.classList.remove("modal-open");
  };

  document.querySelectorAll("[data-announcement-open]").forEach(trigger => {
    trigger.addEventListener("click", () => {
      if (title) title.textContent = trigger.querySelector("[data-announcement-title]")?.textContent?.trim() || "公告";
      if (body) body.textContent = trigger.querySelector("[data-announcement-body]")?.textContent?.trim() || "";
      if (meta) meta.textContent = trigger.querySelector("[data-announcement-meta]")?.textContent?.trim() || "";
      if (imageList) {
        imageList.innerHTML = "";
        const images = Array.from(trigger.querySelectorAll("[data-announcement-image]"));
        const galleryCount = Math.min(images.length, 15);
        const extraImageCount = Math.max(0, galleryCount - 9);
        images.slice(0, 15).forEach((item, index) => {
          const link = document.createElement("a");
          link.className = "attachment-image";
          if (extraImageCount > 0 && index === 8) {
            link.classList.add("gallery-more-trigger");
          }
          if (extraImageCount > 0 && index >= 9) {
            link.classList.add("is-extra");
          }
          link.href = item.dataset.src || "#";
          link.dataset.lightboxItem = "true";
          link.dataset.download = item.dataset.download || item.dataset.src || "";
          link.setAttribute("aria-label", item.dataset.name || "image");
          const image = document.createElement("img");
          image.src = item.dataset.src || "";
          image.alt = item.dataset.name || "";
          link.append(image);
          if (extraImageCount > 0 && index === 8) {
            const more = document.createElement("span");
            more.className = "gallery-more-count";
            more.textContent = `+${extraImageCount}`;
            link.append(more);
          }
          imageList.append(link);
        });
        const zipHref = trigger.querySelector("[data-announcement-zip]")?.textContent?.trim();
        if (zipHref) {
          const zipLink = document.createElement("a");
          zipLink.className = "image-zip-download";
          zipLink.href = zipHref;
          zipLink.textContent = "打包下载图片";
          imageList.append(zipLink);
        }
        imageList.className = `announcement-dialog-images attachment-grid collapsible-gallery collapsed image-count-${galleryCount}`;
        imageList.hidden = images.length === 0;
      }
      if (fileList) {
        fileList.innerHTML = "";
        const files = Array.from(trigger.querySelectorAll("[data-announcement-file]"));
        files.forEach(item => {
          const link = document.createElement("a");
          link.className = "file-card";
          link.href = item.dataset.download || "#";
          const badge = document.createElement("span");
          badge.className = "file-thumb";
          const name = item.dataset.name || "FILE";
          badge.textContent = name.includes(".") ? name.split(".").pop().slice(0, 4).toUpperCase() : "FILE";
          const info = document.createElement("span");
          info.className = "file-info";
          const strong = document.createElement("strong");
          strong.textContent = name;
          const size = document.createElement("em");
          size.textContent = item.dataset.size || "";
          const action = document.createElement("span");
          action.className = "file-download";
          action.textContent = "下载";
          info.append(strong, size);
          link.append(badge, info, action);
          fileList.append(link);
        });
        fileList.hidden = files.length === 0;
      }
      modal.hidden = false;
      document.body.classList.add("modal-open");
      modal.querySelector(".announcement-close")?.focus();
    });
  });

  closeButtons.forEach(button => button.addEventListener("click", close));
  document.addEventListener("keydown", event => {
    if (event.key === "Escape" && !modal.hidden && !document.querySelector("[data-image-lightbox]:not([hidden])")) {
      close();
    }
  });
})();

/* 论坛返回顶部发帖区悬浮按钮 */
(() => {
  const button = document.querySelector("[data-back-to-composer]");
  const composer = document.querySelector(".composer[data-composer]");
  if (!button || !composer) return;

  let composerVisible = true;
  let returningToTop = false;
  let waitingForPointerLeave = false;
  let returnTimer;
  let hideTimer;

  const hideAfterReturn = () => {
    if (!returningToTop) return;
    waitingForPointerLeave = false;
    button.classList.add("is-hiding");
    window.clearTimeout(hideTimer);
    hideTimer = window.setTimeout(() => {
      button.hidden = true;
      button.classList.remove("visible", "is-collapsing", "is-hiding");
      returningToTop = false;
      updateVisibility();
    }, 180);
  };

  const updateVisibility = () => {
    if (returningToTop) return;
    const shouldShow = window.scrollY > 220 && !composerVisible;
    button.hidden = !shouldShow;
    button.classList.toggle("visible", shouldShow);
    if (shouldShow) {
      button.classList.remove("is-collapsing", "is-hiding");
    }
  };

  if ("IntersectionObserver" in window) {
    const observer = new IntersectionObserver(entries => {
      composerVisible = entries.some(entry => entry.isIntersecting);
      updateVisibility();
    }, {
      root: null,
      threshold: 0.08,
      rootMargin: "-76px 0px 0px 0px"
    });

    observer.observe(composer);
  } else {
    const readComposerVisibility = () => {
      const rect = composer.getBoundingClientRect();
      composerVisible = rect.bottom > 76 && rect.top < window.innerHeight;
      updateVisibility();
    };
    window.addEventListener("scroll", readComposerVisibility, { passive: true });
    window.addEventListener("resize", readComposerVisibility);
    readComposerVisibility();
  }

  window.addEventListener("scroll", updateVisibility, { passive: true });
  button.addEventListener("click", () => {
    window.clearTimeout(returnTimer);
    window.clearTimeout(hideTimer);
    returningToTop = true;
    waitingForPointerLeave = false;
    button.blur();
    button.hidden = false;
    button.classList.add("is-collapsing");
    button.classList.remove("is-hiding");
    window.scrollTo({ top: 0, behavior: "smooth" });
    returnTimer = window.setTimeout(() => {
      waitingForPointerLeave = button.matches(":hover");
      if (!waitingForPointerLeave) {
        hideAfterReturn();
      }
    }, 520);
  });

  button.addEventListener("mouseleave", () => {
    if (waitingForPointerLeave) {
      hideAfterReturn();
    }
  });

  updateVisibility();
})();

/* 统一自定义删除确认弹窗（替代浏览器原生 confirm） */
(() => {
  let modal = null;
  let pendingForm = null;
  let pendingSubmitter = null;

  const closeModal = () => {
    if (!modal) return;
    modal.hidden = true;
    document.body.classList.remove("modal-open");
    pendingForm = null;
    pendingSubmitter = null;
  };

  const ensureModal = () => {
    if (modal) return modal;
    modal = document.createElement("div");
    modal.className = "app-confirm-modal";
    modal.setAttribute("data-confirm-modal", "");
    modal.hidden = true;
    modal.innerHTML = `
      <div class="app-confirm-backdrop" data-confirm-cancel></div>
      <div class="app-confirm-dialog" role="alertdialog" aria-modal="true" aria-labelledby="app-confirm-title" aria-describedby="app-confirm-desc">
        <div class="app-confirm-head">
          <div class="app-confirm-icon" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path d="M5 7h14"/><path d="M10 11v6"/><path d="M14 11v6"/><path d="M8 7l.6 12h6.8L16 7"/><path d="M9 7V5h6v2"/></svg>
          </div>
          <div class="app-confirm-copy">
            <h3 id="app-confirm-title" data-confirm-title-el></h3>
            <p id="app-confirm-desc" data-confirm-desc-el></p>
          </div>
        </div>
        <div class="app-confirm-actions">
          <button type="button" class="app-confirm-cancel" data-confirm-cancel>取消</button>
          <button type="button" class="app-confirm-ok" data-confirm-ok>确认删除</button>
        </div>
      </div>
    `;
    document.body.appendChild(modal);

    modal.addEventListener("click", event => {
      if (event.target.closest("[data-confirm-cancel]")) {
        closeModal();
        return;
      }
      if (event.target.closest("[data-confirm-ok]")) {
        const form = pendingForm;
        const submitter = pendingSubmitter;
        closeModal();
        if (!form) return;
        form.dataset.confirmApproved = "true";
        if (typeof form.requestSubmit === "function") {
          form.requestSubmit(submitter instanceof HTMLElement ? submitter : undefined);
        } else {
          form.submit();
        }
      }
    });

    document.addEventListener("keydown", event => {
      if (event.key === "Escape" && modal && !modal.hidden) {
        event.preventDefault();
        closeModal();
      }
    });
    return modal;
  };

  const openModal = ({ title, message, confirmLabel, form, submitter }) => {
    const el = ensureModal();
    el.querySelector("[data-confirm-title-el]").textContent = title || "确认删除？";
    el.querySelector("[data-confirm-desc-el]").textContent = message || "";
    el.querySelector("[data-confirm-ok]").textContent = confirmLabel || "确认删除";
    pendingForm = form;
    pendingSubmitter = submitter || null;
    el.hidden = false;
    document.body.classList.add("modal-open");
    el.querySelector("[data-confirm-cancel]")?.focus();
  };

  document.addEventListener("submit", event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement)) return;
    if (form.dataset.confirmApproved === "true") {
      delete form.dataset.confirmApproved;
      return;
    }

    const submitter = event.submitter;
    const message = submitter?.dataset?.confirm || form.dataset.confirm;
    if (!message) return;

    event.preventDefault();
    const title = submitter?.dataset?.confirmTitle || form.dataset.confirmTitle || "确认删除？";
    const confirmLabel = submitter?.dataset?.confirmOk || form.dataset.confirmOk || "确认删除";
    openModal({ title, message, confirmLabel, form, submitter });
  });
})();

/* 在线表格页面日期区间与筛选项自动提交 */
(() => {
  const form = document.querySelector("[data-document-filter]");
  if (!form) return;

  const fromInput = form.querySelector("[data-date-from]");
  const toInput = form.querySelector("[data-date-to]");
  const message = "开始日期必须早于结束日期";

  const validateRange = () => {
    if (!fromInput || !toInput || !fromInput.value || !toInput.value) {
      toInput?.setCustomValidity("");
      return true;
    }

    const valid = fromInput.value < toInput.value;
    toInput.setCustomValidity(valid ? "" : message);
    return valid;
  };

  fromInput?.addEventListener("input", validateRange);
  toInput?.addEventListener("input", validateRange);
  form.addEventListener("submit", event => {
    if (!validateRange()) {
      event.preventDefault();
      toInput?.reportValidity();
    }
  });

  validateRange();
})();

/* 权限管理后台：表格授权分页成员检索与权限同步 */
(() => {
  const form = document.querySelector("[data-document-permission-form]");
  if (!form) return;

  const documentSelect = form.querySelector("[data-permission-document]");
  const userSearch = form.querySelector("[data-permission-user-search]");
  const userSelect = form.querySelector("[data-permission-user]");
  const checkbox = form.querySelector("[data-permission-checkbox]");
  const state = form.querySelector("[data-permission-state]");
  const submit = form.querySelector("[data-permission-submit]");
  const userOptions = userSelect ? Array.from(userSelect.options) : [];

  const setDisabled = disabled => {
    if (checkbox) checkbox.disabled = disabled;
    if (submit) submit.disabled = disabled;
  };

  const setState = text => {
    if (state) state.textContent = text;
  };

  const syncPermission = async () => {
    const documentId = documentSelect?.value;
    const userId = userSelect?.value;

    if (!documentId || !userId) {
      if (checkbox) checkbox.checked = false;
      setDisabled(true);
      setState("请先选择表格和用户");
      return;
    }

    setDisabled(true);
    setState("正在加载当前权限...");

    try {
      const url = new URL(form.dataset.permissionUrl || window.location.href, window.location.href);
      url.searchParams.set("handler", "DocumentPermission");
      url.searchParams.set("documentId", documentId);
      url.searchParams.set("userId", userId);

      const response = await fetch(url, {
        headers: { "Accept": "application/json" },
        credentials: "same-origin",
        cache: "no-store"
      });

      if (!response.ok) throw new Error("permission request failed");

      const data = await response.json();
      if (checkbox) {
        checkbox.checked = Boolean(data.canEdit);
        checkbox.disabled = Boolean(data.isAdmin);
      }
      if (submit) submit.disabled = Boolean(data.isAdmin);

      if (data.isAdmin) {
        setState("管理员默认可编辑全部表格，无需单独授权");
      } else {
        setState(data.canEdit ? "当前用户可编辑该表格" : "当前用户只读该表格");
      }
    } catch {
      if (checkbox) checkbox.checked = false;
      setDisabled(true);
      setState("权限加载失败，请刷新后重试");
    }
  };

  documentSelect?.addEventListener("change", syncPermission);
  userSelect?.addEventListener("change", syncPermission);

  const filterUsers = () => {
    if (!userSearch || !userSelect) return;

    const query = userSearch.value.trim().toLowerCase();
    let firstVisible;
    userOptions.forEach(option => {
      const text = (option.dataset.search || option.textContent || "").toLowerCase();
      const visible = query.length === 0 || text.includes(query);
      option.hidden = !visible;
      option.disabled = !visible;
      if (visible && !firstVisible) {
        firstVisible = option;
      }
    });

    if (userSelect.selectedOptions[0]?.disabled && firstVisible) {
      userSelect.value = firstVisible.value;
      syncPermission();
    }

    userSelect.dispatchEvent(new Event("ui-select:sync"));

    if (!firstVisible) {
      setDisabled(true);
      setState("未找到匹配用户");
    }
  };

  userSearch?.addEventListener("input", filterUsers);
  filterUsers();
  syncPermission();
})();

/* 权限管理后台：账号权限分页成员列表检索、筛选与编辑 */
(() => {
  const form = document.querySelector("[data-admin-user-form]");
  if (!form) return;

  const search = form.querySelector("[data-admin-user-search]");
  const select = form.querySelector("[data-admin-user-select]");
  const displayName = form.querySelector("[data-admin-display-name]");
  const role = form.querySelector("[data-admin-role]");
  const roleOptions = Array.from(form.querySelectorAll("[data-admin-role-option]"));
  const canPost = form.querySelector("[data-admin-can-post]");
  const isActive = form.querySelector("[data-admin-is-active]");
  const state = form.querySelector("[data-admin-user-state]");
  const submit = form.querySelector("button[type='submit']");
  const choices = Array.from(form.querySelectorAll("[data-admin-user-choices] [data-user-id]"));
  const scrollWrap = form.querySelector("[data-admin-user-scroll-wrap]");
  const choicesList = form.querySelector("[data-admin-user-choices]");
  const locateBtn = form.querySelector("[data-admin-locate-selected]");
  const filterButtons = Array.from(form.querySelectorAll("[data-admin-user-filter]"));
  const emptyHint = form.querySelector("[data-admin-user-empty]");
  const detailAvatar = form.querySelector("[data-admin-detail-avatar]");
  const detailName = form.querySelector("[data-admin-detail-name]");
  const detailRoleBadge = form.querySelector("[data-admin-detail-role-badge]");
  const detailStatusBadge = form.querySelector("[data-admin-detail-status-badge]");
  const detailSub = form.querySelector("[data-admin-detail-sub]");
  const dirtyHint = form.querySelector("[data-admin-dirty-hint]");
  const resetBtn = form.querySelector("[data-admin-reset]");
  const options = select ? Array.from(select.options) : [];
  let activeFilter = "all";
  let lastVisibleCount = options.length;
  let lastIsFiltered = false;

  const updateScrollIndicators = () => {
    if (!choicesList) return;
    const maxScroll = choicesList.scrollHeight - choicesList.clientHeight;
    scrollWrap?.classList.toggle("has-more-below", maxScroll - choicesList.scrollTop > 8);
    if (!locateBtn) return;
    const activeBtn = choicesList.querySelector(".user-choice.is-selected");
    if (!activeBtn || activeBtn.hidden) {
      locateBtn.hidden = true;
      return;
    }
    const itemTop = activeBtn.offsetTop;
    const itemBottom = itemTop + activeBtn.offsetHeight;
    const viewTop = choicesList.scrollTop;
    const viewBottom = viewTop + choicesList.clientHeight;
    locateBtn.hidden = !(itemBottom < viewTop + 4 || itemTop > viewBottom - 4);
  };

  const scrollSelectedIntoView = (behavior = "auto") => {
    const target = choicesList?.querySelector(".user-choice.is-selected");
    if (target && !target.hidden) {
      target.scrollIntoView({ block: "nearest", behavior });
    }
    updateScrollIndicators();
  };

  const syncFooterSummary = () => {
    if (!state) return;
    if (lastVisibleCount === 0) {
      state.textContent = "未找到匹配用户";
      return;
    }
    if (lastIsFiltered) {
      state.textContent = `匹配 ${lastVisibleCount} / 共 ${options.length} 人`;
      return;
    }
    if (choicesList && choicesList.scrollHeight > choicesList.clientHeight + 4) {
      state.textContent = `共 ${options.length} 人 · 框内滑动浏览`;
    }
  };

  const avatarStyleForHue = hue => {
    const safeHue = Number.isFinite(Number(hue)) ? Number(hue) : 204;
    return `--avatar-bg:hsl(${safeHue}, 68%, 42%);--avatar-fg:#fff;--avatar-ring:hsl(${safeHue}, 78%, 34%);--avatar-ring-soft:hsla(${safeHue}, 78%, 42%, .18);`;
  };

  const syncRole = () => {
    const current = role?.value || "User";
    roleOptions.forEach(btn => btn.classList.toggle("on", btn.dataset.adminRoleOption === current));
    if (detailRoleBadge) {
      const isAdmin = current === "Admin";
      detailRoleBadge.textContent = isAdmin ? "管理员" : "普通用户";
      detailRoleBadge.classList.toggle("is-admin", isAdmin);
    }
  };

  const syncStatusBadge = () => {
    if (!detailStatusBadge || !isActive) return;
    const active = isActive.checked;
    detailStatusBadge.textContent = active ? "账号正常" : "已停用";
    detailStatusBadge.classList.toggle("is-active", active);
    detailStatusBadge.classList.toggle("is-disabled", !active);
  };

  const syncDirtyState = () => {
    const option = select?.selectedOptions?.[0];
    const hasUser = Boolean(option) && !option.disabled;
    if (!hasUser) {
      if (dirtyHint) {
        dirtyHint.textContent = "请在左侧选择成员";
        dirtyHint.classList.remove("is-dirty");
      }
      if (resetBtn) resetBtn.hidden = true;
      return;
    }

    const origRole = option.dataset.role || "User";
    const origCanPost = option.dataset.canPost === "true";
    const origActive = option.dataset.isActive === "true";
    const dirty = (role?.value || "User") !== origRole
      || Boolean(canPost?.checked) !== origCanPost
      || Boolean(isActive?.checked) !== origActive;

    if (dirtyHint) {
      dirtyHint.textContent = dirty
        ? "存在未保存的修改"
        : "已与服务器配置同步";
      dirtyHint.classList.toggle("is-dirty", dirty);
    }
    if (resetBtn) resetBtn.hidden = !dirty;
  };

  const applySelectedUser = () => {
    const option = select?.selectedOptions?.[0];
    const hasUser = Boolean(option) && !option.disabled;

    if (displayName) displayName.value = option?.dataset.displayName || "";
    if (role) role.value = option?.dataset.role || "User";
    if (canPost) canPost.checked = option?.dataset.canPost === "true";
    if (isActive) isActive.checked = option?.dataset.isActive === "true";
    if (submit) submit.disabled = !hasUser;
    syncRole();
    syncStatusBadge();
    syncDirtyState();

    choices.forEach(btn => btn.classList.toggle("is-selected", hasUser && btn.dataset.userId === option?.value));

    if (detailAvatar) {
      detailAvatar.textContent = hasUser ? (option.dataset.initial || "?") : "?";
      detailAvatar.setAttribute("style", hasUser ? avatarStyleForHue(option.dataset.avatarHue) : "");
    }
    if (detailName) {
      detailName.textContent = hasUser ? (option.dataset.displayName || option.dataset.userName || "") : "未选择账号";
    }
    if (detailSub) {
      detailSub.textContent = hasUser
        ? `工号：${option.dataset.userName || ""} · 创建于 ${option.dataset.created || ""}`
        : "请在左侧选择一位成员以配置权限";
    }
    if (state) {
      state.textContent = hasUser
        ? `工号 ${option.dataset.userName || ""} · ${option.dataset.created || ""} 创建`
        : "未找到匹配用户";
    }
    requestAnimationFrame(() => {
      syncFooterSummary();
      updateScrollIndicators();
    });
  };

  const matchesFilter = (itemRole, itemActive) => {
    if (activeFilter === "admin") return itemRole === "Admin";
    if (activeFilter === "user") return itemRole !== "Admin";
    if (activeFilter === "disabled") return itemActive !== "true";
    return true;
  };

  const filterUsers = () => {
    if (!select) return;

    const query = (search?.value || "").trim().toLowerCase();
    let firstVisible;
    let visibleCount = 0;

    options.forEach(option => {
      const text = (option.dataset.search || option.textContent || "").toLowerCase();
      const visible = (query.length === 0 || text.includes(query))
        && matchesFilter(option.dataset.role || "User", option.dataset.isActive || "true");
      option.hidden = !visible;
      option.disabled = !visible;
      if (visible) {
        visibleCount++;
        if (!firstVisible) firstVisible = option;
      }
    });

    choices.forEach(btn => {
      const text = (btn.dataset.search || btn.textContent || "").toLowerCase();
      const visible = (query.length === 0 || text.includes(query))
        && matchesFilter(btn.dataset.role || "User", btn.dataset.active || "true");
      btn.hidden = !visible;
    });

    lastVisibleCount = visibleCount;
    lastIsFiltered = query.length > 0 || activeFilter !== "all";

    if (emptyHint) {
      emptyHint.hidden = visibleCount > 0;
    }

    if (!firstVisible) {
      if (submit) submit.disabled = true;
      if (state) state.textContent = "未找到匹配用户";
      if (dirtyHint) {
        dirtyHint.textContent = "未找到匹配成员";
        dirtyHint.classList.remove("is-dirty");
      }
      if (resetBtn) resetBtn.hidden = true;
      requestAnimationFrame(updateScrollIndicators);
      return;
    }

    if (select.selectedOptions[0]?.disabled) {
      select.value = firstVisible.value;
    }

    applySelectedUser();
  };

  choices.forEach(btn => {
    btn.addEventListener("click", () => {
      if (!select) return;
      select.value = btn.dataset.userId;
      applySelectedUser();
    });
  });

  choicesList?.addEventListener("scroll", updateScrollIndicators);
  window.addEventListener("resize", updateScrollIndicators);

  locateBtn?.addEventListener("click", () => {
    const target = choicesList?.querySelector(".user-choice.is-selected");
    if (target && !target.hidden) {
      target.scrollIntoView({ block: "center", behavior: "smooth" });
      setTimeout(updateScrollIndicators, 320);
    }
  });

  filterButtons.forEach(btn => {
    btn.addEventListener("click", () => {
      activeFilter = btn.dataset.adminUserFilter || "all";
      filterButtons.forEach(pill => pill.classList.toggle("is-active", pill === btn));
      filterUsers();
    });
  });

  roleOptions.forEach(btn => {
    btn.addEventListener("click", () => {
      if (role) role.value = btn.dataset.adminRoleOption;
      syncRole();
      syncDirtyState();
    });
  });

  canPost?.addEventListener("change", syncDirtyState);
  isActive?.addEventListener("change", () => {
    syncStatusBadge();
    syncDirtyState();
  });

  resetBtn?.addEventListener("click", () => {
    applySelectedUser();
  });

  search?.addEventListener("input", filterUsers);
  select?.addEventListener("change", applySelectedUser);
  filterUsers();
  requestAnimationFrame(() => scrollSelectedIntoView("auto"));
})();

/* 权限管理后台：新增用户弹窗校验与提交 */
(() => {
  const modal = document.querySelector("[data-admin-create-user-modal]");
  if (!modal) return;

  const openButtons = document.querySelectorAll("[data-admin-create-open]");
  const closeButtons = modal.querySelectorAll("[data-admin-create-close]");
  const createForm = modal.querySelector("[data-admin-create-form]");
  const usernameInput = modal.querySelector("[data-admin-create-username]");
  const dupHint = modal.querySelector("[data-admin-create-dup]");
  const roleInput = modal.querySelector("[data-admin-create-role]");
  const roleButtons = Array.from(modal.querySelectorAll("[data-admin-create-role-option]"));
  const passwordInput = modal.querySelector("[data-admin-create-password]");
  const canPostInput = modal.querySelector("[data-admin-create-can-post]");
  const isActiveInput = modal.querySelector("[data-admin-create-is-active]");

  const existingUserNames = new Set(
    Array.from(document.querySelectorAll("[data-admin-user-select] option"))
      .map(opt => (opt.dataset.userName || "").trim().toLowerCase())
      .filter(Boolean)
  );

  const syncRole = value => {
    const nextRole = value === "Admin" ? "Admin" : "User";
    if (roleInput) roleInput.value = nextRole;
    roleButtons.forEach(btn => btn.classList.toggle("on", btn.dataset.adminCreateRoleOption === nextRole));
  };

  const checkDuplicate = () => {
    if (!usernameInput) return;
    const val = usernameInput.value.trim().toLowerCase();
    const isDuplicate = val.length > 0 && existingUserNames.has(val);
    if (dupHint) dupHint.hidden = !isDuplicate;
    usernameInput.setCustomValidity(isDuplicate ? "该工号已存在，请更换工号" : "");
  };

  const resetPasswordVisibility = () => {
    if (!passwordInput) return;
    passwordInput.type = "password";
    const toggle = passwordInput.closest(".password-field")?.querySelector("[data-password-toggle]");
    if (toggle) {
      toggle.setAttribute("aria-pressed", "false");
      toggle.setAttribute("aria-label", "显示初始密码");
      const eye = toggle.querySelector("[data-eye]");
      const eyeOff = toggle.querySelector("[data-eye-off]");
      if (eye) eye.hidden = true;
      if (eyeOff) eyeOff.hidden = false;
    }
  };

  const openModal = () => {
    createForm?.reset();
    syncRole("User");
    if (canPostInput) canPostInput.checked = true;
    if (isActiveInput) isActiveInput.checked = true;
    resetPasswordVisibility();
    checkDuplicate();
    modal.hidden = false;
    usernameInput?.focus();
  };

  const closeModal = () => {
    modal.hidden = true;
  };

  openButtons.forEach(btn => btn.addEventListener("click", openModal));
  closeButtons.forEach(btn => btn.addEventListener("click", closeModal));
  roleButtons.forEach(btn => {
    btn.addEventListener("click", () => syncRole(btn.dataset.adminCreateRoleOption));
  });
  usernameInput?.addEventListener("input", checkDuplicate);

  document.addEventListener("keydown", event => {
    if (event.key === "Escape" && !modal.hidden) {
      closeModal();
    }
  });
})();

/* 权限管理后台：题目审核分页按模块筛选 */
(() => {
  const filter = document.querySelector("[data-review-module-filter]");
  const rows = document.querySelectorAll("[data-review-row]");
  const count = document.querySelector("[data-review-count]");
  if (!filter || rows.length === 0) return;

  const apply = () => {
    const value = filter.value;
    let visible = 0;
    rows.forEach(row => {
      const show = !value || row.dataset.module === value;
      row.hidden = !show;
      if (show) visible += 1;
    });
    if (count) count.textContent = String(visible);
  };

  filter.addEventListener("change", apply);
})();

/* 发帖与回复区通用附件格式化与分片上传工具 */
(() => {
  const imageExts = new Set([".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"]);
  const formatBytes = bytes => {
    if (!Number.isFinite(bytes) || bytes < 1024) return `${bytes || 0} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1).replace(/\.0$/, "")} KB`;
    return `${(bytes / 1024 / 1024).toFixed(1).replace(/\.0$/, "")} MB`;
  };
  const extOf = name => {
    const dot = (name || "").lastIndexOf(".");
    return dot >= 0 ? name.slice(dot).toLowerCase() : "";
  };

  document.querySelectorAll("[data-quiz-upload-form]").forEach(form => {
    const dropzone = form.closest("[data-quiz-dropzone]") || form;
    const dropWindow = form.querySelector("[data-quiz-drop-window]") || dropzone;
    const dropEmpty = form.querySelector("[data-quiz-drop-empty]");
    const dropFilled = form.querySelector("[data-quiz-drop-filled]");
    const dropTitle = form.querySelector("[data-quiz-drop-title]");
    const dropSub = form.querySelector("[data-quiz-drop-sub]");
    const excelInput = form.querySelector("[data-quiz-excel-input]");
    const imagesInput = form.querySelector("[data-quiz-images-input]");
    const excelLabel = form.querySelector("[data-quiz-excel-label]");
    const imagesLabel = form.querySelector("[data-quiz-images-label]");
    const imagesBadge = form.querySelector("[data-quiz-images-badge]");
    const stagedSummary = form.querySelector("[data-quiz-staged-summary]");
    const stagedList = form.querySelector("[data-quiz-staged-list]");
    const clearAllBtn = form.querySelector("[data-quiz-clear-all]");
    const errorBox = form.querySelector("[data-quiz-upload-error]");
    if (!excelInput || !imagesInput) return;

    let selectedExcel = null;
    let selectedImages = [];
    let previewUrls = [];
    let dragDepth = 0;

    const showError = message => {
      if (!errorBox) return;
      errorBox.textContent = message || "";
      errorBox.hidden = !message;
    };

    const setDragHighlight = active => {
      dropzone.classList.toggle("is-dragover", active);
      dropWindow.classList.toggle("is-dragover", active);
      if (dropTitle) {
        dropTitle.textContent = active ? "松开鼠标，立即添加到上传列表" : "将 .xlsx 模板或题目配图拖入此窗口";
      }
      if (dropSub) {
        dropSub.textContent = active ? "已检测到文件，将自动归类为 Excel 模板与题目配图" : "自动识别表格与图片，支持多图一次拖入或分批追加";
      }
    };

    const syncInputs = () => {
      if (typeof DataTransfer === "undefined") return;
      const excelTransfer = new DataTransfer();
      if (selectedExcel) excelTransfer.items.add(selectedExcel);
      excelInput.files = excelTransfer.files;

      const imageTransfer = new DataTransfer();
      selectedImages.forEach(file => imageTransfer.items.add(file));
      imagesInput.files = imageTransfer.files;
    };

    const revokeUrls = () => {
      previewUrls.forEach(url => URL.revokeObjectURL(url));
      previewUrls = [];
    };

    const render = () => {
      revokeUrls();
      syncInputs();

      if (excelLabel) {
        excelLabel.textContent = selectedExcel ? "更换 Excel" : "选择 Excel";
      }
      if (imagesLabel) {
        imagesLabel.textContent = selectedImages.length > 0 ? "继续添加配图" : "选择配图（可选）";
      }
      if (imagesBadge) {
        imagesBadge.textContent = String(selectedImages.length);
        imagesBadge.hidden = selectedImages.length === 0;
      }

      const hasAny = !!selectedExcel || selectedImages.length > 0;
      if (dropEmpty) dropEmpty.hidden = hasAny;
      if (dropFilled) dropFilled.hidden = !hasAny;

      if (stagedSummary) {
        const parts = [];
        if (selectedExcel) parts.push("1 个表格");
        if (selectedImages.length > 0) parts.push(`${selectedImages.length} 张配图`);
        stagedSummary.textContent = parts.length > 0 ? `待上传文件（${parts.join(" · ")}）` : "待上传文件";
      }

      if (stagedList) {
        stagedList.innerHTML = "";
        if (selectedExcel) {
          const item = document.createElement("div");
          item.className = "quiz-staged-chip excel";
          const tag = document.createElement("span");
          tag.className = "quiz-chip-tag";
          tag.textContent = "XLSX";
          const info = document.createElement("span");
          info.className = "quiz-chip-meta";
          const name = document.createElement("strong");
          name.textContent = selectedExcel.name;
          const size = document.createElement("em");
          size.textContent = formatBytes(selectedExcel.size);
          info.append(name, size);
          const rm = document.createElement("button");
          rm.type = "button";
          rm.className = "quiz-chip-remove";
          rm.setAttribute("aria-label", `移除 ${selectedExcel.name}`);
          rm.textContent = "×";
          rm.addEventListener("click", () => {
            selectedExcel = null;
            render();
          });
          item.append(tag, info, rm);
          stagedList.append(item);
        }

        selectedImages.forEach((file, index) => {
          const item = document.createElement("div");
          item.className = "quiz-staged-chip image";
          const img = document.createElement("img");
          img.className = "quiz-chip-thumb";
          img.alt = file.name;
          const url = URL.createObjectURL(file);
          previewUrls.push(url);
          img.src = url;
          const info = document.createElement("span");
          info.className = "quiz-chip-meta";
          const name = document.createElement("strong");
          name.textContent = file.name;
          const size = document.createElement("em");
          size.textContent = formatBytes(file.size);
          info.append(name, size);
          const rm = document.createElement("button");
          rm.type = "button";
          rm.className = "quiz-chip-remove";
          rm.setAttribute("aria-label", `移除 ${file.name}`);
          rm.textContent = "×";
          rm.addEventListener("click", () => {
            selectedImages.splice(index, 1);
            render();
          });
          item.append(img, info, rm);
          stagedList.append(item);
        });
      }
    };

    const addImages = files => {
      const ignored = [];
      Array.from(files || []).forEach(file => {
        if (!imageExts.has(extOf(file.name))) {
          ignored.push(file.name);
          return;
        }
        const existingIndex = selectedImages.findIndex(item => item.name.toLowerCase() === file.name.toLowerCase());
        if (existingIndex >= 0) {
          selectedImages[existingIndex] = file;
        } else {
          selectedImages.push(file);
        }
      });
      return ignored;
    };

    excelInput.addEventListener("change", () => {
      const file = excelInput.files && excelInput.files[0];
      if (!file) return;
      if (extOf(file.name) !== ".xlsx") {
        showError("请上传 .xlsx 格式的 Excel 模板文件。");
        return;
      }
      selectedExcel = file;
      showError("");
      render();
    });

    imagesInput.addEventListener("change", () => {
      if (!imagesInput.files || imagesInput.files.length === 0) return;
      const ignored = addImages(imagesInput.files);
      showError(ignored.length > 0 ? `以下文件不是支持的图片格式，已跳过：${ignored.join("、")}` : "");
      render();
    });

    clearAllBtn?.addEventListener("click", () => {
      selectedExcel = null;
      selectedImages = [];
      showError("");
      render();
    });

    const hasDraggedFiles = event => Array.from(event.dataTransfer?.types || []).includes("Files");

    dropzone.addEventListener("dragenter", event => {
      if (!hasDraggedFiles(event)) return;
      event.preventDefault();
      dragDepth += 1;
      setDragHighlight(true);
    });

    dropzone.addEventListener("dragover", event => {
      if (!hasDraggedFiles(event)) return;
      event.preventDefault();
      if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
    });

    dropzone.addEventListener("dragleave", event => {
      if (!hasDraggedFiles(event)) return;
      event.preventDefault();
      dragDepth = Math.max(0, dragDepth - 1);
      if (dragDepth === 0) {
        setDragHighlight(false);
      }
    });

    dropzone.addEventListener("drop", event => {
      if (!hasDraggedFiles(event)) return;
      event.preventDefault();
      dragDepth = 0;
      setDragHighlight(false);

      const dropped = Array.from(event.dataTransfer?.files || []);
      const ignored = [];
      dropped.forEach(file => {
        const ext = extOf(file.name);
        if (ext === ".xlsx") {
          selectedExcel = file;
        } else if (imageExts.has(ext)) {
          addImages([file]);
        } else {
          ignored.push(file.name);
        }
      });
      showError(ignored.length > 0 ? `已跳过不支持的文件：${ignored.join("、")}（仅支持 .xlsx 与常见图片）` : "");
      render();
    });

    form.addEventListener("submit", event => {
      syncInputs();
      if (!selectedExcel && (!excelInput.files || excelInput.files.length === 0)) {
        event.preventDefault();
        showError("请先选择或拖入 .xlsx 模板文件。");
      }
    });
  });
})();

/* 发帖与回复编辑器（Markdown 工具栏、CodeMirror 代码块、表情、@提及、投票与分片上传） */
(() => {
  document.querySelectorAll("[data-composer]").forEach(composer => {
    const imageInput = composer.querySelector("[data-image-input]");
    const fileInput = composer.querySelector("[data-file-input]");
    const sourceLanguage = composer.querySelector("[data-source-language]");
    const codeInsert = composer.querySelector("[data-code-insert]");
    const label = composer.querySelector("[data-file-name]");
    const imagePreview = composer.querySelector("[data-image-preview]");
    const filePreview = composer.querySelector("[data-file-preview]");
    const textarea = composer.querySelector("[data-composer-textarea]");
    const imageTool = composer.querySelector("[data-image-tool]");
    const fileTool = composer.querySelector("[data-file-tool]") || fileInput?.closest(".icon-tool, .announcement-upload-tool");
    const emojiPanel = composer.querySelector("[data-emoji-panel]");
    const emojiToggle = composer.querySelector("[data-emoji-toggle]");
    const emojiSearch = composer.querySelector("[data-emoji-search]");
    const emojiRecent = composer.querySelector("[data-emoji-recent]");
    const emojiGridEl = composer.querySelector("[data-emoji-grid]");
    const emojiEmpty = composer.querySelector("[data-emoji-empty]");
    const emojiTabs = composer.querySelectorAll("[data-emoji-tab]");
    const pollEditor = composer.querySelector("[data-poll-editor]");
    const pollEnabled = composer.querySelector("[data-poll-enabled]");
    const pollToggle = composer.querySelector("[data-poll-toggle]");
    const pollRemove = composer.querySelector("[data-poll-remove]");
    const pollAdd = composer.querySelector("[data-poll-add]");
    const pollOptions = composer.querySelector("[data-poll-options]");
    const mentionToggle = composer.querySelector("[data-mention-toggle]");
    const mentionPanel = composer.querySelector("[data-mention-panel]");
    const mentionSearch = composer.querySelector("[data-mention-search]");
    const mentionChips = composer.querySelector("[data-mention-chips]");
    const mentionUsers = composer.querySelectorAll("[data-mention-user]");
    const submitButton = composer.querySelector("button[type='submit']");
    const isReplyComposer = composer.hasAttribute("data-reply-composer");
    let activeEmojiCategory = "all";
    let imagePreviewUrls = [];
    let selectedImages = Array.from(imageInput?.files || []);
    let selectedFiles = Array.from(fileInput?.files || []);
    let selectedSources = [];
    let stagedCodeBlocks = [];
    let editingCodeIndex = -1;
    let codeEditor = null;
    let codeFallbackTextarea = null;
    const codeEditorPanel = composer.querySelector("[data-code-editor]");
    const codeTray = composer.querySelector("[data-code-tray]");
    const mdBar = composer.querySelector("[data-md-bar]");
    const mdTools = composer.querySelector("[data-md-tools]");
    const mdModeButtons = composer.querySelectorAll("[data-md-mode]");
    const mdPreview = composer.querySelector("[data-md-preview]");
    let composerViewMode = "edit";
    const selectedMentions = new Map();
    let uploadStatusText = "";
    let inlineHint;
    const maxImages = 15;
    const maxFiles = 10;
    const minPollOptions = 2;
    const maxPollOptions = 10;

    const showComposerHint = message => {
      if (!inlineHint) {
        inlineHint = document.createElement("div");
        inlineHint.className = "composer-inline-hint";
        inlineHint.setAttribute("role", "alert");
        (textarea?.closest(".composer-inputs") || textarea)?.insertAdjacentElement("afterend", inlineHint);
      }

      inlineHint.textContent = message;
      inlineHint.hidden = false;
      textarea?.classList.add("input-invalid");
    };

    const clearComposerHint = () => {
      if (inlineHint) {
        inlineHint.hidden = true;
      }
      textarea?.classList.remove("input-invalid");
    };

    const getEditorCode = () => {
      if (codeEditor) return codeEditor.getValue();
      if (codeFallbackTextarea) return codeFallbackTextarea.value;
      return "";
    };

    const setEditorCode = value => {
      if (codeEditor) {
        codeEditor.setValue(value || "");
      } else if (codeFallbackTextarea) {
        codeFallbackTextarea.value = value || "";
      }
    };

    const hasReplyPayload = () => {
      const text = textarea?.value.trim() || "";
      const editorText = codeEditorPanel && !codeEditorPanel.hidden ? getEditorCode().trim() : "";
      return text.length > 0
        || editorText.length > 0
        || stagedCodeBlocks.length > 0
        || selectedImages.length > 0
        || selectedFiles.length > 0
        || selectedSources.length > 0;
    };

    const validateReplyPayload = () => {
      if (!isReplyComposer || hasReplyPayload()) {
        clearComposerHint();
        return true;
      }

      showComposerHint("请输入回复内容，或添加代码/图片/文件后再回复。");
      textarea?.focus();
      return false;
    };

    const syncToggleStates = () => {
      imageTool?.classList.toggle("active", selectedImages.length > 0);
      imageTool?.setAttribute("aria-pressed", String(selectedImages.length > 0));
      fileTool?.classList.toggle("active", selectedFiles.length > 0 || selectedSources.length > 0);
      fileTool?.setAttribute("aria-pressed", String(selectedFiles.length > 0 || selectedSources.length > 0));
      const codeActive = Boolean((codeEditorPanel && !codeEditorPanel.hidden) || stagedCodeBlocks.length > 0);
      codeInsert?.classList.toggle("active", codeActive);
      codeInsert?.setAttribute("aria-pressed", String(codeActive));
      emojiToggle?.classList.toggle("active", Boolean(emojiPanel && !emojiPanel.hidden));
      emojiToggle?.setAttribute("aria-pressed", String(Boolean(emojiPanel && !emojiPanel.hidden)));
      mentionToggle?.classList.toggle("active", Boolean(mentionPanel && !mentionPanel.hidden));
      mentionToggle?.setAttribute("aria-pressed", String(Boolean(mentionPanel && !mentionPanel.hidden)));
      pollToggle?.classList.toggle("active", Boolean(pollEditor && !pollEditor.hidden));
      pollToggle?.setAttribute("aria-pressed", String(Boolean(pollEditor && !pollEditor.hidden)));
    };

    const escapeHtml = value => String(value || "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");

    const isSafeMarkdownUrl = url => {
      const trimmed = (url || "").trim();
      if (!trimmed) return false;
      if (trimmed.startsWith("/") && !trimmed.startsWith("//")) return true;
      return /^https?:\/\//i.test(trimmed);
    };

    const renderInlineMarkdown = raw => {
      const tokens = [];
      let escaped = escapeHtml(raw);
      escaped = escaped.replace(/`([^`\r\n]+)`/g, (_, inner) => {
        const idx = tokens.length;
        tokens.push(`<code class="md-inline">${inner}</code>`);
        return `\u0000MD${idx}\u0000`;
      });
      escaped = escaped.replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (full, text, href) => {
        const decodedHref = href.replace(/&amp;/g, "&");
        if (!isSafeMarkdownUrl(decodedHref)) return full;
        const idx = tokens.length;
        const ext = /^https?:\/\//i.test(decodedHref) ? ' target="_blank" rel="noopener noreferrer"' : "";
        tokens.push(`<a href="${escapeHtml(decodedHref)}"${ext}>${text}</a>`);
        return `\u0000MD${idx}\u0000`;
      });
      escaped = escaped.replace(/\*\*([^\r\n*]+?)\*\*/g, "<strong>$1</strong>");
      escaped = escaped.replace(/~~([^\r\n~]+?)~~/g, "<del>$1</del>");
      escaped = escaped.replace(/(^|[^*])\*([^\r\n*]+?)\*(?!\*)/g, "$1<em>$2</em>");
      for (let idx = tokens.length - 1; idx >= 0; idx -= 1) {
        escaped = escaped.split(`\u0000MD${idx}\u0000`).join(tokens[idx]);
      }
      return escaped;
    };

    const renderMarkdownText = markdown => {
      const lines = (markdown || "").replace(/\r\n/g, "\n").replace(/\r/g, "\n").split("\n");
      const out = [];
      let i = 0;
      const isTableDivider = line => /^\s*\|?[\s:-]+\|[\s|:-]*$/.test(line || "");
      const splitTable = line => line.trim().replace(/^\||\|$/g, "").split("|").map(cell => cell.trim());
      const isBlockStart = idx => {
        const line = lines[idx] || "";
        const trimmed = line.trim();
        return /^(\*{3,}|-{3,}|_{3,})\s*$/.test(trimmed)
          || /^(#{1,4})\s+(.+)$/.test(line)
          || line.startsWith(">")
          || /^[-*+]\s+/.test(line)
          || /^\d+\.\s+/.test(line)
          || (line.includes("|") && idx + 1 < lines.length && isTableDivider(lines[idx + 1]));
      };

      while (i < lines.length) {
        const line = lines[i];
        if (!line.trim()) { i += 1; continue; }
        if (/^(\*{3,}|-{3,}|_{3,})\s*$/.test(line.trim())) { out.push("<hr />"); i += 1; continue; }
        const heading = line.match(/^(#{1,4})\s+(.+?)\s*#*$/);
        if (heading) {
          const level = Math.min(4, heading[1].length);
          out.push(`<h${level}>${renderInlineMarkdown(heading[2])}</h${level}>`);
          i += 1;
          continue;
        }
        if (line.startsWith(">")) {
          const q = [];
          while (i < lines.length && lines[i].startsWith(">")) {
            q.push(renderInlineMarkdown(lines[i].slice(1).replace(/^ /, "")));
            i += 1;
          }
          out.push(`<blockquote>${q.join("<br />")}</blockquote>`);
          continue;
        }
        if (/^[-*+]\s+/.test(line)) {
          const items = [];
          while (i < lines.length && /^[-*+]\s+/.test(lines[i])) {
            const text = lines[i].replace(/^[-*+]\s+/, "");
            const task = text.match(/^\[( |x|X)\]\s*(.*)$/);
            if (task) {
              const checked = task[1].toLowerCase() === "x" ? "☑" : "☐";
              items.push(`<li class="md-task-item"><span class="md-task-box" aria-hidden="true">${checked}</span><span>${renderInlineMarkdown(task[2])}</span></li>`);
            } else {
              items.push(`<li>${renderInlineMarkdown(text)}</li>`);
            }
            i += 1;
          }
          out.push(`<ul>${items.join("")}</ul>`);
          continue;
        }
        if (/^\d+\.\s+/.test(line)) {
          const items = [];
          while (i < lines.length && /^\d+\.\s+/.test(lines[i])) {
            items.push(`<li>${renderInlineMarkdown(lines[i].replace(/^\d+\.\s+/, ""))}</li>`);
            i += 1;
          }
          out.push(`<ol>${items.join("")}</ol>`);
          continue;
        }
        if (line.includes("|") && i + 1 < lines.length && isTableDivider(lines[i + 1])) {
          const headers = splitTable(line);
          i += 2;
          const rows = [];
          while (i < lines.length && lines[i].trim() && lines[i].includes("|")) {
            const cells = splitTable(lines[i]);
            rows.push(`<tr>${headers.map((_, c) => `<td>${renderInlineMarkdown(cells[c] || "")}</td>`).join("")}</tr>`);
            i += 1;
          }
          out.push(`<div class="md-table-wrap"><table><thead><tr>${headers.map(h => `<th>${renderInlineMarkdown(h)}</th>`).join("")}</tr></thead><tbody>${rows.join("")}</tbody></table></div>`);
          continue;
        }
        const p = [];
        while (i < lines.length && lines[i].trim() && !isBlockStart(i)) {
          p.push(renderInlineMarkdown(lines[i]));
          i += 1;
        }
        if (p.length) out.push(`<p>${p.join("<br />")}</p>`);
      }

      return out.join("");
    };

    const renderComposerPreview = () => {
      if (!mdPreview || !textarea) return;
      const value = textarea.value || "";
      if (!value.trim()) {
        mdPreview.innerHTML = '<p class="composer-md-empty">暂无正文内容，切回「编辑」输入 Markdown 文本。</p>';
        return;
      }

      const blocks = [];
      let cursor = 0;
      while (cursor < value.length) {
        const fence = value.indexOf("```", cursor);
        if (fence < 0) {
          blocks.push({ isCode: false, text: value.slice(cursor) });
          break;
        }
        if (fence > cursor) {
          blocks.push({ isCode: false, text: value.slice(cursor, fence) });
        }
        const langEnd = value.indexOf("\n", fence + 3);
        if (langEnd < 0) {
          blocks.push({ isCode: false, text: value.slice(fence) });
          break;
        }
        const lang = value.slice(fence + 3, langEnd).trim().toLowerCase() || "text";
        const contentStart = langEnd + 1;
        const closeMatch = value.slice(contentStart).match(/(^|\n)```(?=\r?\n|$)/);
        if (!closeMatch) {
          blocks.push({ isCode: true, language: lang, text: value.slice(contentStart) });
          break;
        }
        const closePos = contentStart + closeMatch.index + (closeMatch[1] ? 1 : 0);
        blocks.push({ isCode: true, language: lang, text: value.slice(contentStart, closePos).replace(/\n$/, "") });
        cursor = closePos + 3;
        if (value[cursor] === "\r") cursor += 1;
        if (value[cursor] === "\n") cursor += 1;
      }

      mdPreview.innerHTML = "";
      blocks.forEach(block => {
        if (block.isCode) {
          const pre = buildPreviewCodeBlock(block.language, block.text, null);
          mdPreview.append(pre);
        } else if (block.text.trim()) {
          const part = document.createElement("div");
          part.innerHTML = renderMarkdownText(block.text);
          mdPreview.append(part);
        }
      });
    };

    const setComposerViewMode = mode => {
      composerViewMode = mode === "preview" ? "preview" : "edit";
      const isEdit = composerViewMode === "edit";
      mdModeButtons.forEach(button => {
        const active = button.dataset.mdMode === composerViewMode;
        button.classList.toggle("active", active);
        button.setAttribute("aria-selected", String(active));
      });
      if (textarea) textarea.hidden = !isEdit;
      if (mdPreview) {
        mdPreview.hidden = isEdit;
        if (!isEdit) renderComposerPreview();
      }
      if (mdBar) {
        const barHasSwitch = Boolean(mdBar.querySelector("[data-md-mode]"));
        if (barHasSwitch) {
          if (mdTools) mdTools.hidden = !isEdit;
        } else {
          mdBar.hidden = !isEdit;
        }
      }
    };

    const insertTextAtCursor = text => {
      if (!textarea) return;
      if (composerViewMode === "preview") {
        setComposerViewMode("edit");
      }
      const start = textarea.selectionStart ?? textarea.value.length;
      const end = textarea.selectionEnd ?? textarea.value.length;
      textarea.value = `${textarea.value.slice(0, start)}${text}${textarea.value.slice(end)}`;
      textarea.focus();
      textarea.selectionStart = textarea.selectionEnd = start + text.length;
    };

    const getPollOptionRows = () => Array.from(pollOptions?.querySelectorAll(".poll-option-input") || []);

    const updatePollAddState = rows => {
      if (!pollAdd) return;
      const atLimit = rows.length >= maxPollOptions;
      pollAdd.hidden = atLimit;
      pollAdd.disabled = atLimit;
      pollAdd.setAttribute("aria-disabled", String(atLimit));
    };

    const renumberPollOptions = () => {
      const rows = getPollOptionRows();
      rows.forEach((row, index) => {
        const number = index + 1;
        const label = row.querySelector("span");
        const input = row.querySelector("input");
        const count = row.querySelector("[data-count]");
        const remove = row.querySelector("[data-poll-option-remove]");

        if (label) label.textContent = `选项${number}`;
        if (count && input) count.textContent = `${input.value.length} / 25`;
        if (remove) {
          remove.hidden = rows.length <= minPollOptions;
          remove.disabled = rows.length <= minPollOptions;
          remove.setAttribute("aria-label", `移除选项${number}`);
        }
      });
      updatePollAddState(rows);
    };

    const updateOptionCounts = () => {
      getPollOptionRows().forEach(optionRow => {
        const option = optionRow.querySelector("input");
        const count = optionRow.querySelector("[data-count]");
        if (count && option) {
          count.textContent = `${option.value.length} / 25`;
        }
      });
      renumberPollOptions();
    };

    const createPollOptionInput = index => {
      const label = document.createElement("label");
      const title = document.createElement("span");
      const input = document.createElement("input");
      const count = document.createElement("em");
      const remove = document.createElement("button");

      label.className = "poll-option-input";
      title.textContent = `选项${index}`;
      input.name = "pollOptions";
      input.maxLength = 25;
      input.autocomplete = "off";
      count.dataset.count = "true";
      count.textContent = "0 / 25";
      remove.className = "poll-option-remove";
      remove.type = "button";
      remove.dataset.pollOptionRemove = "true";
      remove.setAttribute("aria-label", `移除选项${index}`);
      remove.textContent = "\u00d7";

      label.append(title, input, count, remove);
      return label;
    };

    const formatFileSize = size => {
      if (size < 1024) return `${size} B`;
      if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`;
      if (size < 1024 * 1024 * 1024) return `${(size / 1024 / 1024).toFixed(1)} MB`;
      return `${(size / 1024 / 1024 / 1024).toFixed(2)} GB`;
    };

    const updateUploadLabel = () => {
      if (label) {
        if (uploadStatusText) {
          label.textContent = uploadStatusText;
        } else if (selectedImages.length || selectedFiles.length || selectedSources.length || stagedCodeBlocks.length) {
          const parts = [];
          const fileCount = selectedFiles.length + selectedSources.length;
          if (selectedImages.length) parts.push(`${selectedImages.length} 张图片`);
          if (fileCount) parts.push(`${fileCount} 个文件`);
          if (stagedCodeBlocks.length) parts.push(`${stagedCodeBlocks.length} 段代码`);
          label.textContent = `已选择 ${parts.join("，")}`;
        } else {
          label.textContent = "未选择图片或文件";
        }
      }
    };

    const syncFileInput = (input, files) => {
      if (!input || typeof DataTransfer === "undefined") return;
      const transfer = new DataTransfer();
      files.forEach(file => transfer.items.add(file));
      input.files = transfer.files;
    };

    const updateImageToolState = () => {
      if (!imageTool) return;
      const isFull = selectedImages.length >= maxImages;
      imageTool.classList.toggle("is-disabled", isFull);
      imageTool.setAttribute("aria-disabled", String(isFull));
      imageTool.title = isFull ? "最多上传 15 张图片" : "上传图片";
    };

    const fileMetaFor = fileName => {
      const ext = fileName && fileName.includes(".")
        ? fileName.slice(fileName.lastIndexOf(".")).toLowerCase()
        : "";
      const badge = ext ? ext.slice(1, 5).toUpperCase() : "FILE";
      if (ext === ".pdf") return { badge, kind: "PDF 文档", tone: "tone-pdf" };
      if ([".xls", ".xlsx", ".xlsm", ".csv"].includes(ext)) return { badge, kind: "Excel 表格", tone: "tone-excel" };
      if ([".doc", ".docx"].includes(ext)) return { badge, kind: "Word 文档", tone: "tone-word" };
      if ([".ppt", ".pptx"].includes(ext)) return { badge, kind: "演示文稿", tone: "tone-ppt" };
      if ([".zip", ".rar", ".7z"].includes(ext)) return { badge, kind: "压缩包", tone: "tone-archive" };
      if (ext === ".txt") return { badge, kind: "文本文件", tone: "tone-text" };
      return { badge, kind: "附件", tone: "tone-text" };
    };

    const renderImagePreview = () => {
      if (!imagePreview) return;
      imagePreviewUrls.forEach(url => URL.revokeObjectURL(url));
      imagePreviewUrls = [];

      imagePreview.innerHTML = "";
      imagePreview.className = "composer-image-preview composer-media-tray";
      const list = selectedImages.slice(0, maxImages);
      imagePreview.hidden = list.length === 0;

      if (list.length === 0) {
        updateImageToolState();
        return;
      }

      const head = document.createElement("div");
      head.className = "composer-tray-head";
      const info = document.createElement("span");
      info.className = "composer-tray-title";
      info.innerHTML = `已选图片 <strong>${list.length}</strong> / ${maxImages}<em>· 点击缩略图可放大预览</em>`;
      const clearBtn = document.createElement("button");
      clearBtn.type = "button";
      clearBtn.className = "composer-tray-clear";
      clearBtn.textContent = "清空全部";
      clearBtn.addEventListener("click", () => {
        selectedImages = [];
        syncFileInput(imageInput, selectedImages);
        renderUploadPreviews();
      });
      head.append(info, clearBtn);

      const grid = document.createElement("div");
      grid.className = "composer-thumb-grid";

      const lightboxItems = list.map(file => {
        const url = URL.createObjectURL(file);
        imagePreviewUrls.push(url);
        return { src: url, name: file.name, downloadUrl: url };
      });

      list.forEach((file, index) => {
        const item = document.createElement("div");
        item.className = "composer-thumb-card";
        item.title = `${file.name} (${formatFileSize(file.size)}) · 点击放大预览`;

        const image = document.createElement("img");
        image.src = lightboxItems[index].src;
        image.alt = file.name;

        const caption = document.createElement("span");
        caption.className = "composer-thumb-name";
        caption.textContent = file.name;

        const remove = document.createElement("button");
        remove.className = "composer-thumb-remove";
        remove.type = "button";
        remove.setAttribute("aria-label", `移除 ${file.name}`);
        remove.textContent = "×";
        remove.addEventListener("click", event => {
          event.stopPropagation();
          selectedImages.splice(index, 1);
          syncFileInput(imageInput, selectedImages);
          renderUploadPreviews();
        });

        item.addEventListener("click", () => {
          window.openImageLightbox?.(lightboxItems, index);
        });

        item.append(image, caption, remove);
        grid.append(item);
      });

      if (list.length < maxImages && imageInput) {
        const addCard = document.createElement("button");
        addCard.type = "button";
        addCard.className = "composer-thumb-add";
        addCard.setAttribute("aria-label", "继续添加图片");
        addCard.innerHTML = "<span>+</span><em>继续添加</em>";
        addCard.addEventListener("click", () => imageInput.click());
        grid.append(addCard);
      }

      imagePreview.append(head, grid);
      updateImageToolState();
    };

    const renderFilePreview = () => {
      if (!filePreview) return;

      filePreview.innerHTML = "";
      filePreview.className = "composer-preview composer-file-tray";
      const totalFiles = selectedFiles.length + selectedSources.length;
      filePreview.hidden = totalFiles === 0;
      if (totalFiles === 0) return;

      const head = document.createElement("div");
      head.className = "composer-tray-head";
      const info = document.createElement("span");
      info.className = "composer-tray-title";
      info.innerHTML = `已选文件 <strong>${totalFiles}</strong> / ${maxFiles}<em>· 支持 PDF / Office / 压缩包 / 源码</em>`;

      const headActions = document.createElement("div");
      headActions.className = "composer-tray-actions";
      if (totalFiles < maxFiles && fileInput) {
        const addBtn = document.createElement("button");
        addBtn.type = "button";
        addBtn.className = "composer-tray-add";
        addBtn.textContent = "+ 继续添加";
        addBtn.addEventListener("click", () => fileInput.click());
        headActions.append(addBtn);
      }
      const clearBtn = document.createElement("button");
      clearBtn.type = "button";
      clearBtn.className = "composer-tray-clear";
      clearBtn.textContent = "清空全部";
      clearBtn.addEventListener("click", () => {
        selectedFiles = [];
        selectedSources = [];
        syncFileInput(fileInput, selectedFiles);
        renderUploadPreviews();
      });
      headActions.append(clearBtn);
      head.append(info, headActions);
      filePreview.append(head);

      if (selectedFiles.length > 0) {
        const grid = document.createElement("div");
        grid.className = "composer-file-grid";
        selectedFiles.slice(0, maxFiles).forEach((file, index) => {
          const meta = fileMetaFor(file.name);
          const item = document.createElement("div");
          item.className = "composer-file-chip";

          const badge = document.createElement("span");
          badge.className = `composer-file-badge ${meta.tone}`;
          badge.textContent = meta.badge;

          const body = document.createElement("div");
          body.className = "composer-file-info";
          const name = document.createElement("strong");
          name.title = file.name;
          name.textContent = file.name;
          const size = document.createElement("em");
          size.textContent = `${meta.kind} · ${formatFileSize(file.size)}`;
          body.append(name, size);

          const remove = document.createElement("button");
          remove.className = "composer-file-remove";
          remove.type = "button";
          remove.setAttribute("aria-label", `移除 ${file.name}`);
          remove.textContent = "×";
          remove.addEventListener("click", () => {
            selectedFiles.splice(index, 1);
            syncFileInput(fileInput, selectedFiles);
            renderUploadPreviews();
          });

          item.append(badge, body, remove);
          grid.append(item);
        });
        filePreview.append(grid);
      }

      selectedSources.slice(0, maxFiles).forEach((item, index) => {
        filePreview.append(renderSourcePreview(item, index));
      });
    };

    const customLanguagePattern = /^[A-Za-z][A-Za-z0-9_+#.-]{0,23}$/;

    const highlightNameFor = language => ({
      text: "plaintext",
      csharp: "csharp",
      c: "c",
      cpp: "cpp",
      java: "java",
      kotlin: "kotlin",
      python: "python",
      go: "go",
      rust: "rust",
      php: "php",
      ruby: "ruby",
      swift: "swift",
      objectivec: "objectivec",
      vbnet: "vbnet",
      lua: "lua",
      perl: "perl",
      r: "r",
      wasm: "wasm",
      javascript: "javascript",
      typescript: "typescript",
      html: "xml",
      css: "css",
      scss: "scss",
      less: "less",
      xml: "xml",
      markdown: "markdown",
      graphql: "graphql",
      sql: "sql",
      json: "json",
      yaml: "yaml",
      ini: "ini",
      shell: "bash",
      makefile: "makefile",
      diff: "diff"
    })[language] || "plaintext";

    const languageLabels = {
      text: "纯文本",
      csharp: "C#",
      c: "C",
      cpp: "C++",
      java: "Java",
      kotlin: "Kotlin",
      python: "Python",
      go: "Go",
      rust: "Rust",
      php: "PHP",
      ruby: "Ruby",
      swift: "Swift",
      objectivec: "Objective-C",
      vbnet: "VB.NET",
      lua: "Lua",
      perl: "Perl",
      r: "R",
      wasm: "WebAssembly",
      javascript: "JavaScript",
      typescript: "TypeScript",
      html: "HTML",
      css: "CSS",
      scss: "SCSS",
      less: "Less",
      xml: "XML",
      markdown: "Markdown",
      graphql: "GraphQL",
      sql: "SQL",
      json: "JSON",
      yaml: "YAML",
      ini: "INI / TOML",
      shell: "Shell",
      makefile: "Makefile",
      diff: "Diff"
    };

    const normalizeLanguageKey = language => {
      const raw = (language || "").trim();
      if (!raw) return "text";
      const value = raw.toLowerCase();
      if (value === "auto") return "text";
      const aliases = {
        "c#": "csharp",
        cs: "csharp",
        "c++": "cpp",
        cxx: "cpp",
        js: "javascript",
        jsx: "javascript",
        node: "javascript",
        ts: "typescript",
        tsx: "typescript",
        py: "python",
        golang: "go",
        rs: "rust",
        kt: "kotlin",
        kts: "kotlin",
        rb: "ruby",
        objc: "objectivec",
        "objective-c": "objectivec",
        vb: "vbnet",
        "vb.net": "vbnet",
        pl: "perl",
        yml: "yaml",
        toml: "ini",
        conf: "ini",
        env: "ini",
        md: "markdown",
        gql: "graphql",
        sass: "scss",
        make: "makefile",
        patch: "diff",
        sh: "shell",
        bash: "shell",
        zsh: "shell",
        ps1: "shell",
        powershell: "shell",
        plaintext: "text",
        plain: "text",
        txt: "text",
        htm: "html",
        vue: "html"
      };
      const normalized = aliases[value] || value;
      if (languageLabels[normalized]) return normalized;
      return customLanguagePattern.test(raw) ? raw : "text";
    };

    const labelForLanguage = language => {
      if (language === "auto") return "自动识别";
      const normalized = normalizeLanguageKey(language);
      return languageLabels[normalized] || normalized;
    };

    const detectLanguageFromCode = rawCode => {
      const sample = (rawCode || "").trim();
      if (!sample || sample.length < 4 || !window.hljs?.highlightAuto) return null;
      const snippet = sample.length > 4000 ? sample.slice(0, 4000) : sample;
      try {
        const subset = [
          "csharp", "c", "cpp", "java", "kotlin", "python", "go", "rust",
          "php", "ruby", "swift", "objectivec", "vbnet", "lua", "perl", "r",
          "javascript", "typescript", "xml", "css", "scss", "less", "markdown",
          "graphql", "sql", "json", "yaml", "ini", "bash", "makefile", "diff"
        ];
        const result = window.hljs.highlightAuto(snippet, subset);
        if (!result?.language || (result.relevance ?? 0) < 3) return null;
        if (result.language === "xml" && /<!doctype\s+html|<html\b|<head\b|<body\b|<div\b|<script\b|<style\b/i.test(snippet)) {
          return "html";
        }
        return normalizeLanguageKey(result.language);
      } catch {
        return null;
      }
    };

    const buildPreviewCodeBlock = (language, rawText, options) => {
      const safeLang = normalizeLanguageKey(language);
      const text = (rawText || "").replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
      const lines = text.length ? text.split("\n") : [];
      const limit = options?.previewLimit || 10;
      const collapsed = lines.length > limit;
      const block = document.createElement("div");
      block.className = "code-block";
      block.dataset.codeBlock = "true";
      block.dataset.highlight = highlightNameFor(safeLang);
      block.dataset.langLabel = labelForLanguage(safeLang);
      if (collapsed) block.dataset.collapsed = "true";

      const bar = document.createElement("div");
      bar.className = "code-block-bar";
      const languageName = document.createElement("span");
      languageName.className = "code-block-lang";
      languageName.textContent = labelForLanguage(safeLang);
      bar.append(languageName);

      if (options?.fileName) {
        const fileName = document.createElement("span");
        fileName.className = "code-block-file";
        fileName.textContent = options.fileName;
        bar.append(fileName);
      }

      const lineCountLabel = document.createElement("span");
      lineCountLabel.className = "code-block-lines";
      lineCountLabel.dataset.codeLineCount = "true";
      lineCountLabel.textContent = `共 ${lines.length} 行`;
      bar.append(lineCountLabel);

      const actions = document.createElement("span");
      actions.className = "code-block-actions";
      if (options?.onEdit) {
        const edit = document.createElement("button");
        edit.type = "button";
        edit.dataset.skipChunkUpload = "true";
        edit.textContent = "编辑";
        edit.addEventListener("click", options.onEdit);
        actions.append(edit);
      }
      if (options?.showCopy !== false) {
        const copy = document.createElement("button");
        copy.type = "button";
        copy.dataset.copyCode = "true";
        copy.textContent = "复制";
        actions.append(copy);
      }
      if (options?.onRemove) {
        const remove = document.createElement("button");
        remove.type = "button";
        remove.dataset.skipChunkUpload = "true";
        remove.className = "code-block-remove";
        remove.textContent = "移除";
        remove.addEventListener("click", options.onRemove);
        actions.append(remove);
      }
      bar.append(actions);

      block.dataset.previewLines = String(limit);
      block.dataset.totalLines = String(lines.length);
      const visibleLines = collapsed ? lines.slice(0, limit) : lines;
      const body = document.createElement("div");
      body.className = "code-block-body";
      const gutter = document.createElement("span");
      gutter.className = "code-line-numbers";
      gutter.setAttribute("aria-hidden", "true");
      gutter.dataset.codeLines = "true";
      gutter.textContent = visibleLines.map((_, idx) => idx + 1).join("\n");
      const code = document.createElement("code");
      code.className = `hljs language-${block.dataset.highlight}`;
      code.textContent = visibleLines.join("\n");
      body.append(gutter, code);

      const source = document.createElement("textarea");
      source.hidden = true;
      source.readOnly = true;
      source.tabIndex = -1;
      source.dataset.codeSource = "true";
      source.value = text;
      block.append(bar, body);
      if (collapsed) {
        const toggle = document.createElement("button");
        toggle.type = "button";
        toggle.className = "code-block-expand-bar";
        toggle.dataset.codeToggle = "true";
        toggle.textContent = `展开剩余 ${lines.length - limit} 行（共 ${lines.length} 行）`;
        block.append(toggle);
      }
      block.append(source);
      window.highlightForumCode?.(block, collapsed);
      return block;
    };

    const renderSourcePreview = (item, index) => {
      const text = item.text.replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
      const lines = text.length ? text.split("\n") : [];
      const limit = 10;
      const collapsed = lines.length > limit;
      const block = document.createElement("div");
      block.className = "code-block";
      block.dataset.codeBlock = "true";
      block.dataset.highlight = highlightNameFor(item.language);
      block.dataset.langLabel = languageLabels[item.language] || "纯文本";
      block.dataset.fileName = item.file.name;
      block.dataset.previewLines = String(limit);
      block.dataset.totalLines = String(lines.length);
      if (collapsed) block.dataset.collapsed = "true";

      const bar = document.createElement("div");
      bar.className = "code-block-bar";
      const languageName = document.createElement("span");
      languageName.className = "code-block-lang";
      languageName.textContent = languageLabels[item.language] || "纯文本";
      const fileName = document.createElement("span");
      fileName.className = "code-block-file";
      fileName.textContent = item.file.name;
      const lineCountLabel = document.createElement("span");
      lineCountLabel.className = "code-block-lines";
      lineCountLabel.dataset.codeLineCount = "true";
      lineCountLabel.textContent = `共 ${lines.length} 行`;
      const actions = document.createElement("span");
      actions.className = "code-block-actions";
      const fullscreen = document.createElement("button");
      fullscreen.type = "button";
      fullscreen.dataset.codeFullscreen = "true";
      fullscreen.textContent = "全屏阅读";
      actions.append(fullscreen);
      const copy = document.createElement("button");
      copy.type = "button";
      copy.dataset.copyCode = "true";
      copy.textContent = "复制";
      actions.append(copy);
      const remove = document.createElement("button");
      remove.type = "button";
      remove.dataset.skipChunkUpload = "true";
      remove.className = "code-block-remove";
      remove.textContent = "移除";
      remove.addEventListener("click", () => {
        selectedSources.splice(index, 1);
        renderUploadPreviews();
      });
      actions.append(remove);
      bar.append(languageName, fileName, lineCountLabel, actions);

      const visibleLines = collapsed ? lines.slice(0, limit) : lines;
      const body = document.createElement("div");
      body.className = "code-block-body";
      const gutter = document.createElement("span");
      gutter.className = "code-line-numbers";
      gutter.setAttribute("aria-hidden", "true");
      gutter.dataset.codeLines = "true";
      gutter.textContent = visibleLines.map((_, idx) => idx + 1).join("\n");
      const code = document.createElement("code");
      code.className = `hljs language-${block.dataset.highlight}`;
      code.textContent = visibleLines.join("\n");
      body.append(gutter, code);
      const source = document.createElement("textarea");
      source.hidden = true;
      source.readOnly = true;
      source.tabIndex = -1;
      source.dataset.codeSource = "true";
      source.value = text;
      block.append(bar, body);
      if (collapsed) {
        const toggle = document.createElement("button");
        toggle.type = "button";
        toggle.className = "code-block-expand-bar";
        toggle.dataset.codeToggle = "true";
        toggle.textContent = `展开剩余 ${lines.length - limit} 行（共 ${lines.length} 行）`;
        block.append(toggle);
      }
      block.append(source);
      window.highlightForumCode?.(block, collapsed);
      return block;
    };

    const renderUploadPreviews = () => {
      updateUploadLabel();
      renderImagePreview();
      renderFilePreview();
      syncToggleStates();
    };

    const syncMentionInputs = () => {
      composer.querySelectorAll("[data-mention-token]").forEach(input => input.remove());
      selectedMentions.forEach((_, id) => {
        const input = document.createElement("input");
        input.type = "hidden";
        input.name = "mentionedUserIds";
        input.value = id;
        input.dataset.mentionToken = "true";
        composer.append(input);
      });
    };

    const renderMentionChips = () => {
      if (!mentionChips) return;
      mentionChips.innerHTML = "";
      mentionChips.hidden = selectedMentions.size === 0;

      selectedMentions.forEach((user, id) => {
        const chip = document.createElement("button");
        chip.type = "button";
        chip.className = "mention-chip";
        const name = document.createElement("span");
        const userNo = document.createElement("em");
        const close = document.createElement("strong");
        name.textContent = `@${user.displayName}`;
        userNo.textContent = user.userName;
        close.setAttribute("aria-hidden", "true");
        close.textContent = "×";
        chip.append(name, userNo, close);
        chip.addEventListener("click", () => {
          selectedMentions.delete(id);
          mentionUsers.forEach(item => {
            if (item.dataset.userId === id) {
              item.classList.remove("selected");
            }
          });
          renderMentionChips();
          syncMentionInputs();
        });
        mentionChips.append(chip);
      });
    };

    const applyMentionFilter = () => {
      const query = mentionSearch?.value.trim().toLowerCase() || "";
      mentionUsers.forEach(button => {
        const haystack = `${button.dataset.displayName || ""} ${button.dataset.userName || ""}`.toLowerCase();
        button.hidden = query.length > 0 && !haystack.includes(query);
      });
    };

    const positionMentionPanel = () => {
      if (!mentionPanel || !mentionToggle) return;

      const hostRect = composer.getBoundingClientRect();
      const triggerRect = mentionToggle.getBoundingClientRect();
      const panelWidth = Math.min(340, Math.max(0, hostRect.width));
      const triggerCenter = triggerRect.left - hostRect.left + triggerRect.width / 2;
      const maxLeft = Math.max(0, hostRect.width - panelWidth);
      const left = Math.max(0, Math.min(triggerCenter - panelWidth / 2, maxLeft));
      const top = triggerRect.bottom - hostRect.top + 8;
      const caretLeft = Math.max(18, Math.min(panelWidth - 18, triggerCenter - left - 7));

      mentionPanel.style.setProperty("--mention-panel-left", `${Math.round(left)}px`);
      mentionPanel.style.setProperty("--mention-panel-top", `${Math.round(top)}px`);
      mentionPanel.style.setProperty("--mention-panel-caret-left", `${Math.round(caretLeft)}px`);
    };

    const positionEmojiPanel = () => {
      if (!emojiPanel || !emojiToggle) return;

      const hostRect = composer.getBoundingClientRect();
      const triggerRect = emojiToggle.getBoundingClientRect();
      const panelWidth = Math.min(520, Math.max(0, hostRect.width));
      const triggerCenter = triggerRect.left - hostRect.left + triggerRect.width / 2;
      const maxLeft = Math.max(0, hostRect.width - panelWidth);
      const left = Math.max(0, Math.min(triggerCenter - panelWidth / 2, maxLeft));
      const top = triggerRect.bottom - hostRect.top + 8;
      const caretLeft = Math.max(18, Math.min(panelWidth - 18, triggerCenter - left - 7));

      emojiPanel.style.setProperty("--emoji-panel-left", `${Math.round(left)}px`);
      emojiPanel.style.setProperty("--emoji-panel-top", `${Math.round(top)}px`);
      emojiPanel.style.setProperty("--emoji-panel-caret-left", `${Math.round(caretLeft)}px`);
    };

    const readUploadError = async response => {
      try {
        const data = await response.json();
        return data.message || data.Message || `上传失败：${response.status}`;
      } catch {
        return `上传失败：${response.status}`;
      }
    };

    const uploadFileInChunks = async (file, displayKind, onProgress) => {
      const startResponse = await fetch("/api/uploads/sessions", {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          fileName: file.name,
          contentType: file.type || "application/octet-stream",
          fileSize: file.size,
          displayKind
        })
      });

      if (!startResponse.ok) {
        throw new Error(await readUploadError(startResponse));
      }

      const session = await startResponse.json();
      const uploadId = session.uploadId || session.UploadId;
      const chunkSize = Number(session.chunkSizeBytes || session.ChunkSizeBytes || 64 * 1024 * 1024);
      const totalChunks = Number(session.totalChunks || session.TotalChunks || Math.ceil(file.size / chunkSize));
      if (!uploadId || !chunkSize || !totalChunks) {
        throw new Error("上传任务创建失败，请刷新页面后重试。");
      }

      for (let index = 0; index < totalChunks; index += 1) {
        const start = index * chunkSize;
        const end = Math.min(start + chunkSize, file.size);
        const chunkResponse = await fetch(`/api/uploads/${encodeURIComponent(uploadId)}/chunks/${index}`, {
          method: "PUT",
          credentials: "same-origin",
          headers: { "Content-Type": "application/octet-stream" },
          body: file.slice(start, end)
        });

        if (!chunkResponse.ok) {
          throw new Error(await readUploadError(chunkResponse));
        }

        onProgress(end);
      }

      const completeResponse = await fetch(`/api/uploads/${encodeURIComponent(uploadId)}/complete`, {
        method: "POST",
        credentials: "same-origin"
      });

      if (!completeResponse.ok) {
        throw new Error(await readUploadError(completeResponse));
      }

      return uploadId;
    };

    const appendUploadToken = (name, value) => {
      const input = document.createElement("input");
      input.type = "hidden";
      input.name = name;
      input.value = value;
      input.dataset.uploadToken = "true";
      composer.append(input);
    };

    const setUploadDisabled = disabled => {
      if (imageInput) imageInput.disabled = disabled;
      if (fileInput) fileInput.disabled = disabled;
      if (submitButton) submitButton.disabled = disabled;
      composer.querySelectorAll(".icon-tool").forEach(tool => {
        tool.classList.toggle("is-disabled", disabled);
        tool.setAttribute("aria-disabled", String(disabled));
      });
    };

    const submitWithChunkUploads = async event => {
      if (event.submitter?.dataset?.skipChunkUpload === "true") {
        return;
      }

      if (composer.dataset.chunkSubmitting === "true") {
        return;
      }

      commitCodeEditor();
      if (!validateReplyPayload()) {
        event.preventDefault();
        return;
      }

      const uploadItems = [
        ...selectedImages.map(file => ({ file, displayKind: "image", fieldName: "uploadedImages" })),
        ...selectedFiles.map(file => ({ file, displayKind: "file", fieldName: "uploadedFiles" })),
        ...selectedSources.map(item => ({
          file: item.file,
          displayKind: "source",
          fieldName: "uploadedSources",
          language: item.language || "text"
        }))
      ];

      if (uploadItems.length === 0) {
        return;
      }

      event.preventDefault();
      if (!composer.checkValidity()) {
        composer.reportValidity();
        return;
      }

      composer.querySelectorAll("[data-upload-token]").forEach(input => input.remove());
      const totalBytes = Math.max(1, uploadItems.reduce((total, item) => total + item.file.size, 0));
      let uploadedBytes = 0;
      const originalButtonText = submitButton?.textContent || "";

      try {
        setUploadDisabled(true);
        label?.classList.add("uploading");
        if (submitButton) submitButton.textContent = "上传中";

        for (const item of uploadItems) {
          let lastLoaded = 0;
          uploadStatusText = `正在上传 ${item.file.name} · 0%`;
          updateUploadLabel();
          const uploadId = await uploadFileInChunks(item.file, item.displayKind, loaded => {
            uploadedBytes += Math.max(0, loaded - lastLoaded);
            lastLoaded = loaded;
            const percent = Math.min(99, Math.round(uploadedBytes / totalBytes * 100));
            uploadStatusText = `正在上传 ${item.file.name} · ${percent}%`;
            updateUploadLabel();
          });
          appendUploadToken(item.fieldName, item.language ? `${uploadId}|${item.language}` : uploadId);
        }

        uploadStatusText = "上传完成，正在发布...";
        updateUploadLabel();
        composer.dataset.chunkSubmitting = "true";
        HTMLFormElement.prototype.submit.call(composer);
      } catch (error) {
        uploadStatusText = "";
        label?.classList.remove("uploading");
        setUploadDisabled(false);
        if (submitButton) submitButton.textContent = originalButtonText;
        renderUploadPreviews();
        alert(error?.message || "上传失败，请重试。");
      }
    };

    imageTool?.addEventListener("click", event => {
      if (selectedImages.length >= maxImages) {
        event.preventDefault();
      }
    });

    imageInput?.addEventListener("change", () => {
      const incoming = Array.from(imageInput.files || []);
      if (incoming.length) {
        selectedImages = selectedImages.concat(incoming).slice(0, maxImages);
        syncFileInput(imageInput, selectedImages);
      }
      clearComposerHint();
      renderUploadPreviews();
    });

    const sourceExtensions = new Set(["c", "cc", "cpp", "cs", "css", "go", "h", "hpp", "html", "java", "js", "json", "jsx", "kt", "lua", "md", "php", "ps1", "py", "rb", "rs", "sh", "sql", "swift", "ts", "tsx", "vue", "xml", "yaml", "yml"]);
    const inlineByteLimit = 1048576;
    const languageByExtension = {
      cs: "csharp",
      c: "c",
      h: "c",
      cpp: "cpp",
      cc: "cpp",
      cxx: "cpp",
      hpp: "cpp",
      hh: "cpp",
      java: "java",
      kt: "kotlin",
      kts: "kotlin",
      js: "javascript",
      jsx: "javascript",
      mjs: "javascript",
      ts: "typescript",
      tsx: "typescript",
      py: "python",
      go: "go",
      rs: "rust",
      php: "php",
      rb: "ruby",
      swift: "swift",
      m: "objectivec",
      mm: "objectivec",
      vb: "vbnet",
      lua: "lua",
      pl: "perl",
      r: "r",
      wasm: "wasm",
      sql: "sql",
      html: "html",
      htm: "html",
      vue: "html",
      css: "css",
      scss: "scss",
      sass: "scss",
      less: "less",
      json: "json",
      xml: "xml",
      yaml: "yaml",
      yml: "yaml",
      ini: "ini",
      toml: "ini",
      gql: "graphql",
      graphql: "graphql",
      diff: "diff",
      patch: "diff",
      sh: "shell",
      bash: "shell",
      ps1: "shell",
      zsh: "shell"
    };
    const codeMirrorMode = {
      text: null,
      csharp: "text/x-csharp",
      c: "text/x-csrc",
      cpp: "text/x-c++src",
      java: "text/x-java",
      kotlin: "text/x-java",
      objectivec: "text/x-c++src",
      javascript: "javascript",
      typescript: "text/typescript",
      python: "python",
      go: "text/x-go",
      sql: "text/x-sql",
      html: "htmlmixed",
      css: "css",
      scss: "css",
      less: "css",
      json: "application/json",
      xml: "xml",
      shell: "shell"
    };

    const readInlineSource = file => new Promise(resolve => {
      const extension = file.name.includes(".") ? file.name.split(".").pop().toLowerCase() : "";
      if (!sourceExtensions.has(extension) || file.size <= 0 || file.size > inlineByteLimit) {
        resolve(null);
        return;
      }

      const reader = new FileReader();
      reader.onload = () => {
        const bytes = new Uint8Array(reader.result || []);
        if (bytes.includes(0)) {
          resolve(null);
          return;
        }

        try {
          const text = new TextDecoder("utf-8", { fatal: true }).decode(bytes);
          resolve({ file, language: languageByExtension[extension] || "text", text });
        } catch {
          resolve(null);
        }
      };
      reader.onerror = () => resolve(null);
      reader.readAsArrayBuffer(file);
    });

    const languagePicker = composer.querySelector("[data-language-picker]");
    const languageTrigger = languagePicker?.querySelector("[data-language-trigger]");
    const languageDot = languagePicker?.querySelector("[data-language-dot]");
    const languageLabelSpan = languagePicker?.querySelector("[data-language-label]");
    const languageMenu = languagePicker?.querySelector("[data-language-menu]");
    const languageSearch = languagePicker?.querySelector("[data-language-search]");
    const languageQuick = languagePicker?.querySelector("[data-language-quick]");
    const languageRecentBox = languagePicker?.querySelector("[data-language-recent]");
    const languageGroups = languageMenu ? Array.from(languageMenu.querySelectorAll("[data-language-group]")) : [];
    const languageOptions = languageMenu ? Array.from(languageMenu.querySelectorAll("[data-language-value]")) : [];
    const languageCustomBtn = languagePicker?.querySelector("[data-language-custom]");
    const codeEditorHeading = codeEditorPanel?.querySelector("[data-code-editor-heading]");
    const codeEditorLines = codeEditorPanel?.querySelector("[data-code-editor-lines]");
    const codeEditorCancel = codeEditorPanel?.querySelector("[data-code-editor-cancel]");
    const codeEditorSave = codeEditorPanel?.querySelector("[data-code-editor-save]");
    const codeEditorHost = codeEditorPanel?.querySelector("[data-code-editor-host]");
    const recentLangStorageKey = "websystem.recentCodeLangs";
    const defaultRecentLangs = ["csharp", "sql", "python", "javascript"];
    let detectedEditorLanguage = null;
    let detectTimer = null;

    const readRecentLanguages = () => {
      try {
        const parsed = JSON.parse(localStorage.getItem(recentLangStorageKey) || "null");
        if (Array.isArray(parsed) && parsed.length > 0) {
          return parsed.map(normalizeLanguageKey).filter((v, i, arr) => v && arr.indexOf(v) === i).slice(0, 5);
        }
      } catch {}
      return defaultRecentLangs.slice();
    };

    const rememberRecentLanguage = language => {
      if (!language || language === "auto") return;
      const normalized = normalizeLanguageKey(language);
      const next = [normalized, ...readRecentLanguages().filter(item => item !== normalized)].slice(0, 5);
      try {
        localStorage.setItem(recentLangStorageKey, JSON.stringify(next));
      } catch {}
    };

    const resolveEffectiveLanguage = () => {
      const selected = (sourceLanguage?.value || "auto").trim();
      if (selected === "auto") {
        return detectedEditorLanguage || detectLanguageFromCode(getEditorCode()) || "text";
      }
      return normalizeLanguageKey(selected);
    };

    const renderRecentLanguageChips = () => {
      if (!languageRecentBox) return;
      const current = (sourceLanguage?.value || "auto").trim();
      const chips = ["auto", ...readRecentLanguages()];
      languageRecentBox.innerHTML = "";
      chips.forEach(value => {
        const chip = document.createElement("button");
        chip.type = "button";
        chip.className = "code-language-chip";
        chip.dataset.languagePick = value;
        const active = value === "auto" ? current === "auto" : normalizeLanguageKey(current) === value && current !== "auto";
        chip.setAttribute("aria-selected", active ? "true" : "false");
        chip.textContent = value === "auto" ? "自动识别" : labelForLanguage(value);
        languageRecentBox.append(chip);
      });
    };

    const closeLanguageMenu = () => {
      if (!languageMenu || !languageTrigger) return;
      languageMenu.hidden = true;
      languageTrigger.setAttribute("aria-expanded", "false");
    };

    const filterLanguageOptions = () => {
      const rawQuery = (languageSearch?.value || "").trim();
      const query = rawQuery.toLowerCase();
      if (languageQuick) {
        languageQuick.hidden = query.length > 0;
      }

      let exactMatch = false;
      languageOptions.forEach(option => {
        const val = (option.dataset.languageValue || "").toLowerCase();
        const label = (option.textContent || "").trim().toLowerCase();
        const haystack = `${label} ${val} ${option.dataset.languageAlias || ""}`.toLowerCase();
        if (query && (val === query || label === query)) {
          exactMatch = true;
        }
        option.hidden = query.length > 0 && !haystack.includes(query);
      });

      languageGroups.forEach(group => {
        const hasVisible = Array.from(group.querySelectorAll("[data-language-value]")).some(opt => !opt.hidden);
        group.hidden = !hasVisible;
      });

      if (languageCustomBtn) {
        const candidate = rawQuery.replace(/[^A-Za-z0-9_+#.-]/g, "").slice(0, 24);
        if (query && !exactMatch && customLanguagePattern.test(candidate)) {
          languageCustomBtn.dataset.customLanguage = candidate;
          languageCustomBtn.textContent = `+ 使用自定义语言「${candidate}」（回车选用）`;
          languageCustomBtn.hidden = false;
        } else {
          delete languageCustomBtn.dataset.customLanguage;
          languageCustomBtn.hidden = true;
        }
      }
    };

    const placeLanguageMenu = () => {
      if (!languageMenu || !languagePicker) return;
      languageMenu.style.left = "0";
      languageMenu.style.right = "auto";
      const bounds = (languagePicker.closest(".code-editor-panel") || languagePicker.closest(".composer-body") || languagePicker.closest("[data-composer]") || languagePicker).getBoundingClientRect();
      const rect = languageMenu.getBoundingClientRect();
      if (rect.right > bounds.right - 8) {
        languageMenu.style.left = "auto";
        languageMenu.style.right = "0";
      }
    };

    const updateEditorLineCount = () => {
      if (!codeEditorLines) return;
      const raw = getEditorCode().replace(/\r\n/g, "\n").replace(/\r/g, "\n");
      const trimmed = raw.replace(/\n$/, "");
      const count = trimmed.trim().length > 0 ? trimmed.split("\n").length : 0;
      codeEditorLines.textContent = count > 10 ? `共 ${count} 行 · 发布后默认折叠为 10 行` : `共 ${count} 行`;
    };

    const updateEditorLanguage = () => {
      const selected = (sourceLanguage?.value || "auto").trim();
      const isAuto = selected === "auto";
      const effective = isAuto ? (detectedEditorLanguage || "text") : normalizeLanguageKey(selected);
      if (sourceLanguage) sourceLanguage.value = isAuto ? "auto" : effective;
      if (languageDot) {
        languageDot.classList.toggle("is-auto", isAuto);
      }
      if (languageLabelSpan) {
        languageLabelSpan.textContent = isAuto
          ? (detectedEditorLanguage ? `自动 · ${labelForLanguage(detectedEditorLanguage)}` : "自动识别")
          : labelForLanguage(effective);
      }
      languageOptions.forEach(option => {
        option.setAttribute("aria-selected", !isAuto && option.dataset.languageValue === effective ? "true" : "false");
      });
      renderRecentLanguageChips();
      if (codeEditor) {
        codeEditor.setOption("mode", codeMirrorMode[effective] || null);
        codeEditor.setSize("100%", null);
      }
    };

    const scheduleAutoDetect = () => {
      clearTimeout(detectTimer);
      detectTimer = setTimeout(() => {
        if ((sourceLanguage?.value || "auto") !== "auto") return;
        const next = detectLanguageFromCode(getEditorCode());
        if (next !== detectedEditorLanguage) {
          detectedEditorLanguage = next;
          updateEditorLanguage();
        }
      }, 140);
    };

    const selectEditorLanguage = value => {
      if (!sourceLanguage) return;
      if (value === "auto") {
        sourceLanguage.value = "auto";
        detectedEditorLanguage = detectLanguageFromCode(getEditorCode());
      } else {
        const normalized = normalizeLanguageKey(value);
        sourceLanguage.value = normalized;
        rememberRecentLanguage(normalized);
      }
      closeLanguageMenu();
      updateEditorLanguage();
    };

    const updateEditorHeader = () => {
      if (codeEditorHeading) {
        codeEditorHeading.textContent = editingCodeIndex >= 0 ? `编辑代码块 #${editingCodeIndex + 1}` : "添加代码块";
      }
      if (codeEditorSave) {
        codeEditorSave.textContent = editingCodeIndex >= 0 ? "保存修改" : "放入代码窗口";
      }
      updateEditorLanguage();
      updateEditorLineCount();
    };

    const ensureCodeEditor = () => {
      if (!codeEditorPanel || !codeEditorHost) return null;
      if (codeEditor) return codeEditor;
      if (window.CodeMirror) {
        codeEditor = window.CodeMirror(codeEditorHost, {
          value: "",
          mode: codeMirrorMode[sourceLanguage?.value || "text"] || null,
          lineNumbers: true,
          lineWrapping: false,
          indentUnit: 4,
          viewportMargin: 20
        });
        codeEditor.setSize("100%", null);
        codeEditor.on("change", () => {
          updateEditorLineCount();
          scheduleAutoDetect();
          clearComposerHint();
        });
        return codeEditor;
      }
      if (!codeFallbackTextarea) {
        codeFallbackTextarea = document.createElement("textarea");
        codeFallbackTextarea.className = "code-editor-fallback";
        codeFallbackTextarea.rows = 6;
        codeFallbackTextarea.spellcheck = false;
        codeFallbackTextarea.placeholder = "在此粘贴或输入代码（支持自动识别语言，仅展示在独立代码窗口）...";
        codeFallbackTextarea.addEventListener("input", () => {
          updateEditorLineCount();
          scheduleAutoDetect();
          clearComposerHint();
        });
        codeEditorHost.append(codeFallbackTextarea);
      }
      return null;
    };

    const focusCodeEditor = () => {
      if (codeEditor) {
        codeEditor.refresh();
        codeEditor.focus();
      } else if (codeFallbackTextarea) {
        codeFallbackTextarea.focus();
      }
    };

    const syncCodeBlockInputs = () => {
      composer.querySelectorAll("[data-code-block-field]").forEach(input => input.remove());
      stagedCodeBlocks.forEach(item => {
        const langInput = document.createElement("input");
        langInput.type = "hidden";
        langInput.name = "codeBlockLanguage";
        langInput.value = normalizeLanguageKey(item.language);
        langInput.dataset.codeBlockField = "true";

        const contentInput = document.createElement("input");
        contentInput.type = "hidden";
        contentInput.name = "codeBlockContent";
        contentInput.value = item.code;
        contentInput.dataset.codeBlockField = "true";

        composer.append(langInput, contentInput);
      });
    };

    const openCodeEditorFor = (index = -1) => {
      if (!codeEditorPanel) return;
      editingCodeIndex = index;
      codeEditorPanel.hidden = false;
      ensureCodeEditor();
      if (index >= 0 && stagedCodeBlocks[index]) {
        const existing = stagedCodeBlocks[index];
        detectedEditorLanguage = null;
        if (sourceLanguage) sourceLanguage.value = normalizeLanguageKey(existing.language);
        setEditorCode(existing.code);
      } else {
        detectedEditorLanguage = null;
        if (sourceLanguage) sourceLanguage.value = "auto";
        setEditorCode("");
      }
      updateEditorHeader();
      syncToggleStates();
      focusCodeEditor();
    };

    const closeCodeEditor = () => {
      if (!codeEditorPanel) return;
      editingCodeIndex = -1;
      setEditorCode("");
      codeEditorPanel.hidden = true;
      closeLanguageMenu();
      updateEditorLineCount();
      syncToggleStates();
    };

    const renderCodeTray = () => {
      if (!codeTray) return;
      codeTray.innerHTML = "";
      codeTray.hidden = stagedCodeBlocks.length === 0;
      syncCodeBlockInputs();
      updateUploadLabel();
      syncToggleStates();
      if (stagedCodeBlocks.length === 0) return;

      const head = document.createElement("div");
      head.className = "composer-tray-head";
      const info = document.createElement("span");
      info.className = "composer-tray-title";
      info.innerHTML = `代码预览窗口 <strong>${stagedCodeBlocks.length}</strong> 段`;

      const headActions = document.createElement("div");
      headActions.className = "composer-tray-actions";
      const addBtn = document.createElement("button");
      addBtn.type = "button";
      addBtn.className = "composer-tray-add";
      addBtn.dataset.skipChunkUpload = "true";
      addBtn.textContent = "+ 添加代码";
      addBtn.addEventListener("click", () => openCodeEditorFor(-1));

      const clearBtn = document.createElement("button");
      clearBtn.type = "button";
      clearBtn.className = "composer-tray-clear";
      clearBtn.dataset.skipChunkUpload = "true";
      clearBtn.textContent = "清空全部";
      clearBtn.addEventListener("click", () => {
        stagedCodeBlocks = [];
        editingCodeIndex = -1;
        renderCodeTray();
      });

      headActions.append(addBtn, clearBtn);
      head.append(info, headActions);
      codeTray.append(head);

      const list = document.createElement("div");
      list.className = "composer-code-list";
      stagedCodeBlocks.forEach((item, index) => {
        const block = buildPreviewCodeBlock(item.language, item.code, {
          showCopy: false,
          onEdit: () => openCodeEditorFor(index),
          onRemove: () => {
            stagedCodeBlocks.splice(index, 1);
            if (editingCodeIndex === index) editingCodeIndex = -1;
            else if (editingCodeIndex > index) editingCodeIndex -= 1;
            renderCodeTray();
          }
        });
        list.append(block);
      });
      codeTray.append(list);
    };

    const saveCodeEditorToTray = () => {
      if (!codeEditorPanel || codeEditorPanel.hidden) return;
      const code = getEditorCode().replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
      const language = resolveEffectiveLanguage();
      if (code.trim().length > 0) {
        if (language !== "text") {
          rememberRecentLanguage(language);
        }
        if (editingCodeIndex >= 0 && stagedCodeBlocks[editingCodeIndex]) {
          stagedCodeBlocks[editingCodeIndex] = { language, code };
        } else {
          stagedCodeBlocks.push({ language, code });
        }
      }
      closeCodeEditor();
      clearComposerHint();
      renderCodeTray();
    };

    const commitCodeEditor = () => {
      if (codeEditorPanel && !codeEditorPanel.hidden) {
        saveCodeEditorToTray();
      } else {
        syncCodeBlockInputs();
      }
    };

    codeEditorCancel?.addEventListener("click", closeCodeEditor);
    codeEditorSave?.addEventListener("click", saveCodeEditorToTray);

    fileInput?.addEventListener("change", async () => {
      const incoming = Array.from(fileInput.files || []);
      if (incoming.length) {
        const room = Math.max(0, maxFiles - selectedFiles.length - selectedSources.length);
        for (const file of incoming.slice(0, room)) {
          const source = await readInlineSource(file);
          if (source) selectedSources.push(source);
          else selectedFiles.push(file);
        }
        syncFileInput(fileInput, selectedFiles);
      }
      clearComposerHint();
      renderUploadPreviews();
    });

    languageTrigger?.addEventListener("click", event => {
      event.stopPropagation();
      if (!languageMenu) return;
      const willOpen = languageMenu.hidden;
      languageMenu.hidden = !willOpen;
      languageTrigger.setAttribute("aria-expanded", String(willOpen));
      if (willOpen) {
        renderRecentLanguageChips();
        if (languageSearch) {
          languageSearch.value = "";
          filterLanguageOptions();
        }
        placeLanguageMenu();
        languageSearch?.focus();
      }
    });

    languageSearch?.addEventListener("input", filterLanguageOptions);
    languageSearch?.addEventListener("click", event => event.stopPropagation());
    languageSearch?.addEventListener("keydown", event => {
      if (event.key !== "Enter") return;
      event.preventDefault();
      const firstVisible = languageOptions.find(opt => !opt.hidden);
      if (firstVisible) {
        selectEditorLanguage(firstVisible.dataset.languageValue || "text");
      } else if (languageCustomBtn && !languageCustomBtn.hidden && languageCustomBtn.dataset.customLanguage) {
        selectEditorLanguage(languageCustomBtn.dataset.customLanguage);
      }
    });

    languageRecentBox?.addEventListener("click", event => {
      event.stopPropagation();
      const chip = event.target.closest("[data-language-pick]");
      if (chip) selectEditorLanguage(chip.dataset.languagePick || "auto");
    });

    languageCustomBtn?.addEventListener("click", event => {
      event.stopPropagation();
      if (languageCustomBtn.dataset.customLanguage) {
        selectEditorLanguage(languageCustomBtn.dataset.customLanguage);
      }
    });

    languageOptions.forEach(option => {
      option.addEventListener("click", event => {
        event.stopPropagation();
        selectEditorLanguage(option.dataset.languageValue || "text");
      });
    });

    document.addEventListener("click", event => {
      if (!languagePicker?.contains(event.target)) closeLanguageMenu();
    });
    document.addEventListener("keydown", event => {
      if (event.key === "Escape") closeLanguageMenu();
    });

    codeInsert?.addEventListener("click", () => {
      if (!codeEditorPanel) return;
      if (codeEditorPanel.hidden) {
        openCodeEditorFor(-1);
      } else {
        closeCodeEditor();
      }
    });

    mdModeButtons.forEach(button => {
      button.addEventListener("click", () => {
        setComposerViewMode(button.dataset.mdMode);
        if (composerViewMode === "edit") textarea?.focus();
      });
    });

    const applyMarkdownAction = action => {
      if (!textarea) return;
      if (composerViewMode !== "edit") setComposerViewMode("edit");
      const start = textarea.selectionStart ?? textarea.value.length;
      const end = textarea.selectionEnd ?? textarea.value.length;
      const selected = textarea.value.slice(start, end);
      const needsLeadBreak = start > 0 && textarea.value[start - 1] !== "\n" ? "\n" : "";
      let inserted = "";
      let cursorOffset = 0;
      if (action === "h2") {
        inserted = `${needsLeadBreak}## ${selected || "小节标题"}`;
        cursorOffset = inserted.length;
      } else if (action === "bold") {
        inserted = `**${selected || "加粗文字"}**`;
        cursorOffset = inserted.length - 2;
      } else if (action === "italic") {
        inserted = `*${selected || "斜体文字"}*`;
        cursorOffset = inserted.length - 1;
      } else if (action === "strike") {
        inserted = `~~${selected || "删除线"}~~`;
        cursorOffset = inserted.length - 2;
      } else if (action === "code") {
        inserted = `\`${selected || "行内代码"}\``;
        cursorOffset = inserted.length - 1;
      } else if (action === "quote") {
        inserted = `${needsLeadBreak}> ${selected || "引用内容"}`;
        cursorOffset = inserted.length;
      } else if (action === "ul") {
        inserted = `${needsLeadBreak}- ${selected || "列表项"}`;
        cursorOffset = inserted.length;
      } else if (action === "task") {
        inserted = `${needsLeadBreak}- [x] ${selected || "已完成项"}\n- [ ] 待办项`;
        cursorOffset = inserted.length;
      } else if (action === "table") {
        inserted = `${needsLeadBreak}| 列1 | 列2 | 说明 |\n| --- | --- | --- |\n| 内容 | 内容 | 备注 |`;
        cursorOffset = inserted.length;
      } else if (action === "link") {
        inserted = `[${selected || "链接文字"}](https://)`;
        cursorOffset = inserted.length - 1;
      } else {
        return;
      }
      textarea.value = `${textarea.value.slice(0, start)}${inserted}${textarea.value.slice(end)}`;
      textarea.focus();
      textarea.selectionStart = textarea.selectionEnd = start + cursorOffset;
      clearComposerHint();
    };

    composer.querySelectorAll("[data-md-action]").forEach(button => {
      button.addEventListener("click", () => applyMarkdownAction(button.dataset.mdAction));
    });

    textarea?.addEventListener("input", clearComposerHint);

    composer.addEventListener("submit", submitWithChunkUploads);

    const RECENT_EMOJI_KEY = "websystem.recentEmojis";
    const MAX_RECENT_EMOJIS = 18;
    const loadRecentEmojis = () => {
      try {
        const raw = JSON.parse(localStorage.getItem(RECENT_EMOJI_KEY) || "[]");
        return Array.isArray(raw) ? raw.filter(x => typeof x === "string" && x.length > 0).slice(0, MAX_RECENT_EMOJIS) : [];
      } catch {
        return [];
      }
    };
    const renderRecentEmojis = () => {
      if (!emojiRecent) return;
      const query = emojiSearch?.value.trim() || "";
      const list = loadRecentEmojis();
      if (query || activeEmojiCategory !== "all" || list.length === 0) {
        emojiRecent.hidden = true;
        return;
      }
      emojiRecent.hidden = false;
      emojiRecent.innerHTML = "";
      const head = document.createElement("div");
      head.className = "emoji-section-title";
      head.textContent = "最近使用";
      const row = document.createElement("div");
      row.className = "emoji-recent-grid";
      list.forEach(sym => {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.dataset.emoji = sym;
        btn.textContent = sym;
        row.append(btn);
      });
      emojiRecent.append(head, row);
    };
    const recordRecentEmoji = sym => {
      if (!sym) return;
      const next = [sym, ...loadRecentEmojis().filter(x => x !== sym)].slice(0, MAX_RECENT_EMOJIS);
      try { localStorage.setItem(RECENT_EMOJI_KEY, JSON.stringify(next)); } catch {}
      renderRecentEmojis();
    };

    const applyEmojiFilters = () => {
      const query = emojiSearch?.value.trim().toLowerCase() || "";
      let visibleCount = 0;
      emojiGridEl?.querySelectorAll("[data-emoji]").forEach(button => {
        const haystack = `${button.textContent || ""} ${button.dataset.keywords || ""}`.toLowerCase();
        const categoryMatches = query.length > 0 || activeEmojiCategory === "all" || button.dataset.emojiCategory === activeEmojiCategory;
        const queryMatches = query.length === 0 || haystack.includes(query);
        const show = categoryMatches && queryMatches;
        button.hidden = !show;
        if (show) visibleCount += 1;
      });
      if (emojiEmpty) emojiEmpty.hidden = visibleCount > 0;
      renderRecentEmojis();
    };

    emojiToggle?.addEventListener("click", () => {
      if (!emojiPanel) return;
      emojiPanel.hidden = !emojiPanel.hidden;
      pollEditor && (pollEditor.hidden = true);
      mentionPanel && (mentionPanel.hidden = true);
      if (!emojiPanel.hidden) {
        applyEmojiFilters();
        positionEmojiPanel();
        emojiSearch?.focus();
      }
      syncToggleStates();
    });

    emojiPanel?.addEventListener("click", event => {
      const button = event.target.closest?.("[data-emoji]");
      if (!button) return;
      const emoji = button.dataset.emoji || button.textContent || "";
      insertTextAtCursor(emoji);
      recordRecentEmoji(emoji);
    });

    emojiSearch?.addEventListener("input", applyEmojiFilters);

    emojiTabs.forEach(tab => {
      tab.addEventListener("click", () => {
        activeEmojiCategory = tab.dataset.emojiTab || "all";
        emojiTabs.forEach(item => {
          const active = item === tab;
          item.classList.toggle("active", active);
          item.setAttribute("aria-selected", active ? "true" : "false");
        });
        if (emojiSearch && emojiSearch.value) emojiSearch.value = "";
        applyEmojiFilters();
        emojiGridEl?.scrollTo(0, 0);
      });
    });

    mentionToggle?.addEventListener("click", () => {
      if (!mentionPanel) return;
      mentionPanel.hidden = !mentionPanel.hidden;
      emojiPanel && (emojiPanel.hidden = true);
      pollEditor && (pollEditor.hidden = true);
      if (!mentionPanel.hidden) {
        positionMentionPanel();
        mentionSearch?.focus();
      }
      syncToggleStates();
    });

    mentionSearch?.addEventListener("input", applyMentionFilter);

    mentionUsers.forEach(button => {
      button.addEventListener("click", () => {
        const id = button.dataset.userId;
        const displayName = button.dataset.displayName || "";
        const userName = button.dataset.userName || "";
        if (!id || !displayName) return;

        selectedMentions.set(id, { displayName, userName });
        button.classList.add("selected");
        insertTextAtCursor(`@${displayName} `);
        renderMentionChips();
        syncMentionInputs();
      });
    });

    document.addEventListener("pointerdown", event => {
      const target = event.target;
      if (!(target instanceof Node)) return;

      if (emojiPanel && !emojiPanel.hidden && !emojiPanel.contains(target) && !emojiToggle?.contains(target)) {
        emojiPanel.hidden = true;
      }

      if (mentionPanel && !mentionPanel.hidden && !mentionPanel.contains(target) && !mentionToggle?.contains(target)) {
        mentionPanel.hidden = true;
      }
      syncToggleStates();
    });

    pollToggle?.addEventListener("click", () => {
      if (!pollEditor || !pollEnabled) return;
      pollEditor.hidden = false;
      pollEnabled.value = "true";
      emojiPanel && (emojiPanel.hidden = true);
      mentionPanel && (mentionPanel.hidden = true);
      renumberPollOptions();
      pollEditor.querySelector("input[name='pollOptions']")?.focus();
      syncToggleStates();
    });

    pollRemove?.addEventListener("click", () => {
      if (!pollEditor || !pollEnabled) return;
      pollEditor.hidden = true;
      pollEnabled.value = "false";
      syncToggleStates();
    });

    pollAdd?.addEventListener("click", () => {
      if (!pollOptions || pollOptions.querySelectorAll(".poll-option-input").length >= maxPollOptions) return;
      const index = pollOptions.querySelectorAll(".poll-option-input").length + 1;
      const label = document.createElement("label");
      label.className = "poll-option-input";
      label.innerHTML = `<span>选项${index}</span><input name="pollOptions" maxlength="25" autocomplete="off" /><em data-count>0 / 25</em>`;
      const remove = document.createElement("button");
      remove.className = "poll-option-remove";
      remove.type = "button";
      remove.dataset.pollOptionRemove = "true";
      remove.textContent = "\u00d7";
      label.append(remove);
      pollOptions.append(label);
      label.querySelector("input")?.addEventListener("input", updateOptionCounts);
      label.querySelector("input")?.focus();
      if (pollOptions.querySelectorAll(".poll-option-input").length >= maxPollOptions) {
        pollAdd.hidden = true;
      }
      renumberPollOptions();
    });

    pollOptions?.addEventListener("click", event => {
      const remove = event.target?.closest?.("[data-poll-option-remove]");
      if (!remove) return;

      event.preventDefault();
      event.stopPropagation();

      const rows = getPollOptionRows();
      if (rows.length <= minPollOptions) return;

      const row = remove.closest(".poll-option-input");
      const nextFocus = row?.nextElementSibling?.querySelector?.("input")
        || row?.previousElementSibling?.querySelector?.("input")
        || pollOptions.querySelector(".poll-option-input input");
      row?.remove();
      renumberPollOptions();
      nextFocus?.focus();
    });

    composer.addEventListener("input", event => {
      if (event.target?.matches?.(".poll-option-input input")) {
        updateOptionCounts();
      }
    });

    updateOptionCounts();
    applyEmojiFilters();
    applyMentionFilter();
    window.addEventListener("resize", () => {
      positionMentionPanel();
      positionEmojiPanel();
    });
    renderUploadPreviews();
    syncToggleStates();
  });
})();

/* 帖子图片九宫格展开更多图片交互 */
(() => {
  document.addEventListener("click", event => {
    const trigger = event.target.closest?.(".gallery-more-trigger");
    if (!trigger) return;

    const gallery = trigger.closest(".attachment-grid");
    if (!gallery || gallery.classList.contains("expanded")) {
      return;
    }

    event.preventDefault();
    gallery.classList.add("expanded");
    gallery.classList.remove("collapsed");
    trigger.setAttribute("aria-label", trigger.querySelector("img")?.alt || "查看图片");
  });

  document.addEventListener("pointerdown", event => {
    const target = event.target;
    if (!(target instanceof Element) || target.closest(".image-lightbox")) return;

    const interactiveTarget = target.closest("a, button, input, label, select, textarea, summary, [role='button'], .image-zip-download, .tweet-actions, .announcement-card-actions, .announcement-delete-form, .file-card, .composer-actions");
    if (interactiveTarget && !target.closest(".gallery-more-trigger")) {
      return;
    }

    document.querySelectorAll(".collapsible-gallery.expanded").forEach(gallery => {
      if (!gallery.contains(target)) {
        gallery.classList.remove("expanded");
        gallery.classList.add("collapsed");
      }
    });
  });
})();

/* 在线表格标题行内编辑 */
(() => {
  const editor = document.querySelector("[data-title-editor]");
  const label = editor?.querySelector("[data-title-label]");
  if (!editor || !label) return;

  const documentId = editor.dataset.documentId;
  const canRename = editor.dataset.canRename === "true";
  let lastSavedTitle = label.textContent.trim();
  let isSavingTitle = false;
  let isEditingTitle = false;
  let pendingTitleSave = false;
  let titleEditVersion = 0;
  let titleSaveTimer;

  const normalizeTitle = () => label.textContent.replace(/\s+/g, " ").trim();

  const applyTitle = (title, force = false) => {
    const nextTitle = String(title || "").replace(/\s+/g, " ").trim();
    if (!nextTitle) return;
    if (!force && isEditingTitle && document.activeElement === label) return;

    label.textContent = nextTitle;
    lastSavedTitle = nextTitle;
    const focusTitle = document.querySelector("[data-focus-title]");
    if (focusTitle) focusTitle.textContent = nextTitle;
    document.title = `${nextTitle} - \u8bba\u575b - \u7814\u53d1\u534f\u540c\u53f0`;
  };

  window.updateDocumentTitle = applyTitle;

  if (!canRename) {
    label.setAttribute("contenteditable", "false");
    return;
  }

  const restoreTitleIfEmpty = () => {
    if (normalizeTitle()) return false;

    label.textContent = lastSavedTitle;
    label.classList.remove("saving");
    return true;
  };

  const saveTitle = async (options = {}) => {
    if (!documentId) return;
    if (isSavingTitle) {
      pendingTitleSave = true;
      return;
    }

    clearTimeout(titleSaveTimer);

    const title = normalizeTitle();
    if (!title) {
      if (options.restoreEmpty) {
        restoreTitleIfEmpty();
      }
      return;
    }

    if (title.length > 160) {
      label.textContent = lastSavedTitle;
      label.classList.add("save-error");
      setTimeout(() => label.classList.remove("save-error"), 1400);
      return;
    }

    if (title === lastSavedTitle) {
      label.textContent = title;
      return;
    }

    isSavingTitle = true;
    label.classList.add("saving");
    const saveVersion = titleEditVersion;

    try {
      const response = await fetch(`/api/documents/${documentId}/title`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ title })
      });

      if (!response.ok) {
        throw new Error("rename failed");
      }

      const result = await response.json();
      if (saveVersion !== titleEditVersion && document.activeElement === label) {
        pendingTitleSave = true;
        return;
      }

      applyTitle(result.title || title, true);
    }
    catch {
      label.textContent = lastSavedTitle;
      label.classList.add("save-error");
      setTimeout(() => label.classList.remove("save-error"), 1400);
    }
    finally {
      isSavingTitle = false;
      label.classList.remove("saving");
      if (pendingTitleSave) {
        pendingTitleSave = false;
        titleSaveTimer = setTimeout(() => saveTitle(), 120);
      }
    }
  };

  label.addEventListener("focus", () => {
    isEditingTitle = true;
    lastSavedTitle = normalizeTitle() || lastSavedTitle;
  });

  label.addEventListener("keydown", event => {
    if (event.key === "Enter") {
      event.preventDefault();
      label.blur();
      return;
    }

    if (event.key === "Escape") {
      event.preventDefault();
      label.textContent = lastSavedTitle;
      label.blur();
    }
  });

  label.addEventListener("input", () => {
    titleEditVersion += 1;
    const title = normalizeTitle();
    if (title.length > 160) {
      label.textContent = title.slice(0, 160);
      const range = document.createRange();
      range.selectNodeContents(label);
      range.collapse(false);
      const selection = window.getSelection();
      selection?.removeAllRanges();
      selection?.addRange(range);
    }

    clearTimeout(titleSaveTimer);
    if (!title) return;

    titleSaveTimer = setTimeout(() => saveTitle(), 900);
  });

  new MutationObserver(() => {
    if (document.activeElement !== label) return;
    titleEditVersion += 1;
    clearTimeout(titleSaveTimer);
    if (!normalizeTitle()) return;

    titleSaveTimer = setTimeout(() => saveTitle(), 900);
  }).observe(label, {
    childList: true,
    characterData: true,
    subtree: true
  });

  label.addEventListener("paste", event => {
    event.preventDefault();
    const text = event.clipboardData?.getData("text/plain") ?? "";
    document.execCommand?.("insertText", false, text.replace(/\s+/g, " ").trim());
  });

  label.addEventListener("blur", () => {
    isEditingTitle = false;
    if (restoreTitleIfEmpty()) return;

    saveTitle({ restoreEmpty: true });
  });
})();

/* 在线表格编辑器（Luckysheet 初始化、SignalR 实时协同、图片裁剪工具栏与 @提及） */
(() => {
  const holder = document.getElementById("sheet");
  if (!holder) return;

  const documentId = holder.dataset.documentId;
  const canEdit = holder.dataset.canEdit === "true";
  const zoomFrame = document.querySelector("[data-sheet-zoom-frame]");
  const zoomLabel = document.querySelector("[data-zoom-label]");
  let zoom = 1;
  let saveTimer;
  let sheetKeyboardActive = false;
  let directEntry = { row: null, column: null, value: "" };
  let lastSyncedWorkbookJson = "";
  let hasUnsavedWorkbookChanges = false;
  let isApplyingRemoteWorkbook = false;
  let pendingRemoteWorkbookRefresh = false;
  const currentUser = {
    id: Number(holder.dataset.currentUserId || 0),
    userName: holder.dataset.currentUserName || "",
    displayName: holder.dataset.currentDisplayName || "",
    avatarHue: Number(holder.dataset.currentAvatarHue || 204)
  };
  const mentionPicker = document.querySelector("[data-sheet-mention-picker]");
  const mentionSearch = document.querySelector("[data-sheet-mention-search]");
  const mentionList = document.querySelector("[data-sheet-mention-list]");
  const mentionEmpty = document.querySelector("[data-sheet-mention-empty]");
  const userCard = document.querySelector("[data-sheet-user-card]");
  const collaborationPanel = document.querySelector("[data-sheet-collaboration]");
  const collaborationClose = document.querySelector("[data-sheet-collaboration-close]");
  const syncState = document.querySelector("[data-sheet-sync-state]");
  const editingList = document.querySelector("[data-sheet-editing-list]");
  const saveButton = document.querySelector("[data-save-workbook]");
  let mentionUsers = [];
  const mentionState = new Map();
  const editingUsers = new Map();
  let selectedMentionCell = null;
  let hubConnection = null;
  let leavingDocument = false;
  let remoteRefreshTimer;
  let collaborationDismissTimer;
  let saveButtonStateTimer;
  let lastEditSignal = "";
  let lastEditSignalAt = 0;

  const defaultSheet = () => [{
    name: "\u5171\u4eab\u8868\u683c",
    color: "",
    index: 0,
    status: 1,
    order: 0,
    row: 80,
    column: 30,
    celldata: [],
    config: {},
    scrollLeft: 0,
    scrollTop: 0
  }];

  const initialFor = (displayName, userName) => (displayName || userName || "?").trim().slice(0, 1) || "?";
  const avatarStyle = hue => {
    const safeHue = Number(hue) || 204;
    return `--avatar-bg:hsl(${safeHue}, 68%, 42%);--avatar-fg:#fff;--avatar-ring:hsl(${safeHue}, 78%, 34%);--avatar-ring-soft:hsla(${safeHue}, 78%, 42%, .18);`;
  };
  const mentionKey = (sheetIndex, row, column, userId) => `${sheetIndex}:${row}:${column}:${userId}`;
  const cellKey = (sheetIndex, row, column) => `${sheetIndex}:${row}:${column}`;
  const cellLabel = (row, column) => {
    let col = Number(column) + 1;
    let label = "";
    while (col > 0) {
      const mod = (col - 1) % 26;
      label = String.fromCharCode(65 + mod) + label;
      col = Math.floor((col - mod) / 26);
    }
    return `${label}${Number(row) + 1}`;
  };

  const getActiveSheetIndex = () => {
    const sheets = window.luckysheet?.getAllSheets?.();
    const active = Array.isArray(sheets) ? sheets.find(sheet => Number(sheet.status) === 1) : null;
    return Number(active?.index ?? 0);
  };

  const getFlowCell = (row, column) => {
    const data = window.luckysheet?.flowdata?.();
    return Array.isArray(data) && Array.isArray(data[row]) ? data[row][column] : null;
  };

  const normalizeMentionUser = user => ({
    id: Number(user.id ?? user.userId ?? 0),
    userId: Number(user.id ?? user.userId ?? 0),
    userName: user.userName ?? "",
    displayName: user.displayName ?? "",
    avatarHue: Number(user.avatarHue ?? 204)
  });

  const rememberMention = mention => {
    const normalized = {
      sheetIndex: Number(mention.sheetIndex ?? 0),
      row: Number(mention.row ?? 0),
      column: Number(mention.column ?? 0),
      userId: Number(mention.userId ?? mention.id ?? 0),
      userName: mention.userName ?? "",
      displayName: mention.displayName ?? "",
      avatarHue: Number(mention.avatarHue ?? 204)
    };
    if (!Number.isInteger(normalized.userId) || normalized.userId <= 0) return;
    mentionState.set(mentionKey(normalized.sheetIndex, normalized.row, normalized.column, normalized.userId), normalized);
  };

  const mentionsForCell = cell => {
    if (!cell) return [];
    const key = cellKey(getActiveSheetIndex(), cell.row, cell.column);
    return Array.from(mentionState.values()).filter(item => cellKey(item.sheetIndex, item.row, item.column) === key);
  };

  const legacyCellsToSheet = cells => {
    const sheet = defaultSheet();
    sheet[0].celldata = (Array.isArray(cells) ? cells : []).map(cell => ({
      r: Number(cell.rowNo) - 1,
      c: Number(cell.colNo) - 1,
      v: { v: cell.value ?? "", m: cell.value ?? "", ct: { fa: "General", t: "g" } }
    }));
    return sheet;
  };

  const normalizeWorkbook = sheets => {
    const list = Array.isArray(sheets) && sheets.length ? sheets : defaultSheet();
    let activePos = list.findIndex(sheet => Number(sheet?.status) === 1);
    if (activePos < 0) activePos = 0;
    return list.map((sheet, index) => ({
      ...sheet,
      index,
      status: index === activePos ? 1 : 0,
      scrollLeft: 0,
      scrollTop: 0,
      luckysheet_select_save: [{ row: [0, 0], column: [0, 0] }],
      luckysheet_selection_range: []
    }));
  };

  const toCanonicalWorkbook = sheets => {
    const list = Array.isArray(sheets) ? sheets : [];
    return list.map((sheet, index) => {
      const clone = { ...sheet };
      clone.index = index;
      delete clone.luckysheet_select_save;
      delete clone.luckysheet_selection_range;
      clone.scrollLeft = 0;
      clone.scrollTop = 0;
      return clone;
    });
  };

  const getWorkbookData = () => {
    if (!window.luckysheet?.getAllSheets) return [];
    return toCanonicalWorkbook(window.luckysheet.getAllSheets());
  };

  const markWorkbookChanged = () => {
    if (isApplyingRemoteWorkbook) return;
    hasUnsavedWorkbookChanges = true;
  };

  const markWorkbookSynced = contentJson => {
    lastSyncedWorkbookJson = contentJson ?? JSON.stringify(getWorkbookData());
    hasUnsavedWorkbookChanges = false;
    pendingRemoteWorkbookRefresh = false;
  };

  const runWithoutRemoteSave = action => {
    isApplyingRemoteWorkbook = true;
    try {
      return action();
    } finally {
      clearTimeout(saveTimer);
      setTimeout(() => {
        isApplyingRemoteWorkbook = false;
      }, 600);
    }
  };

  const syncPill = document.querySelector("[data-sheet-sync-pill]");
  const focusSyncPill = document.querySelector("[data-focus-sync-pill]");
  const hubPill = document.querySelector("[data-sheet-hub-pill]");
  const hubLabel = document.querySelector("[data-sheet-hub-label]");

  const updateSyncIndicator = (tone, text) => {
    [syncPill, focusSyncPill].forEach(el => {
      if (!el) return;
      el.classList.remove("is-saved", "is-saving", "is-dirty", "is-error");
      el.classList.add(`is-${tone}`);
      el.textContent = text;
    });
  };

  const updateHubIndicator = (state, text) => {
    if (hubPill) {
      hubPill.classList.remove("is-connected", "is-reconnecting", "is-offline");
      hubPill.classList.add(`is-${state}`);
    }
    if (hubLabel && text) {
      hubLabel.textContent = text;
    }
  };

  const setSaveButtonText = text => {
    if (!saveButton) return;
    const labelEl = saveButton.querySelector("[data-save-label]");
    if (labelEl) {
      labelEl.textContent = text;
    } else {
      saveButton.textContent = text;
    }
  };

  const resetSaveButtonState = () => {
    if (!saveButton) return;
    setSaveButtonText(saveButton.dataset.defaultText || "保存");
    saveButton.classList.remove("save-state-success", "save-state-error", "save-state-pending");
  };

  const showSaveButtonState = (state, message) => {
    if (!saveButton) return;

    clearTimeout(saveButtonStateTimer);
    if (!saveButton.dataset.defaultText) {
      const labelEl = saveButton.querySelector("[data-save-label]");
      saveButton.dataset.defaultText = (labelEl ? labelEl.textContent : saveButton.textContent)?.trim() || "保存";
    }

    saveButton.classList.remove("save-state-success", "save-state-error", "save-state-pending");
    saveButton.classList.add(`save-state-${state}`);
    setSaveButtonText(message);

    if (state === "pending") {
      updateSyncIndicator("saving", "正在保存修改...");
    } else if (state === "success") {
      updateSyncIndicator("saved", "已自动保存 · 刚刚");
    } else if (state === "error") {
      updateSyncIndicator("error", "保存失败 · 请重试");
    }

    if (state !== "pending") {
      saveButtonStateTimer = setTimeout(() => resetSaveButtonState(), 2000);
    }
  };

  const cellVisibleText = value => {
    if (value == null) return "";
    if (typeof value !== "object") return String(value);
    if (value.m != null && String(value.m).length > 0) return String(value.m);
    if (value.v != null && String(value.v).length > 0) return String(value.v);
    if (Array.isArray(value.ct?.s)) {
      return value.ct.s.map(run => (run && run.v != null ? String(run.v) : "")).join("");
    }
    return "";
  };

  const collectMentionsFromWorkbook = sheets => {
    const collected = new Map();
    const cellTextMap = new Map();

    (Array.isArray(sheets) ? sheets : []).forEach((sheet, sheetPosition) => {
      const sheetIndex = Number(sheet.index ?? sheetPosition);
      const collectCell = (row, column, value) => {
        if (!Number.isInteger(row) || !Number.isInteger(column) || row < 0 || column < 0) return;
        const text = cellVisibleText(value);
        if (text) {
          cellTextMap.set(cellKey(sheetIndex, row, column), text);
        }
        const mentions = Array.isArray(value?.mentions) ? value.mentions : [];
        mentions.forEach(user => {
          const normalized = normalizeMentionUser(user);
          if (normalized.userId > 0 && text.includes("@")) {
            collected.set(mentionKey(sheetIndex, row, column, normalized.userId), {
              sheetIndex,
              row,
              column,
              userId: normalized.userId,
              userName: normalized.userName,
              displayName: normalized.displayName,
              avatarHue: normalized.avatarHue
            });
          }
        });
      };

      if (Array.isArray(sheet.data)) {
        sheet.data.forEach((rowData, row) => {
          if (!Array.isArray(rowData)) return;
          rowData.forEach((value, column) => collectCell(row, column, value));
        });
      }

      if (Array.isArray(sheet.celldata)) {
        sheet.celldata.forEach(cell => collectCell(Number(cell.r), Number(cell.c), cell.v));
      }
    });

    // 仅当单元格仍包含对应的 @提及 文本时，才保留已知的提及记录
    mentionState.forEach((item, key) => {
      if (collected.has(key)) return;
      const text = cellTextMap.get(cellKey(item.sheetIndex, item.row, item.column)) || "";
      const hasName = item.displayName && text.includes(`@${item.displayName}`);
      const hasUser = item.userName && text.includes(`@${item.userName}`);
      if (hasName || hasUser) {
        collected.set(key, item);
      }
    });

    mentionState.clear();
    collected.forEach((item, key) => mentionState.set(key, item));

    return Array.from(collected.values()).map(item => ({
      sheetIndex: item.sheetIndex,
      row: item.row,
      column: item.column,
      userId: item.userId,
      displayName: item.displayName,
      userName: item.userName
    }));
  };

  const cellCoordKey = (row, column) => `${row}:${column}`;

  const cloneCellValue = value => {
    if (value == null || value === "") return null;
    if (typeof value !== "object" || Array.isArray(value)) {
      const text = String(value);
      return text ? { v: text, m: text, ct: { fa: "General", t: "g" } } : null;
    }

    return JSON.parse(JSON.stringify(value));
  };

  const isBlankCellValue = value => {
    if (value == null || value === "") return true;
    if (typeof value !== "object" || Array.isArray(value)) return false;
    return !("v" in value) &&
      !("m" in value) &&
      !("f" in value) &&
      !("ct" in value) &&
      !Array.isArray(value.mentions);
  };

  const canonicalCellValue = value => {
    const clone = cloneCellValue(value);
    return clone && !isBlankCellValue(clone) ? JSON.stringify(clone) : "";
  };

  const ensureSheetData = sheet => {
    if (!Array.isArray(sheet.data)) sheet.data = [];
    return sheet.data;
  };

  const setSheetDataCell = (data, row, column, value) => {
    while (data.length <= row) data.push([]);
    if (!Array.isArray(data[row])) data[row] = [];
    data[row][column] = value;
  };

  const getSheetDataCell = (data, row, column) =>
    Array.isArray(data) && Array.isArray(data[row]) ? data[row][column] : null;

  const syncSheetCelldataCell = (sheet, row, column, value) => {
    if (!Array.isArray(sheet.celldata)) sheet.celldata = [];
    const existingIndex = sheet.celldata.findIndex(cell => Number(cell.r) === row && Number(cell.c) === column);
    if (!value || isBlankCellValue(value)) {
      if (existingIndex >= 0) sheet.celldata.splice(existingIndex, 1);
      return;
    }

    const next = { r: row, c: column, v: value };
    if (existingIndex >= 0) {
      sheet.celldata[existingIndex] = next;
    } else {
      sheet.celldata.push(next);
    }
  };

  const collectSheetCellMap = sheet => {
    const cells = new Map();
    const collect = (row, column, value) => {
      if (!Number.isInteger(row) || !Number.isInteger(column) || row < 0 || column < 0) return;
      if (isBlankCellValue(value)) return;
      cells.set(cellCoordKey(row, column), cloneCellValue(value));
    };

    if (Array.isArray(sheet?.data)) {
      sheet.data.forEach((rowData, row) => {
        if (!Array.isArray(rowData)) return;
        rowData.forEach((value, column) => collect(row, column, value));
      });
    }

    if (Array.isArray(sheet?.celldata)) {
      sheet.celldata.forEach(cell => collect(Number(cell.r), Number(cell.c), cell.v));
    }

    return cells;
  };

  const applySheetCellSilently = (sheet, row, column, value, changedRanges) => {
    const nextValue = cloneCellValue(value);
    const data = ensureSheetData(sheet);
    const currentValue = getSheetDataCell(data, row, column);
    if (canonicalCellValue(currentValue) === canonicalCellValue(nextValue)) return false;

    setSheetDataCell(data, row, column, nextValue);
    syncSheetCelldataCell(sheet, row, column, nextValue);

    if (Number(sheet.index ?? 0) === getActiveSheetIndex()) {
      const flowdata = window.luckysheet?.flowdata?.();
      if (Array.isArray(flowdata)) {
        setSheetDataCell(flowdata, row, column, nextValue);
        changedRanges.push({ row: [row, row], column: [column, column] });
      }
    }

    return true;
  };

  const mergeRemoteWorkbookSilently = workbook => {
    const currentSheets = window.luckysheet?.getLuckysheetfile?.() || window.luckysheet?.getAllSheets?.();
    if (!Array.isArray(currentSheets) || !currentSheets.length) return false;

    const incomingSheets = normalizeWorkbook(workbook);
    const changedRanges = [];
    let changed = false;

    incomingSheets.forEach((incomingSheet, position) => {
      const targetSheet = currentSheets[position];
      if (!targetSheet) {
        currentSheets.push({
          ...JSON.parse(JSON.stringify(incomingSheet)),
          status: 0
        });
        changed = true;
        return;
      }

      if (incomingSheet.name && targetSheet.name !== incomingSheet.name) {
        targetSheet.name = incomingSheet.name;
        changed = true;
      }

      if (incomingSheet.config && JSON.stringify(targetSheet.config || {}) !== JSON.stringify(incomingSheet.config)) {
        targetSheet.config = JSON.parse(JSON.stringify(incomingSheet.config));
        changed = true;
      }

      const incomingImages = incomingSheet.images && typeof incomingSheet.images === "object" ? incomingSheet.images : {};
      const currentImages = targetSheet.images && typeof targetSheet.images === "object" ? targetSheet.images : {};
      if (JSON.stringify(currentImages) !== JSON.stringify(incomingImages)) {
        targetSheet.images = JSON.parse(JSON.stringify(incomingImages));
        changed = true;
        if (Number(targetSheet.index ?? position) === getActiveSheetIndex()) {
          window.luckysheet?.deleteImage?.({ order: position, idList: [] });
        }
      }

      const incomingCells = collectSheetCellMap(incomingSheet);
      const currentCells = collectSheetCellMap(targetSheet);
      incomingCells.forEach((value, key) => {
        const [row, column] = key.split(":").map(Number);
        changed = applySheetCellSilently(targetSheet, row, column, value, changedRanges) || changed;
      });

      currentCells.forEach((_, key) => {
        if (incomingCells.has(key)) return;
        const [row, column] = key.split(":").map(Number);
        changed = applySheetCellSilently(targetSheet, row, column, null, changedRanges) || changed;
      });
    });

    if (changedRanges.length || changed) {
      const data = window.luckysheet?.flowdata?.();
      window.luckysheet?.jfrefreshgrid?.(data, changedRanges.length ? changedRanges : undefined);
    }

    return changed;
  };

  const saveWorkbook = async silent => {
    if (!canEdit || !window.luckysheet) {
      if (!silent) showSaveButtonState("error", "保存失败");
      return;
    }

    const workbookData = getWorkbookData();
    const contentJson = JSON.stringify(workbookData);
    if (!hasUnsavedWorkbookChanges && contentJson === lastSyncedWorkbookJson) {
      if (!silent) showSaveButtonState("success", "保存成功");
      return;
    }

    if (!silent) showSaveButtonState("pending", "保存中...");
    else updateSyncIndicator("saving", "正在自动保存...");
    const mentions = collectMentionsFromWorkbook(workbookData);
    const response = await fetch(`/api/documents/${documentId}/workbook`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      credentials: "same-origin",
      body: JSON.stringify({ contentJson, mentions })
    });

    if (!response.ok) {
      updateSyncIndicator("error", "保存失败 · 请重试");
      throw new Error("save failed");
    }

    markWorkbookSynced(contentJson);

    if (!silent) {
      showSaveButtonState("success", "保存成功");
    } else {
      updateSyncIndicator("saved", "已自动保存 · 刚刚");
    }
  };

  const scheduleSave = () => {
    if (!canEdit || isApplyingRemoteWorkbook) return;
    markWorkbookChanged();
    updateSyncIndicator("dirty", "有未保存更改");
    clearTimeout(saveTimer);
    saveTimer = setTimeout(() => saveWorkbook(true).catch(() => {}), 1200);
  };

  const isLuckysheetEditorVisible = () => {
    const inputBox = document.getElementById("luckysheet-input-box");
    if (!inputBox) return false;
    const top = Number.parseFloat(getComputedStyle(inputBox).top || "-10000");
    return Number.isFinite(top) && top > -1000;
  };

  const getSelectedCell = () => {
    const selection = window.luckysheet?.getluckysheet_select_save?.();
    const latest = Array.isArray(selection) && selection.length ? selection[selection.length - 1] : null;
    const row = Number(latest?.row_focus ?? latest?.row?.[0]);
    const column = Number(latest?.column_focus ?? latest?.column?.[0]);

    if (!Number.isInteger(row) || !Number.isInteger(column) || row < 0 || column < 0) {
      return null;
    }

    return { row, column };
  };

  const getSelectedCellRect = () => {
    const editorBox = document.getElementById("luckysheet-input-box");
    if (editorBox instanceof HTMLElement && isLuckysheetEditorVisible()) {
      const editorRect = editorBox.getBoundingClientRect();
      if (editorRect.width > 0 && editorRect.height > 0) {
        return editorRect;
      }
    }

    const selectors = [".luckysheet-cell-selected-focus", ".luckysheet-cell-selected"];
    for (const selector of selectors) {
      const candidates = Array.from(document.querySelectorAll(selector)).filter(element => {
        if (!(element instanceof HTMLElement)) return false;
        const style = getComputedStyle(element);
        const rect = element.getBoundingClientRect();
        return style.display !== "none" &&
          style.visibility !== "hidden" &&
          rect.width > 0 &&
          rect.height > 0;
      });
      if (candidates.length) {
        return candidates[candidates.length - 1].getBoundingClientRect();
      }
    }

    return null;
  };

  const clamp = (value, min, max) => Math.min(Math.max(value, min), max);

  const positionFloatingPanelNearCell = (panel, cell) => {
    if (!(panel instanceof HTMLElement)) return;

    const holderRect = holder.getBoundingClientRect();
    const selectedRect = getSelectedCellRect();
    const anchorRect = selectedRect || {
      left: holderRect.left + 40,
      right: holderRect.left + 120,
      top: holderRect.top + 64,
      bottom: holderRect.top + 88
    };
    const gap = 10;
    const padding = 12;
    const width = panel.offsetWidth || 320;
    const height = panel.offsetHeight || 220;
    const maxLeft = Math.max(padding, window.innerWidth - width - padding);
    const maxTop = Math.max(padding, window.innerHeight - height - padding);
    let left = anchorRect.right + gap;
    let top = anchorRect.top;

    if (left + width > window.innerWidth - padding) {
      left = anchorRect.left - width - gap;
    }
    if (top + height > window.innerHeight - padding) {
      top = anchorRect.bottom - height;
    }

    panel.classList.add("sheet-cell-floating-panel");
    panel.style.left = `${Math.round(clamp(left, padding, maxLeft))}px`;
    panel.style.top = `${Math.round(clamp(top, padding, maxTop))}px`;
  };

  const syncLuckysheetEditors = value => {
    const text = value ?? "";
    [
      document.getElementById("luckysheet-functionbox-cell"),
      document.getElementById("luckysheet-rich-text-editor"),
      document.getElementById("luckysheet-helpbox-cell")
    ].forEach(element => {
      if (!(element instanceof HTMLElement)) return;
      if ("value" in element) {
        element.value = text;
      }
      element.textContent = text;
      element.setAttribute("value", text);
    });
  };

  const blurHiddenLuckysheetEditors = () => {
    if (isLuckysheetEditorVisible()) return;

    const formulaInput = document.getElementById("luckysheet-functionbox-cell");
    if (formulaInput instanceof HTMLElement && document.activeElement === formulaInput) {
      formulaInput.blur();
    }
  };

  const isHiddenLuckysheetEditorTarget = target =>
    target instanceof HTMLElement &&
    !isLuckysheetEditorVisible() &&
    (target.id === "luckysheet-functionbox-cell" || target.id === "luckysheet-rich-text-editor");

  const isTextEditingTarget = target => {
    if (!(target instanceof HTMLElement)) return false;

    const tagName = target.tagName.toLowerCase();
    if (tagName === "input" || tagName === "textarea" || tagName === "select") {
      return true;
    }

    return target.isContentEditable;
  };

  const focusLuckysheetInput = () => {
    if (!canEdit || !sheetKeyboardActive || isLuckysheetEditorVisible()) return;
    if (mentionPicker && !mentionPicker.hidden) return;
    const active = document.activeElement;
    if (active instanceof HTMLElement &&
      active.id !== "luckysheet-rich-text-editor" &&
      isTextEditingTarget(active)) {
      return;
    }

    const richEditor = document.getElementById("luckysheet-rich-text-editor");
    if (richEditor instanceof HTMLElement) {
      richEditor.focus({ preventScroll: true });
    }
  };

  const moveSelectedCell = (rowDelta, colDelta) => {
    const cell = getSelectedCell();
    if (!cell || !window.luckysheet) return;

    const sheets = window.luckysheet.getLuckysheetfile?.() || window.luckysheet.getAllSheets?.();
    const activeSheet = Array.isArray(sheets) ? (sheets.find(s => Number(s.status) === 1) || sheets[0]) : null;
    const maxRow = Math.max(0, Number(activeSheet?.data?.length || activeSheet?.row || 80) - 1);
    const maxCol = Math.max(0, Number(activeSheet?.data?.[0]?.length || activeSheet?.column || 30) - 1);
    const nextRow = clamp(cell.row + rowDelta, 0, maxRow);
    const nextCol = clamp(cell.column + colDelta, 0, maxCol);

    if (typeof window.luckysheet.setRangeShow === "function") {
      window.luckysheet.setRangeShow({ row: [nextRow, nextRow], column: [nextCol, nextCol] });
    } else {
      window.luckysheet.setluckysheet_select_save?.([{
        row: [nextRow, nextRow],
        column: [nextCol, nextCol],
        row_focus: nextRow,
        column_focus: nextCol
      }]);
    }

    announceCellEditing({ row: nextRow, column: nextCol });
    setTimeout(focusLuckysheetInput, 20);
  };

  const resetDirectEntry = () => {
    directEntry = { row: null, column: null, value: "" };
  };

  const renderMentionUsers = () => {
    if (!mentionList) return;
    const query = (mentionSearch?.value || "").trim().toLowerCase();
    mentionList.innerHTML = "";
    const users = mentionUsers.filter(user => {
      if (user.userId === currentUser.id) return false;
      const haystack = `${user.displayName} ${user.userName}`.toLowerCase();
      return !query || haystack.includes(query);
    });

    users.forEach(user => {
      const button = document.createElement("button");
      button.type = "button";
      button.dataset.userId = user.userId.toString();
      const avatar = document.createElement("span");
      avatar.className = "avatar";
      avatar.setAttribute("style", avatarStyle(user.avatarHue));
      avatar.textContent = initialFor(user.displayName, user.userName);
      const copy = document.createElement("span");
      const name = document.createElement("strong");
      name.textContent = user.displayName;
      const number = document.createElement("em");
      number.textContent = user.userName;
      copy.append(name, number);
      button.append(avatar, copy);
      button.addEventListener("click", () => applyMentionToSelectedCell(user));
      mentionList.appendChild(button);
    });

    if (mentionEmpty) {
      mentionEmpty.hidden = users.length > 0;
    }

    if (mentionPicker && !mentionPicker.hidden) {
      positionFloatingPanelNearCell(mentionPicker, selectedMentionCell || getSelectedCell());
    }
  };

  const showMentionPicker = cell => {
    if (!canEdit || !mentionPicker || !cell) return;
    selectedMentionCell = { ...cell, sheetIndex: getActiveSheetIndex() };
    mentionPicker.hidden = false;
    renderMentionUsers();
    positionFloatingPanelNearCell(mentionPicker, selectedMentionCell);
    setTimeout(() => {
      positionFloatingPanelNearCell(mentionPicker, selectedMentionCell);
      mentionSearch?.focus({ preventScroll: true });
    }, 0);
  };

  const hideMentionPicker = () => {
    if (mentionPicker) mentionPicker.hidden = true;
    if (mentionSearch) mentionSearch.value = "";
    selectedMentionCell = null;
  };

  const hideUserCard = () => {
    if (userCard) userCard.hidden = true;
  };

  const hideMentionFloaters = () => {
    hideMentionPicker();
    hideUserCard();
  };

  const isInsideMentionFloater = target =>
    target instanceof Node &&
    ((mentionPicker && mentionPicker.contains(target)) || (userCard && userCard.contains(target)));

  const parseNumericCellText = text => {
    if (typeof text !== "string") return null;
    const trimmed = text.trim();
    if (!trimmed || /^0\d+/.test(trimmed) || /^-0\d+/.test(trimmed)) return null;
    if (!/^-?\d+(?:\.\d+)?$/.test(trimmed)) return null;
    const numeric = Number(trimmed);
    return Number.isFinite(numeric) ? numeric : null;
  };

  const writeSheetCellValue = (row, column, value, mentions) => {
    const text = value ?? "";
    const data = window.luckysheet?.flowdata?.();
    const current = Array.isArray(data) && Array.isArray(data[row]) ? data[row][column] : null;
    const cellValue = current && typeof current === "object" && !Array.isArray(current)
      ? { ...current }
      : {};

    delete cellValue.f;
    const numericValue = !mentions?.length ? parseNumericCellText(text) : null;
    if (numericValue !== null) {
      cellValue.v = numericValue;
      cellValue.m = text.trim();
      cellValue.ct = { fa: "General", t: "n" };
    } else {
      cellValue.v = text;
      cellValue.m = text;
      cellValue.ct = cellValue.ct || { fa: "General", t: "g" };
      if (cellValue.ct.t === "n") {
        cellValue.ct = { fa: "General", t: "g" };
      }
    }

    if (mentions === undefined) {
      delete cellValue.mentions;
    } else if (mentions.length) {
      cellValue.mentions = mentions;
    } else {
      delete cellValue.mentions;
    }

    if (Array.isArray(data)) {
      while (data.length <= row) data.push([]);
      if (!Array.isArray(data[row])) data[row] = [];
      data[row][column] = cellValue;
    }

    try {
      window.luckysheet?.setcellvalue?.(row, column, cellValue);
    } catch {
      // 部分表格编辑路径会在 flowdata 中残留临时字符串，此时以上方归一化后的 flowdata 赋值为准
    }
    if (Array.isArray(data)) {
      window.luckysheet?.jfrefreshgrid?.(data, [{ row: [row, row], column: [column, column] }]);
    }
    return cellValue;
  };

  const applyMentionToSelectedCell = user => {
    const cell = selectedMentionCell || getSelectedCell();
    if (!cell) return;

    if (isLuckysheetEditorVisible()) {
      window.luckysheet?.exitEditMode?.();
    }

    const sheetIndex = Number(cell.sheetIndex ?? getActiveSheetIndex());
    const mentionName = user.displayName || user.userName;
    const visibleText = `@${mentionName}`;
    writeSheetCellValue(cell.row, cell.column, visibleText, [
      {
        id: user.userId,
        userId: user.userId,
        userName: user.userName,
        displayName: user.displayName,
        avatarHue: user.avatarHue
      }
    ]);

    Array.from(mentionState.keys())
      .filter(key => key.startsWith(`${sheetIndex}:${cell.row}:${cell.column}:`))
      .forEach(key => mentionState.delete(key));
    rememberMention({ ...user, sheetIndex, row: cell.row, column: cell.column });
    syncLuckysheetEditors(visibleText);
    directEntry = { row: cell.row, column: cell.column, value: visibleText };
    hideMentionPicker();
    setTimeout(blurHiddenLuckysheetEditors, 0);
    scheduleSave();
    showMentionUserCard(user, cell);
  };

  const showMentionUserCard = (user, cell) => {
    if (!userCard) return;
    const avatar = userCard.querySelector("[data-sheet-user-card-avatar]");
    const name = userCard.querySelector("[data-sheet-user-card-name]");
    const number = userCard.querySelector("[data-sheet-user-card-number]");
    if (avatar) {
      avatar.textContent = initialFor(user.displayName, user.userName);
      avatar.setAttribute("style", avatarStyle(user.avatarHue));
    }
    if (name) name.textContent = user.displayName;
    if (number) number.textContent = user.userName;
    userCard.hidden = false;
    positionFloatingPanelNearCell(userCard, cell || getSelectedCell());
  };

  const hideCollaborationPanel = () => {
    clearTimeout(collaborationDismissTimer);
    if (!collaborationPanel) return;

    collaborationPanel.classList.remove("is-visible");
    setTimeout(() => {
      if (!collaborationPanel.classList.contains("is-visible")) {
        collaborationPanel.hidden = true;
      }
    }, 180);
  };

  const showCollaborationPanel = (message, duration = 5200) => {
    if (syncState && message) {
      syncState.textContent = message;
    }
    if (!collaborationPanel) return;

    collaborationPanel.hidden = false;
    requestAnimationFrame(() => collaborationPanel.classList.add("is-visible"));
    clearTimeout(collaborationDismissTimer);
    if (duration > 0) {
      collaborationDismissTimer = setTimeout(hideCollaborationPanel, duration);
    }
  };

  const renderEditingUsers = () => {
    if (!editingList) return;
    editingList.innerHTML = "";
    const active = Array.from(editingUsers.values())
      .filter(item => Date.now() - item.seenAt < 9000)
      .slice(0, 5);
    active.forEach(item => {
      const row = document.createElement("div");
      row.className = "sheet-editing-user";
      const avatar = document.createElement("span");
      avatar.className = "avatar";
      avatar.setAttribute("style", avatarStyle(item.avatarHue));
      avatar.textContent = initialFor(item.displayName, item.userName);
      const copy = document.createElement("span");
      const name = document.createElement("strong");
      name.textContent = item.displayName;
      const detail = document.createElement("em");
      detail.textContent = `${cellLabel(item.row, item.column)} 正在编辑`;
      copy.append(name, detail);
      row.append(avatar, copy);
      editingList.appendChild(row);
    });
  };

  const markEditingUser = activity => {
    if (!activity || Number(activity.userId) === currentUser.id) return;
    editingUsers.set(Number(activity.userId), {
      userId: Number(activity.userId),
      userName: activity.userName || "",
      displayName: activity.displayName || "",
      avatarHue: Number(activity.avatarHue || 204),
      row: Number(activity.row || 0),
      column: Number(activity.column || 0),
      seenAt: Date.now()
    });
    renderEditingUsers();
    showCollaborationPanel(`${activity.displayName || activity.userName || "用户"} 正在编辑 ${cellLabel(activity.row, activity.column)}`);
    setTimeout(renderEditingUsers, 9500);
  };

  const announceCellEditing = cell => {
    if (!hubConnection || hubConnection.state !== "Connected" || !cell) return;
    const now = Date.now();
    const key = `${cell.row}:${cell.column}`;
    if (key === lastEditSignal && now - lastEditSignalAt < 1800) return;
    lastEditSignal = key;
    lastEditSignalAt = now;
    hubConnection.invoke("BeginCellEdit", {
      documentId: Number(documentId),
      sheetIndex: getActiveSheetIndex(),
      row: cell.row,
      column: cell.column,
      userId: currentUser.id,
      userName: currentUser.userName,
      displayName: currentUser.displayName,
      avatarHue: currentUser.avatarHue,
      at: new Date().toISOString()
    }).catch(() => {});
  };

  const refreshRemoteWorkbook = async () => {
    if (hasUnsavedWorkbookChanges || isLuckysheetEditorVisible()) {
      pendingRemoteWorkbookRefresh = true;
      clearTimeout(remoteRefreshTimer);
      remoteRefreshTimer = setTimeout(refreshRemoteWorkbook, 1600);
      return;
    }

    const [workbookPayload, mentions] = await Promise.all([
      fetch(`/api/documents/${documentId}/workbook`, { credentials: "same-origin" })
        .then(async r => {
          const json = await r.text();
          return { json, workbook: JSON.parse(json) };
        })
        .catch(() => null),
      fetch(`/api/documents/${documentId}/mentions`, { credentials: "same-origin" }).then(r => r.json()).catch(() => [])
    ]);
    const workbook = workbookPayload?.workbook;
    if (!Array.isArray(workbook) || !workbook.length || !window.luckysheet) return;
    const normalizedWorkbook = normalizeWorkbook(workbook);
    const incomingJson = JSON.stringify(toCanonicalWorkbook(normalizedWorkbook));
    if (incomingJson === lastSyncedWorkbookJson) {
      pendingRemoteWorkbookRefresh = false;
      return;
    }

    let didMerge = false;
    runWithoutRemoteSave(() => {
      mentionState.clear();
      (Array.isArray(mentions) ? mentions : []).forEach(rememberMention);
      didMerge = mergeRemoteWorkbookSilently(normalizedWorkbook);
      markWorkbookSynced(JSON.stringify(getWorkbookData()));
    });
    showCollaborationPanel("已同步其他用户的修改");
  };

  const setupDocumentHub = () => {
    if (!window.signalR) {
      showCollaborationPanel("协作脚本未加载");
      return;
    }

    hubConnection = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/documents")
      .withAutomaticReconnect()
      .build();

    hubConnection.on("ReceiveCellEditing", activity => {
      markEditingUser(activity);
    });

    hubConnection.on("ReceiveWorkbookSaved", update => {
      if (Number(update.actorId) === currentUser.id) return;
      showCollaborationPanel(`${update.displayName || update.userName || "其他用户"} 已保存，正在同步`);
      clearTimeout(remoteRefreshTimer);
      remoteRefreshTimer = setTimeout(() => refreshRemoteWorkbook().catch(() => {
        showCollaborationPanel("同步失败，稍后会再次尝试");
      }), 900);
    });

    hubConnection.on("ReceiveDocumentRenamed", update => {
      if (update?.title) {
        window.updateDocumentTitle?.(update.title);
      }
    });

    hubConnection.on("ReceiveUserJoined", actor => {
      if (Number(actor.id) !== currentUser.id) {
        showCollaborationPanel(`${actor.displayName || actor.userName || "用户"} 已加入协作`);
      }
    });

    hubConnection.onreconnecting(() => {
      updateHubIndicator("reconnecting", "协作重连中");
      showCollaborationPanel("协作通道正在重连");
    });

    hubConnection.onreconnected(() => {
      hubConnection.invoke("JoinDocument", Number(documentId)).catch(() => {});
      updateHubIndicator("connected", "实时协作已连接");
      showCollaborationPanel("协作通道已恢复");
    });

    hubConnection.onclose(() => {
      updateHubIndicator("offline", "协作通道已断开");
      showCollaborationPanel("协作通道已断开");
      if (leavingDocument) return;
      setTimeout(() => {
        if (leavingDocument || hubConnection.state !== "Disconnected") return;
        hubConnection.start()
          .then(() => hubConnection.invoke("JoinDocument", Number(documentId)))
          .then(() => {
            updateHubIndicator("connected", "实时协作已连接");
            showCollaborationPanel("协作通道已恢复");
          })
          .catch(() => {
            updateHubIndicator("offline", "协作连接失败");
            showCollaborationPanel("协作通道连接失败");
          });
      }, 2000);
    });

    hubConnection.start()
      .then(() => hubConnection.invoke("JoinDocument", Number(documentId)))
      .then(() => {
        updateHubIndicator("connected", "实时协作已连接");
        showCollaborationPanel("协作通道已连接", 3600);
      })
      .catch(() => {
        updateHubIndicator("offline", "协作连接失败");
        showCollaborationPanel("协作通道连接失败");
      });
  };

  const setDirectCellValue = (cell, value) => {
    writeSheetCellValue(cell.row, cell.column, value);
    syncLuckysheetEditors(value);
    const sheetIndex = getActiveSheetIndex();
    Array.from(mentionState.keys())
      .filter(key => key.startsWith(`${sheetIndex}:${cell.row}:${cell.column}:`))
      .forEach(key => mentionState.delete(key));
    const flowCell = getFlowCell(cell.row, cell.column);
    if (flowCell && typeof flowCell === "object" && Array.isArray(flowCell.mentions)) {
      delete flowCell.mentions;
    }
    directEntry = { row: cell.row, column: cell.column, value };
    scheduleSave();
  };

  const isFormulaSearchVisible = () => {
    const box = document.getElementById("luckysheet-formula-search-c");
    return box instanceof HTMLElement && getComputedStyle(box).display !== "none";
  };

  const installSheetKeyboardContinuity = () => {
    holder.addEventListener("pointerdown", event => {
      sheetKeyboardActive = true;
      const target = event.target;
      if (target instanceof HTMLElement && target.closest("#luckysheet-functionbox-cell")) {
        return;
      }
      blurHiddenLuckysheetEditors();
    });

    holder.addEventListener("focusin", () => {
      sheetKeyboardActive = true;
    });

    document.addEventListener("pointerdown", event => {
      if (!holder.contains(event.target) && !isInsideMentionFloater(event.target)) {
        sheetKeyboardActive = false;
        resetDirectEntry();
        hideMentionFloaters();
      }
    }, true);

    document.addEventListener("keydown", event => {
      if (!canEdit || !sheetKeyboardActive || !window.luckysheet) return;
      if (event.isComposing || event.keyCode === 229 || event.key === "Process") return;
      if (event.ctrlKey || event.metaKey || event.altKey) return;

      const target = event.target;
      const isFormulaBarTarget = target instanceof HTMLElement && Boolean(target.closest("#luckysheet-functionbox-cell"));
      const isRichEditorTarget = target instanceof HTMLElement && Boolean(target.closest("#luckysheet-rich-text-editor"));
      const isOtherInputTarget = target instanceof HTMLElement &&
        isTextEditingTarget(target) &&
        !isFormulaBarTarget &&
        !isRichEditorTarget;
      if (isOtherInputTarget) return;

      const modalMask = document.getElementById("luckysheet-modal-dialog-mask");
      if (modalMask instanceof HTMLElement && getComputedStyle(modalMask).display !== "none") return;

      const isActiveImageVisible = () => {
        const activeImg = document.getElementById("luckysheet-modal-dialog-activeImage");
        const cropImg = document.getElementById("luckysheet-modal-dialog-cropping");
        return Boolean(
          (activeImg instanceof HTMLElement && getComputedStyle(activeImg).display !== "none") ||
          (cropImg instanceof HTMLElement && getComputedStyle(cropImg).display !== "none")
        );
      };
      if (isActiveImageVisible()) return;

      if (event.key === "Tab") {
        if (isFormulaSearchVisible()) return;
        event.preventDefault();
        event.stopPropagation();
        if (isLuckysheetEditorVisible()) {
          window.luckysheet.exitEditMode?.();
        }
        if (isFormulaBarTarget) {
          target.blur();
        }
        resetDirectEntry();
        hideMentionFloaters();
        moveSelectedCell(0, event.shiftKey ? -1 : 1);
        return;
      }

      if (event.key === "Enter") {
        if (isFormulaSearchVisible()) return;
        event.preventDefault();
        event.stopPropagation();
        if (isLuckysheetEditorVisible()) {
          window.luckysheet.exitEditMode?.();
        }
        if (isFormulaBarTarget) {
          target.blur();
        }
        resetDirectEntry();
        hideMentionFloaters();
        moveSelectedCell(event.shiftKey ? -1 : 1, 0);
        return;
      }

      if (isLuckysheetEditorVisible() || isFormulaBarTarget) return;

      if (["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Escape"].includes(event.key)) {
        resetDirectEntry();
        hideMentionFloaters();
        setTimeout(focusLuckysheetInput, 20);
        return;
      }

      const cell = getSelectedCell();
      if (!cell) return;

      if (event.key === "@") {
        event.preventDefault();
        showMentionPicker(cell);
        announceCellEditing(cell);
        return;
      }

      if (event.key === "Delete" || event.key === "Backspace") {
        event.preventDefault();
        const selection = window.luckysheet?.getluckysheet_select_save?.();
        const hasMultiCellSelection = Array.isArray(selection) && selection.some(range => {
          const r0 = Number(range?.row?.[0]);
          const r1 = Number(range?.row?.[1]);
          const c0 = Number(range?.column?.[0]);
          const c1 = Number(range?.column?.[1]);
          return Number.isInteger(r0) && Number.isInteger(r1) && Number.isInteger(c0) && Number.isInteger(c1) && (r1 > r0 || c1 > c0);
        });
        if (hasMultiCellSelection) {
          selection.forEach(range => {
            const r0 = Math.min(Number(range.row[0]), Number(range.row[1]));
            const r1 = Math.max(Number(range.row[0]), Number(range.row[1]));
            const c0 = Math.min(Number(range.column[0]), Number(range.column[1]));
            const c1 = Math.max(Number(range.column[0]), Number(range.column[1]));
            for (let r = r0; r <= r1; r += 1) {
              for (let c = c0; c <= c1; c += 1) {
                setDirectCellValue({ row: r, column: c }, "");
              }
            }
          });
          resetDirectEntry();
        } else {
          setDirectCellValue(cell, "");
        }
        announceCellEditing(cell);
        hideMentionFloaters();
        setTimeout(focusLuckysheetInput, 0);
        return;
      }
    }, true);
  };

  const applyZoom = value => {
    zoom = Math.min(1.45, Math.max(.7, value));
    zoomFrame?.style.setProperty("--sheet-zoom", zoom.toString());
    if (zoomLabel) {
      zoomLabel.textContent = `${Math.round(zoom * 100)}%`;
    }
    setTimeout(() => window.luckysheet?.resize?.(), 80);
  };

  const setFocusMode = active => {
    document.body.classList.toggle("sheet-focus-mode", active);
    document.querySelector("[data-sheet-focus]")?.classList.toggle("active", active);
    setTimeout(() => window.luckysheet?.resize?.(), 120);
  };

  document.querySelector("[data-save-workbook]")?.addEventListener("click", () => {
    saveWorkbook(false).catch(error => {
      console.error(error);
      showSaveButtonState("error", "保存失败");
    });
  });
  document.querySelector("[data-focus-save]")?.addEventListener("click", () => {
    saveWorkbook(false).catch(error => {
      console.error(error);
      showSaveButtonState("error", "保存失败");
    });
  });
  document.querySelector("[data-sheet-zoom='in']")?.addEventListener("click", () => applyZoom(zoom + .1));
  document.querySelector("[data-sheet-zoom='out']")?.addEventListener("click", () => applyZoom(zoom - .1));
  document.querySelector("[data-sheet-focus]")?.addEventListener("click", () => {
    setFocusMode(!document.body.classList.contains("sheet-focus-mode"));
  });
  document.querySelector("[data-sheet-focus-exit]")?.addEventListener("click", () => {
    setFocusMode(false);
  });
  document.querySelector("[data-sheet-collab-toggle]")?.addEventListener("click", () => {
    if (!collaborationPanel) return;
    if (collaborationPanel.hidden || !collaborationPanel.classList.contains("is-visible")) {
      showCollaborationPanel(syncState?.textContent || "实时协作状态", 0);
    } else {
      hideCollaborationPanel();
    }
  });
  document.addEventListener("keydown", event => {
    if (event.key === "Escape" && document.body.classList.contains("sheet-focus-mode")) {
      setFocusMode(false);
    }
  });
  document.querySelector("[data-sheet-mention-close]")?.addEventListener("click", hideMentionPicker);
  document.querySelector("[data-sheet-user-card-close]")?.addEventListener("click", () => {
    hideUserCard();
  });
  collaborationClose?.addEventListener("click", hideCollaborationPanel);
  mentionSearch?.addEventListener("input", renderMentionUsers);
  holder.classList.toggle("sheet-readonly", !canEdit);
  document.addEventListener("click", event => {
    if (canEdit) return;
    const target = event.target;
    if (target instanceof HTMLElement && target.closest("#luckysheet-insertImg-btn-title, #luckysheetInsertImage")) {
      event.preventDefault();
      event.stopPropagation();
    }
  }, true);
  document.addEventListener("change", event => {
    const target = event.target;
    if (!(target instanceof HTMLInputElement) || target.id !== "luckysheet-imgUpload") return;
    if (!canEdit || !target.files || target.files.length === 0) {
      event.stopImmediatePropagation();
    }
  }, true);
  holder.addEventListener("pointerup", event => {
    const target = event.target;
    const clickedImage = target instanceof HTMLElement &&
      Boolean(target.closest("#luckysheet-image-showBoxs, #luckysheet-modal-dialog-activeImage, #luckysheet-modal-dialog-cropping"));
    const clickedGrid = !clickedImage && target instanceof HTMLElement &&
      Boolean(target.closest("#luckysheet-cell-main, #luckysheet-grid-window-1"));
    setTimeout(() => {
      const cell = getSelectedCell();
      if (clickedGrid) {
        blurHiddenLuckysheetEditors();
        focusLuckysheetInput();
      }
      announceCellEditing(cell);
      const mentions = mentionsForCell(cell);
      if (mentions.length) {
        hideMentionPicker();
        showMentionUserCard(mentions[0], cell);
      } else {
        hideUserCard();
        const sameMentionCell = selectedMentionCell &&
          cell &&
          selectedMentionCell.row === cell.row &&
          selectedMentionCell.column === cell.column &&
          selectedMentionCell.sheetIndex === getActiveSheetIndex();
        if (!sameMentionCell) {
          hideMentionPicker();
        }
      }
    }, 0);
  });
  document.addEventListener("input", event => {
    const target = event.target;
    if (!(target instanceof HTMLElement)) return;
    if (target.id !== "luckysheet-functionbox-cell" && target.id !== "luckysheet-rich-text-editor") return;
    const text = "value" in target ? target.value : target.textContent || target.getAttribute("value") || "";
    const typedAt = event instanceof InputEvent && event.data === "@";
    if (typedAt || text.endsWith("@")) {
      showMentionPicker(getSelectedCell());
    }
  }, true);
  window.addEventListener("resize", () => {
    if (mentionPicker && !mentionPicker.hidden) {
      positionFloatingPanelNearCell(mentionPicker, selectedMentionCell || getSelectedCell());
    }
    if (userCard && !userCard.hidden) {
      positionFloatingPanelNearCell(userCard, getSelectedCell());
    }
  });
  window.addEventListener("scroll", () => {
    if (mentionPicker && !mentionPicker.hidden) {
      positionFloatingPanelNearCell(mentionPicker, selectedMentionCell || getSelectedCell());
    }
    if (userCard && !userCard.hidden) {
      positionFloatingPanelNearCell(userCard, getSelectedCell());
    }
  }, true);

  const connectTableSocket = () => {
    if (leavingDocument || !window.WebSocket) return;
    const protocol = location.protocol === "https:" ? "wss:" : "ws:";
    const socket = new WebSocket(`${protocol}//${location.host}/ws/documents/${documentId}`);
    socket.addEventListener("message", event => {
      let update;
      try {
        update = JSON.parse(event.data);
      } catch {
        return;
      }

      const row = Number(update.rowNo ?? update.RowNo) - 1;
      const column = Number(update.colNo ?? update.ColNo) - 1;
      if (!Number.isInteger(row) || !Number.isInteger(column) || row < 0 || column < 0) return;
      const sheets = window.luckysheet?.getLuckysheetfile?.() || window.luckysheet?.getAllSheets?.();
      const sheet = Array.isArray(sheets) ? sheets[0] : null;
      if (!sheet) return;
      const raw = update.value ?? update.Value ?? "";
      const value = raw === "" ? null : { v: raw, m: String(raw) };
      runWithoutRemoteSave(() => {
        const changedRanges = [];
        applySheetCellSilently(sheet, row, column, value, changedRanges);
        if (changedRanges.length) {
          const data = window.luckysheet?.flowdata?.();
          window.luckysheet?.jfrefreshgrid?.(data, changedRanges);
        }
      });
    });
    socket.addEventListener("close", () => {
      if (leavingDocument) return;
      setTimeout(connectTableSocket, 2000);
    });
  };

  window.addEventListener("beforeunload", () => {
    leavingDocument = true;
    if (!canEdit || !window.luckysheet || !navigator.sendBeacon) return;
    const workbookData = getWorkbookData();
    const contentJson = JSON.stringify(workbookData);
    if (!hasUnsavedWorkbookChanges && contentJson === lastSyncedWorkbookJson) return;

    navigator.sendBeacon(
      `/api/documents/${documentId}/workbook`,
      new Blob([
        JSON.stringify({
          contentJson,
          mentions: collectMentionsFromWorkbook(workbookData)
        })
      ], { type: "application/json" })
    );

    if (hubConnection?.state === "Connected") {
      hubConnection.invoke("LeaveDocument", Number(documentId)).finally(() => hubConnection.stop()).catch(() => {});
    }
  });

  const createLuckysheet = data => {
    const sheetTitle = document.querySelector("[data-title-label]")?.textContent.trim() || "\u5728\u7ebf\u8868\u683c";
    window.luckysheet.create({
      container: "sheet",
      lang: "zh",
      data,
      title: sheetTitle,
      allowEdit: canEdit,
      showinfobar: false,
      showsheetbar: true,
      showtoolbar: true,
      showstatisticBar: true,
      enableAddRow: canEdit,
      enableAddBackTop: true,
      row: 80,
      column: 30,
      hook: {
        cellUpdated: () => {
          scheduleSave();
          announceCellEditing(getSelectedCell());
        },
        updated: () => {
          scheduleSave();
        },
        rangeSelect: () => announceCellEditing(getSelectedCell())
      }
    });
    applyZoom(zoom);
  };

  Promise.all([
    fetch(`/api/documents/${documentId}/workbook`, { credentials: "same-origin" }).then(r => r.json()).catch(() => null),
    fetch(`/api/documents/${documentId}/cells`, { credentials: "same-origin" }).then(r => r.json()).catch(() => []),
    fetch(`/api/documents/${documentId}/mention-users`, { credentials: "same-origin" }).then(r => r.json()).catch(() => []),
    fetch(`/api/documents/${documentId}/mentions`, { credentials: "same-origin" }).then(r => r.json()).catch(() => [])
  ]).then(([workbook, legacyCells, users, mentions]) => {
    if (!window.luckysheet) {
      holder.innerHTML = "<div class='message danger'>\u8868\u683c\u7f16\u8f91\u5e93\u52a0\u8f7d\u5931\u8d25\uff0c\u8bf7\u786e\u8ba4\u73b0\u573a\u7f51\u7edc\u6216\u6539\u4e3a\u672c\u5730\u90e8\u7f72\u4f9d\u8d56\u3002</div>";
      return;
    }

    mentionUsers = (Array.isArray(users) ? users : []).map(normalizeMentionUser);
    (Array.isArray(mentions) ? mentions : []).forEach(rememberMention);
    const data = normalizeWorkbook(Array.isArray(workbook) && workbook.length ? workbook : legacyCellsToSheet(legacyCells));
    createLuckysheet(data);
    markWorkbookSynced(JSON.stringify(getWorkbookData()));

    applyZoom(1);
    installSheetKeyboardContinuity();
    setupDocumentHub();
    connectTableSocket();
    setTimeout(() => {
      window.luckysheet?.setluckysheet_select_save?.([{ row: [0, 0], column: [0, 0] }]);
      window.luckysheet?.resize?.();
      document.querySelector("#luckysheet-cell-main")?.scrollTo(0, 0);
      document.querySelector("#luckysheet-scrollbar-x")?.scrollTo(0, 0);
      document.querySelector("#luckysheet-scrollbar-y")?.scrollTo(0, 0);
      if (canEdit) {
        sheetKeyboardActive = true;
        focusLuckysheetInput();
      }
    }, 200);

    window.addEventListener("resize", () => window.luckysheet?.resize?.());
    if (canEdit) {
      setInterval(() => {
        if (hasUnsavedWorkbookChanges) {
          saveWorkbook(true).catch(() => {});
        }
      }, 15000);
    }
  });

})();

const CODE_PREVIEW_LINE_LIMIT = 10;

const highlightCodeBlock = (block, collapsed) => {
  const source = block.querySelector("[data-code-source]");
  const code = block.querySelector("code");
  if (!source || !code || !window.hljs) return;
  const full = source.value.replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
  const lines = full.length ? full.split("\n") : [];
  const limit = Math.max(1, Number(block.dataset.previewLines || CODE_PREVIEW_LINE_LIMIT));
  const visibleLines = collapsed && lines.length > limit ? lines.slice(0, limit) : lines;
  const visible = visibleLines.join("\n");
  const gutter = block.querySelector("[data-code-lines]");
  if (gutter) {
    gutter.textContent = visibleLines.map((_, idx) => idx + 1).join("\n");
  }
  const language = block.dataset.highlight || "plaintext";
  let highlighted;
  try {
    highlighted = window.hljs.highlight(visible, { language, ignoreIllegals: true }).value;
  } catch {
    highlighted = window.hljs.highlight(visible, { language: "plaintext", ignoreIllegals: true }).value;
  }
  code.innerHTML = highlighted;
};

document.querySelectorAll("[data-code-block]").forEach(block => {
  highlightCodeBlock(block, block.dataset.collapsed === "true");
});

const copyWithExecCommand = value => new Promise((resolve, reject) => {
  const area = document.createElement("textarea");
  area.value = value;
  area.setAttribute("readonly", "");
  area.style.position = "fixed";
  area.style.left = "-9999px";
  document.body.appendChild(area);
  area.focus();
  area.select();
  const copied = document.execCommand("copy");
  area.remove();
  copied ? resolve() : reject(new Error("copy failed"));
});

const copyFullText = value => {
  const text = value ?? "";
  if (navigator.clipboard && window.isSecureContext) {
    return navigator.clipboard.writeText(text).catch(() => copyWithExecCommand(text));
  }
  return copyWithExecCommand(text);
};

const COPY_CHECK_SVG = '<svg class="copy-feedback-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M5 13l4 4L19 7" /></svg>';
const COPY_FAIL_SVG = '<svg class="copy-feedback-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 8v5" /><path d="M12 16h.01" /><circle cx="12" cy="12" r="9" /></svg>';
const copyFeedbackTimers = new WeakMap();

const resetCopyButtonFeedback = button => {
  if (!button) return;
  const prevTimer = copyFeedbackTimers.get(button);
  if (prevTimer) {
    clearTimeout(prevTimer);
    copyFeedbackTimers.delete(button);
  }
  button.classList.remove("is-copied", "is-copy-failed");
  if (button.dataset.copyIdleHtml !== undefined) {
    button.innerHTML = button.dataset.copyIdleHtml;
  }
};

const setCopyButtonFeedback = (button, ok, options = {}) => {
  if (!button) return;
  const duration = options.duration ?? 1600;
  if (button.dataset.copyIdleHtml === undefined) {
    button.dataset.copyIdleHtml = button.innerHTML;
  }
  const prevTimer = copyFeedbackTimers.get(button);
  if (prevTimer) clearTimeout(prevTimer);

  button.classList.remove("is-copied", "is-copy-failed");
  void button.offsetWidth;
  if (ok) {
    button.classList.add("is-copied");
    button.innerHTML = `${COPY_CHECK_SVG}<span>${options.successText || "已复制"}</span>`;
  } else {
    button.classList.add("is-copy-failed");
    button.innerHTML = `${COPY_FAIL_SVG}<span>${options.failText || "复制失败"}</span>`;
  }

  const timer = setTimeout(() => {
    resetCopyButtonFeedback(button);
  }, duration);
  copyFeedbackTimers.set(button, timer);
};

const copyTextWithFeedback = (button, value, options = {}) => copyFullText(value)
  .then(() => {
    setCopyButtonFeedback(button, true, options);
    return true;
  })
  .catch(() => {
    setCopyButtonFeedback(button, false, options);
    return false;
  });

window.copyFullText = copyFullText;
window.copyTextWithFeedback = copyTextWithFeedback;
window.highlightForumCode = highlightCodeBlock;

/* 代码块全屏阅读弹窗、行号渲染与一键复制 */
(() => {
  let codeModal = null;
  let currentFullText = "";

  const closeCodeModal = () => {
    if (!codeModal) return;
    codeModal.hidden = true;
    document.body.classList.remove("modal-open");
  };

  const ensureCodeModal = () => {
    if (codeModal) return codeModal;
    codeModal = document.createElement("div");
    codeModal.className = "code-reader-modal";
    codeModal.setAttribute("data-code-modal", "");
    codeModal.hidden = true;
    codeModal.innerHTML = `
      <div class="code-reader-backdrop" data-code-modal-close></div>
      <div class="code-reader-dialog" role="dialog" aria-modal="true" aria-label="全屏代码阅读器">
        <header class="code-reader-bar">
          <div class="code-reader-meta">
            <span class="code-block-lang" data-cm-lang></span>
            <strong class="code-reader-file" data-cm-file></strong>
            <span class="code-block-lines" data-cm-lines></span>
          </div>
          <div class="code-reader-actions">
            <a class="code-action-link" data-cm-download hidden>下载文件</a>
            <button type="button" class="code-reader-copy" data-cm-copy>复制全部</button>
            <button type="button" class="code-reader-close" data-code-modal-close aria-label="关闭">&times;</button>
          </div>
        </header>
        <div class="code-reader-body">
          <span class="code-line-numbers" aria-hidden="true" data-cm-gutter></span>
          <code class="hljs" data-cm-code></code>
        </div>
      </div>
    `;
    document.body.appendChild(codeModal);

    codeModal.addEventListener("click", event => {
      if (event.target.closest("[data-code-modal-close]")) {
        closeCodeModal();
        return;
      }
      const copyBtn = event.target.closest("[data-cm-copy]");
      if (copyBtn) {
        copyTextWithFeedback(copyBtn, currentFullText);
      }
    });

    document.addEventListener("keydown", event => {
      if (event.key === "Escape" && codeModal && !codeModal.hidden) {
        event.preventDefault();
        closeCodeModal();
      }
    });
    return codeModal;
  };

  const openCodeModal = block => {
    const source = block.querySelector("[data-code-source]");
    if (!source) return;
    const modal = ensureCodeModal();
    const full = source.value.replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
    currentFullText = full;
    const lines = full.length ? full.split("\n") : [];
    const language = block.dataset.highlight || "plaintext";
    const langLabel = block.dataset.langLabel || block.querySelector(".code-block-lang")?.textContent?.trim() || "纯文本";
    const fileName = block.dataset.fileName || block.querySelector(".code-block-file")?.textContent?.trim() || "";
    const fileSize = block.dataset.fileSize || "";
    const downloadUrl = block.dataset.downloadUrl || "";

    modal.querySelector("[data-cm-lang]").textContent = langLabel;
    const fileEl = modal.querySelector("[data-cm-file]");
    fileEl.textContent = fileName || "代码片段";
    modal.querySelector("[data-cm-lines]").textContent = fileSize ? `共 ${lines.length} 行 · ${fileSize}` : `共 ${lines.length} 行`;

    const dl = modal.querySelector("[data-cm-download]");
    if (downloadUrl) {
      dl.href = downloadUrl;
      dl.hidden = false;
    } else {
      dl.hidden = true;
    }

    modal.querySelector("[data-cm-gutter]").textContent = lines.map((_, idx) => idx + 1).join("\n");
    const codeEl = modal.querySelector("[data-cm-code]");
    codeEl.className = `hljs language-${language}`;
    if (window.hljs) {
      try {
        codeEl.innerHTML = window.hljs.highlight(full, { language, ignoreIllegals: true }).value;
      } catch {
        codeEl.innerHTML = window.hljs.highlight(full, { language: "plaintext", ignoreIllegals: true }).value;
      }
    } else {
      codeEl.textContent = full;
    }

    resetCopyButtonFeedback(modal.querySelector("[data-cm-copy]"));
    modal.hidden = false;
    document.body.classList.add("modal-open");
    modal.querySelector(".code-reader-body")?.scrollTo(0, 0);
    modal.querySelector("[data-code-modal-close]")?.focus();
  };

  document.addEventListener("click", event => {
    const fullscreen = event.target.closest("[data-code-fullscreen]");
    if (fullscreen) {
      const block = fullscreen.closest("[data-code-block]");
      if (block) openCodeModal(block);
      return;
    }

    const toggle = event.target.closest("[data-code-toggle]");
    if (toggle) {
      const block = toggle.closest("[data-code-block]");
      if (!block) return;
      const nextCollapsed = block.dataset.collapsed !== "true";
      block.dataset.collapsed = nextCollapsed ? "true" : "false";
      const limit = Math.max(1, Number(block.dataset.previewLines || CODE_PREVIEW_LINE_LIMIT));
      const source = block.querySelector("[data-code-source]");
      const full = (source?.value || "").replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
      const total = full.length ? full.split("\n").length : Number(block.dataset.totalLines || 0);
      const hiddenCount = Math.max(0, total - limit);
      toggle.textContent = nextCollapsed
        ? `展开剩余 ${hiddenCount} 行（共 ${total} 行）`
        : "收起代码预览";
      highlightCodeBlock(block, nextCollapsed);
      if (nextCollapsed) {
        block.querySelector(".code-block-body")?.scrollTo(0, 0);
      }
      return;
    }

    const button = event.target.closest("[data-copy-code]");
    if (!button) return;
    const source = button.closest("[data-code-block]")?.querySelector("[data-code-source]");
    copyTextWithFeedback(button, source?.value || "");
  });
})();

/* 全站图片预览灯箱（缩放、拖拽平移、键盘切换与下载） */
(() => {
  let overlay = null;
  let items = [];
  let currentIndex = 0;
  let zoom = 100;
  let panX = 0;
  let panY = 0;
  let dragging = false;
  let dragPointerId = null;
  let dragStartX = 0;
  let dragStartY = 0;
  let dragOriginPanX = 0;
  let dragOriginPanY = 0;
  let dragMoved = false;
  let lastDragEndAt = 0;

  const clampPan = () => {
    if (!overlay) return;
    const stage = overlay.querySelector("[data-lb-stage]");
    const img = overlay.querySelector("[data-lb-img]");
    if (!stage || !img) return;
    const vw = stage.clientWidth;
    const vh = stage.clientHeight;
    const sw = img.offsetWidth * (zoom / 100);
    const sh = img.offsetHeight * (zoom / 100);
    if (!vw || !vh || !sw || !sh) return;

    const maxX = Math.min(
      Math.max(Math.abs(sw - vw) / 2 + 48, Math.min(sw, vw) * 0.25),
      Math.max(0, (vw + sw) / 2 - Math.min(sw / 2, 64))
    );
    const maxY = Math.min(
      Math.max(Math.abs(sh - vh) / 2 + 48, Math.min(sh, vh) * 0.25),
      Math.max(0, (vh + sh) / 2 - Math.min(sh / 2, 64))
    );
    panX = Math.max(-maxX, Math.min(maxX, panX));
    panY = Math.max(-maxY, Math.min(maxY, panY));
  };

  const applyTransform = () => {
    if (!overlay) return;
    const img = overlay.querySelector("[data-lb-img]");
    if (img) {
      img.style.transform = `translate3d(${panX}px, ${panY}px, 0) scale(${zoom / 100})`;
    }
  };

  const endDrag = (markMoved = true) => {
    if (!dragging) return;
    const img = overlay?.querySelector("[data-lb-img]");
    if (img && dragPointerId !== null) {
      try {
        if (img.hasPointerCapture?.(dragPointerId)) {
          img.releasePointerCapture(dragPointerId);
        }
      } catch {}
    }
    if (markMoved && dragMoved) {
      lastDragEndAt = Date.now();
    }
    dragging = false;
    dragPointerId = null;
    dragMoved = false;
    img?.classList.remove("is-dragging");
  };

  const ensureLightbox = () => {
    if (overlay) return overlay;
    overlay = document.createElement("div");
    overlay.className = "image-lightbox";
    overlay.dataset.imageLightbox = "true";
    overlay.hidden = true;
    overlay.setAttribute("role", "dialog");
    overlay.setAttribute("aria-modal", "true");
    overlay.setAttribute("aria-label", "图片预览");
    overlay.innerHTML = `
      <div class="image-lightbox-bar">
        <div class="image-lightbox-meta">
          <span class="image-lightbox-counter" data-lb-counter></span>
          <span class="image-lightbox-name" data-lb-name></span>
        </div>
        <div class="image-lightbox-tools">
          <button type="button" data-lb-zoom-out title="缩小" aria-label="缩小">−</button>
          <span class="image-lightbox-zoom" data-lb-zoom>100%</span>
          <button type="button" data-lb-zoom-in title="放大" aria-label="放大">＋</button>
          <button type="button" data-lb-zoom-reset title="还原比例">1:1</button>
          <a class="image-lightbox-download" data-lb-download download>下载原图</a>
          <button type="button" class="image-lightbox-close" data-lb-close title="关闭 (Esc)" aria-label="关闭">×</button>
        </div>
      </div>
      <div class="image-lightbox-stage" data-lb-stage>
        <button type="button" class="image-lightbox-nav prev" data-lb-prev aria-label="上一张">‹</button>
        <div class="image-lightbox-viewport" data-lb-viewport>
          <img class="image-lightbox-img" data-lb-img alt="" />
        </div>
        <button type="button" class="image-lightbox-nav next" data-lb-next aria-label="下一张">›</button>
      </div>
      <div class="image-lightbox-hint">支持键盘 ← / → 切换图片 · 滚轮或双击缩放 · 按住拖动图片 · 点击空白处或 Esc 关闭</div>
    `;
    document.body.append(overlay);

    const img = overlay.querySelector("[data-lb-img]");
    const stage = overlay.querySelector("[data-lb-stage]");
    const viewport = overlay.querySelector("[data-lb-viewport]");

    overlay.querySelector("[data-lb-close]")?.addEventListener("click", closeLightbox);
    overlay.querySelector("[data-lb-prev]")?.addEventListener("click", () => step(-1));
    overlay.querySelector("[data-lb-next]")?.addEventListener("click", () => step(1));
    overlay.querySelector("[data-lb-zoom-in]")?.addEventListener("click", () => setZoom(zoom + 25));
    overlay.querySelector("[data-lb-zoom-out]")?.addEventListener("click", () => setZoom(zoom - 25));
    overlay.querySelector("[data-lb-zoom-reset]")?.addEventListener("click", () => setZoom(100, true));

    img?.addEventListener("dblclick", () => {
      if (zoom === 100 && Math.abs(panX) < 2 && Math.abs(panY) < 2) {
        setZoom(175, true);
      } else {
        setZoom(100, true);
      }
    });
    if (img) {
      img.draggable = false;
      img.addEventListener("dragstart", event => event.preventDefault());
      img.addEventListener("pointerdown", event => {
        if (overlay.hidden || (event.pointerType === "mouse" && event.button !== 0)) return;
        event.preventDefault();
        dragging = true;
        dragPointerId = event.pointerId;
        dragStartX = event.clientX;
        dragStartY = event.clientY;
        dragOriginPanX = panX;
        dragOriginPanY = panY;
        dragMoved = false;
        img.classList.add("is-dragging");
        try {
          img.setPointerCapture?.(event.pointerId);
        } catch {}
      });
      img.addEventListener("pointermove", event => {
        if (!dragging || event.pointerId !== dragPointerId) return;
        const dx = event.clientX - dragStartX;
        const dy = event.clientY - dragStartY;
        if (!dragMoved && Math.hypot(dx, dy) > 3) {
          dragMoved = true;
        }
        panX = dragOriginPanX + dx;
        panY = dragOriginPanY + dy;
        clampPan();
        applyTransform();
      });
      img.addEventListener("pointerup", event => {
        if (event.pointerId === dragPointerId) endDrag(true);
      });
      img.addEventListener("pointercancel", event => {
        if (event.pointerId === dragPointerId) endDrag(true);
      });
      img.addEventListener("lostpointercapture", () => endDrag(true));
    }

    stage?.addEventListener("click", event => {
      if (Date.now() - lastDragEndAt < 180) return;
      if (event.target === stage || event.target === viewport) {
        closeLightbox();
      }
    });
    stage?.addEventListener("wheel", event => {
      if (overlay.hidden) return;
      event.preventDefault();
      setZoom(zoom + (event.deltaY < 0 ? 15 : -15));
    }, { passive: false });
    window.addEventListener("resize", () => {
      if (overlay && !overlay.hidden) {
        clampPan();
        applyTransform();
      }
    });

    return overlay;
  };

  const setZoom = (next, resetPan = false) => {
    const prevZoom = zoom;
    zoom = Math.max(50, Math.min(300, Math.round(next)));
    if (resetPan) {
      panX = 0;
      panY = 0;
    } else if (prevZoom > 0 && zoom !== prevZoom) {
      const ratio = zoom / prevZoom;
      panX *= ratio;
      panY *= ratio;
      clampPan();
    }
    if (!overlay) return;
    const label = overlay.querySelector("[data-lb-zoom]");
    applyTransform();
    if (label) label.textContent = `${zoom}%`;
  };

  const renderLightbox = () => {
    if (!overlay || items.length === 0) return;
    const item = items[currentIndex];
    const img = overlay.querySelector("[data-lb-img]");
    const counter = overlay.querySelector("[data-lb-counter]");
    const name = overlay.querySelector("[data-lb-name]");
    const download = overlay.querySelector("[data-lb-download]");
    const prev = overlay.querySelector("[data-lb-prev]");
    const next = overlay.querySelector("[data-lb-next]");

    if (img) {
      img.src = item.src || "";
      img.alt = item.name || "图片预览";
    }
    if (counter) {
      counter.textContent = `${currentIndex + 1} / ${items.length}`;
      counter.hidden = items.length <= 1;
    }
    if (name) {
      name.textContent = item.name || "";
    }
    if (download) {
      download.href = item.downloadUrl || item.src || "#";
      if (item.name) download.setAttribute("download", item.name);
      download.hidden = !item.src;
    }
    if (prev) prev.hidden = items.length <= 1;
    if (next) next.hidden = items.length <= 1;
    endDrag(false);
    setZoom(100, true);
  };

  const step = delta => {
    if (items.length <= 1) return;
    currentIndex = (currentIndex + delta + items.length) % items.length;
    renderLightbox();
  };

  const closeLightbox = () => {
    if (!overlay || overlay.hidden) return;
    endDrag(false);
    overlay.hidden = true;
    const announcementOpen = document.querySelector("[data-announcement-modal]:not([hidden])");
    if (!announcementOpen) {
      document.body.classList.remove("modal-open");
    }
  };

  const openLightbox = (nextItems, startIndex = 0) => {
    if (!Array.isArray(nextItems) || nextItems.length === 0) return;
    ensureLightbox();
    items = nextItems;
    currentIndex = Math.max(0, Math.min(startIndex, items.length - 1));
    renderLightbox();
    overlay.hidden = false;
    document.body.classList.add("modal-open");
    overlay.querySelector("[data-lb-close]")?.focus();
  };

  window.openImageLightbox = openLightbox;

  document.addEventListener("click", event => {
    if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
      return;
    }
    const link = event.target.closest?.("a.attachment-image");
    if (!link) return;
    const gallery = link.closest(".attachment-grid");
    if (link.classList.contains("gallery-more-trigger") && gallery && !gallery.classList.contains("expanded")) {
      return;
    }

    event.preventDefault();
    const anchors = gallery
      ? Array.from(gallery.querySelectorAll("a.attachment-image"))
      : [link];
    const galleryItems = anchors.map(anchor => ({
      src: anchor.getAttribute("href") || anchor.querySelector("img")?.getAttribute("src") || "",
      name: anchor.getAttribute("aria-label") || anchor.querySelector("img")?.getAttribute("alt") || "",
      downloadUrl: anchor.dataset.download || anchor.getAttribute("href") || ""
    }));
    const index = Math.max(0, anchors.indexOf(link));
    openLightbox(galleryItems, index);
  });

  document.addEventListener("keydown", event => {
    if (!overlay || overlay.hidden) return;
    if (event.key === "Escape") {
      event.preventDefault();
      closeLightbox();
    } else if (event.key === "ArrowLeft") {
      event.preventDefault();
      step(-1);
    } else if (event.key === "ArrowRight") {
      event.preventDefault();
      step(1);
    }
  });
})();

/* 论坛首页帖子分类筛选 */
(() => {
  const filterBar = document.querySelector("[data-forum-filter-bar]");
  const feed = document.querySelector("[data-forum-feed]");
  if (!filterBar || !feed) return;

  const buttons = Array.from(filterBar.querySelectorAll("[data-forum-filter]"));
  const cards = Array.from(feed.querySelectorAll("[data-post-card]"));
  const emptyBox = feed.querySelector("[data-forum-filter-empty]");
  const resetButton = feed.querySelector("[data-forum-filter-reset]");
  const allowedFilters = new Set(["all", "code", "media", "poll"]);

  const matchesFilter = (card, filter) => {
    if (filter === "code") return card.dataset.hasCode === "true";
    if (filter === "media") return card.dataset.hasMedia === "true";
    if (filter === "poll") return card.dataset.hasPoll === "true";
    return true;
  };

  const applyFilter = (requested, syncUrl = true) => {
    const filter = allowedFilters.has(requested) ? requested : "all";
    buttons.forEach(btn => {
      const active = btn.dataset.forumFilter === filter;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-selected", active ? "true" : "false");
    });

    let visibleCount = 0;
    cards.forEach(card => {
      const visible = matchesFilter(card, filter);
      card.hidden = !visible;
      if (visible) visibleCount++;
    });

    if (emptyBox) {
      emptyBox.hidden = visibleCount > 0;
    }

    if (syncUrl && window.history?.replaceState) {
      const url = new URL(window.location.href);
      if (filter === "all") {
        url.searchParams.delete("filter");
      } else {
        url.searchParams.set("filter", filter);
      }
      window.history.replaceState(null, "", url.pathname + url.search + url.hash);
    }
  };

  buttons.forEach(btn => {
    btn.addEventListener("click", () => {
      applyFilter(btn.dataset.forumFilter || "all", true);
    });
  });

  resetButton?.addEventListener("click", () => {
    applyFilter("all", true);
  });

  const initialFilter = new URLSearchParams(window.location.search).get("filter") || "all";
  applyFilter(initialFilter, false);
})();

/* 在线表格首页搜索、筛选、网格/列表视图切换与新建弹窗 */
(() => {
  const collection = document.querySelector("[data-docs-collection]");
  const filterBar = document.querySelector("[data-doc-filter-bar]");
  const viewSwitch = document.querySelector("[data-doc-view-switch]");
  const advToggle = document.querySelector("[data-doc-adv-toggle]");
  const advPanel = document.querySelector("[data-doc-adv-panel]");
  const createModal = document.querySelector("[data-doc-create-modal]");
  const createTitleInput = createModal?.querySelector("[data-doc-create-title]");

  if (advToggle && advPanel) {
    advToggle.addEventListener("click", () => {
      const willOpen = advPanel.hidden;
      advPanel.hidden = !willOpen;
      advToggle.setAttribute("aria-expanded", String(willOpen));
      advToggle.classList.toggle("active", willOpen);
    });
  }

  if (createModal) {
    const openCreateModal = () => {
      createModal.hidden = false;
      document.body.classList.add("modal-open");
      setTimeout(() => createTitleInput?.focus(), 20);
    };

    const closeCreateModal = () => {
      createModal.hidden = true;
      document.body.classList.remove("modal-open");
    };

    document.querySelectorAll("[data-doc-create-open]").forEach(btn => {
      btn.addEventListener("click", openCreateModal);
    });

    createModal.addEventListener("click", event => {
      if (event.target.closest("[data-doc-create-close]")) {
        closeCreateModal();
      }
    });

    document.addEventListener("keydown", event => {
      if (event.key === "Escape" && !createModal.hidden) {
        event.preventDefault();
        closeCreateModal();
      }
    });
  }

  if (collection && viewSwitch) {
    const viewKey = "websystem.docsViewMode";
    const viewButtons = Array.from(viewSwitch.querySelectorAll("[data-doc-view]"));
    const applyView = mode => {
      const safe = mode === "list" ? "list" : "grid";
      collection.dataset.viewMode = safe;
      viewButtons.forEach(btn => {
        const active = btn.dataset.docView === safe;
        btn.classList.toggle("active", active);
        btn.setAttribute("aria-pressed", active ? "true" : "false");
      });
      try {
        localStorage.setItem(viewKey, safe);
      } catch {}
    };

    viewButtons.forEach(btn => {
      btn.addEventListener("click", () => applyView(btn.dataset.docView || "grid"));
    });

    try {
      const saved = localStorage.getItem(viewKey);
      if (saved === "list" || saved === "grid") {
        applyView(saved);
      }
    } catch {}
  }

  if (collection && filterBar) {
    const buttons = Array.from(filterBar.querySelectorAll("[data-doc-filter]"));
    const cards = Array.from(collection.querySelectorAll("[data-doc-card]"));
    const emptyBox = collection.querySelector("[data-doc-filter-empty]");
    const resetBtn = collection.querySelector("[data-doc-filter-reset]");

    const matches = (card, mode) => {
      if (mode === "mine") return card.dataset.mine === "true";
      if (mode === "edit") return card.dataset.canEdit === "true";
      if (mode === "readonly") return card.dataset.canEdit !== "true";
      return true;
    };

    const applyFilter = mode => {
      buttons.forEach(btn => {
        const active = btn.dataset.docFilter === mode;
        btn.classList.toggle("active", active);
        btn.setAttribute("aria-selected", active ? "true" : "false");
      });

      let visible = 0;
      cards.forEach(card => {
        const ok = matches(card, mode);
        card.hidden = !ok;
        if (ok) visible++;
      });

      if (emptyBox) {
        emptyBox.hidden = visible > 0;
      }
    };

    buttons.forEach(btn => {
      btn.addEventListener("click", () => applyFilter(btn.dataset.docFilter || "all"));
    });
    resetBtn?.addEventListener("click", () => applyFilter("all"));
  }
})();

/* 消息通知中心分类筛选 */
(() => {
  const filterBar = document.querySelector("[data-notif-filter-bar]");
  if (!filterBar) return;

  const buttons = Array.from(filterBar.querySelectorAll("[data-notif-filter]"));
  const rows = Array.from(document.querySelectorAll("[data-notif-row]"));
  const emptyBox = document.querySelector("[data-notif-filter-empty]");

  const applyFilter = mode => {
    buttons.forEach(btn => {
      const active = btn.dataset.notifFilter === mode;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-pressed", active ? "true" : "false");
    });

    let visible = 0;
    rows.forEach(row => {
      const cat = row.dataset.notifCat || "forum";
      const unread = row.dataset.notifUnread === "true";
      const ok = mode === "all"
        || (mode === "unread" && unread)
        || (mode !== "unread" && cat === mode);
      row.hidden = !ok;
      if (ok) visible++;
    });

    if (emptyBox) {
      emptyBox.hidden = visible > 0;
    }
  };

  buttons.forEach(btn => {
    btn.addEventListener("click", () => applyFilter(btn.dataset.notifFilter || "all"));
  });
})();

/* 权限管理后台：公告发布折叠面板与手风琴编辑列表 */
(() => {
  const composerPanel = document.querySelector("[data-ann-composer-panel]");
  const composerToggle = composerPanel?.querySelector("[data-ann-composer-toggle]");
  const composerBody = composerPanel?.querySelector("[data-ann-composer-body]");

  if (composerToggle && composerBody) {
    composerToggle.addEventListener("click", () => {
      const willOpen = composerBody.hidden;
      composerBody.hidden = !willOpen;
      composerToggle.setAttribute("aria-expanded", willOpen ? "true" : "false");
      composerToggle.textContent = willOpen ? "收起发布框 ▴" : "+ 展开新增公告 ▾";
    });
  }

  const listSearch = document.querySelector("[data-ann-list-search]");
  const items = Array.from(document.querySelectorAll("[data-ann-item]"));
  const listEmpty = document.querySelector("[data-ann-list-empty]");

  const setItemEditing = (item, open) => {
    const drawer = item.querySelector("[data-ann-editor-drawer]");
    const toggle = item.querySelector("[data-ann-edit-toggle]");
    if (!drawer || !toggle) return;
    drawer.hidden = !open;
    item.classList.toggle("is-editing", open);
    toggle.setAttribute("aria-expanded", open ? "true" : "false");
    toggle.textContent = open ? "收起 ▴" : "编辑 ▾";
  };

  items.forEach(item => {
    const toggle = item.querySelector("[data-ann-edit-toggle]");
    const closeBtn = item.querySelector("[data-ann-edit-close]");

    toggle?.addEventListener("click", () => {
      const drawer = item.querySelector("[data-ann-editor-drawer]");
      const willOpen = Boolean(drawer?.hidden);
      if (willOpen) {
        items.forEach(other => {
          if (other !== item) setItemEditing(other, false);
        });
      }
      setItemEditing(item, willOpen);
    });

    closeBtn?.addEventListener("click", () => {
      setItemEditing(item, false);
    });
  });

  if (listSearch && items.length > 0) {
    const filterAnnouncements = () => {
      const query = listSearch.value.trim().toLowerCase();
      let visible = 0;
      items.forEach(item => {
        const text = (item.dataset.annSearch || item.textContent || "").toLowerCase();
        const ok = query.length === 0 || text.includes(query);
        item.hidden = !ok;
        if (ok) visible++;
      });
      if (listEmpty) {
        listEmpty.hidden = visible > 0;
      }
    };
    listSearch.addEventListener("input", filterAnnouncements);
  }

  const hash = window.location.hash;
  if (hash && /^#announcement-\d+$/.test(hash)) {
    const target = document.querySelector(hash);
    if (target && target.hasAttribute("data-ann-item")) {
      setItemEditing(target, true);
      requestAnimationFrame(() => {
        target.scrollIntoView({ behavior: "smooth", block: "nearest" });
      });
    }
  }
})();

/* 登录页账号登录/修改密码切换与密码强度校验 */
(() => {
  const tabs = Array.from(document.querySelectorAll("[data-login-tab]"));
  const panes = Array.from(document.querySelectorAll("[data-login-pane]"));
  if (tabs.length === 0 || panes.length === 0) return;

  const activateTab = target => {
    tabs.forEach(tab => {
      const active = tab.dataset.loginTab === target;
      tab.classList.toggle("is-active", active);
      tab.setAttribute("aria-selected", active ? "true" : "false");
    });

    panes.forEach(pane => {
      pane.hidden = pane.dataset.loginPane !== target;
    });
  };

  tabs.forEach(tab => {
    tab.addEventListener("click", () => {
      if (tab.dataset.loginTab) {
        activateTab(tab.dataset.loginTab);
      }
    });
  });

  document.querySelectorAll("[data-login-tab-switch]").forEach(btn => {
    btn.addEventListener("click", () => {
      const target = btn.getAttribute("data-login-tab-switch");
      if (target) activateTab(target);
    });
  });

  const pwdForm = document.querySelector("[data-login-password-form]");
  if (!pwdForm) return;

  const newInput = pwdForm.querySelector("[data-password-new]");
  const confirmInput = pwdForm.querySelector("[data-password-confirm]");
  const lenRule = pwdForm.querySelector("[data-pwd-rule-len]");
  const matchRule = pwdForm.querySelector("[data-pwd-rule-match]");

  const syncRules = () => {
    const newVal = newInput?.value || "";
    const confirmVal = confirmInput?.value || "";

    if (lenRule) {
      lenRule.classList.remove("is-ok", "is-warn");
      if (newVal.length === 0) {
        lenRule.textContent = "○ 至少 6 位";
      } else if (newVal.length >= 6) {
        lenRule.classList.add("is-ok");
        lenRule.textContent = "✓ 至少 6 位";
      } else {
        lenRule.classList.add("is-warn");
        lenRule.textContent = `○ 至少 6 位（当前 ${newVal.length} 位）`;
      }
    }

    if (matchRule) {
      matchRule.classList.remove("is-ok", "is-error");
      if (newVal.length === 0 || confirmVal.length === 0) {
        matchRule.textContent = "○ 两次一致";
      } else if (newVal === confirmVal) {
        matchRule.classList.add("is-ok");
        matchRule.textContent = "✓ 两次一致";
      } else {
        matchRule.classList.add("is-error");
        matchRule.textContent = "✕ 不一致";
      }
    }
  };

  newInput?.addEventListener("input", syncRules);
  confirmInput?.addEventListener("input", syncRules);
  syncRules();
})();

/* ==========================================================================
   全局同页刷新及表单操作后的滚动位置保持
   ========================================================================== */
(() => {
  if (document.body.classList.contains("login-body") || document.body.classList.contains("table-body")) {
    return;
  }

  const SCROLL_KEY = "websystem.scrollKeep";

  const saveScroll = targetPath => {
    try {
      const path = targetPath || window.location.pathname;
      sessionStorage.setItem(SCROLL_KEY, JSON.stringify({
        path,
        y: window.scrollY || window.pageYOffset || 0,
        ts: Date.now()
      }));
    } catch {}
  };

  window.__wsSaveScroll = saveScroll;

  try {
    const raw = sessionStorage.getItem(SCROLL_KEY);
    if (raw) {
      sessionStorage.removeItem(SCROLL_KEY);
      const data = JSON.parse(raw);
      if (
        data
        && data.path === window.location.pathname
        && !window.location.hash
        && Number.isFinite(data.y)
        && data.y > 0
        && (Date.now() - Number(data.ts || 0)) < 15000
      ) {
        let userScrolled = false;
        const cancelRestore = () => { userScrolled = true; };
        window.addEventListener("wheel", cancelRestore, { once: true, passive: true });
        window.addEventListener("touchstart", cancelRestore, { once: true, passive: true });

        const applyScroll = () => {
          if (userScrolled) return;
          window.scrollTo({ top: data.y, behavior: "auto" });
        };

        applyScroll();
        requestAnimationFrame(() => {
          applyScroll();
          requestAnimationFrame(applyScroll);
        });
        window.addEventListener("load", () => {
          setTimeout(applyScroll, 30);
        }, { once: true });
      }
    }
  } catch {}

  if ("scrollRestoration" in history) {
    history.scrollRestoration = "auto";
  }

  document.addEventListener("submit", event => {
    if (event.defaultPrevented) return;
    const form = event.target;
    if (!(form instanceof HTMLFormElement)) return;
    const actionUrl = new URL(form.getAttribute("action") || window.location.href, window.location.href);
    if (actionUrl.pathname === window.location.pathname && !actionUrl.hash) {
      saveScroll(actionUrl.pathname);
    }
  });

  document.addEventListener("click", event => {
    const link = event.target instanceof Element ? event.target.closest("a[href]") : null;
    if (!link) return;
    if (link.hasAttribute("download") || link.target === "_blank") return;
    if (link.closest(".x-sidebar, .perm-tabs")) return;

    let dest;
    try {
      dest = new URL(link.getAttribute("href"), window.location.href);
    } catch {
      return;
    }

    if (dest.origin === window.location.origin && dest.pathname === window.location.pathname && !dest.hash) {
      saveScroll(dest.pathname);
    }
  });
})();

/* ==========================================================================
   全站统一自定义下拉选择框组件（.ui-select）与自动提交支持
   ========================================================================== */
(() => {
  if (document.body.classList.contains("table-body")) return;

  const chevronSvg = `<svg class="ui-select-chevron" viewBox="0 0 20 20" aria-hidden="true"><path d="m6 8 4 4 4-4" /></svg>`;
  const checkSvg = `<svg class="ui-select-check" viewBox="0 0 24 24" aria-hidden="true"><path d="M5 13l4 4L19 7" /></svg>`;

  const instances = [];

  const closeAll = except => {
    instances.forEach(item => {
      if (item.wrapper !== except && item.wrapper.classList.contains("is-open")) {
        item.wrapper.classList.remove("is-open");
        item.menu.hidden = true;
        item.trigger.setAttribute("aria-expanded", "false");
      }
    });
  };

  const enhanceSelect = select => {
    if (select.dataset.uiSelectInit === "true") return;
    if (select.classList.contains("visually-hidden") || select.hasAttribute("data-native-select")) return;
    if (select.closest("#luckysheet, .luckysheet-grid-container")) return;
    select.dataset.uiSelectInit = "true";

    const wrapper = document.createElement("div");
    wrapper.className = "ui-select";

    const trigger = document.createElement("button");
    trigger.type = "button";
    trigger.className = "ui-select-trigger";
    trigger.setAttribute("aria-haspopup", "listbox");
    trigger.setAttribute("aria-expanded", "false");
    const labelText = select.getAttribute("aria-label") || select.closest("label")?.firstChild?.textContent?.trim() || "选择";
    trigger.setAttribute("aria-label", labelText);

    const valueSpan = document.createElement("span");
    valueSpan.className = "ui-select-value";
    trigger.appendChild(valueSpan);
    trigger.insertAdjacentHTML("beforeend", chevronSvg);

    const menu = document.createElement("div");
    menu.className = "ui-select-menu";
    menu.setAttribute("role", "listbox");
    menu.hidden = true;

    const associatedLabels = new Set();
    if (select.labels) {
      Array.from(select.labels).forEach(lbl => associatedLabels.add(lbl));
    }
    const parentLabel = select.closest("label");
    if (parentLabel) associatedLabels.add(parentLabel);

    select.parentNode.insertBefore(wrapper, select);
    wrapper.appendChild(trigger);
    wrapper.appendChild(menu);
    wrapper.appendChild(select);
    select.classList.add("ui-select-native");
    select.setAttribute("aria-hidden", "true");
    select.tabIndex = -1;

    const syncLabel = () => {
      const selected = select.selectedOptions?.[0] || select.options[select.selectedIndex];
      valueSpan.textContent = selected ? selected.textContent.trim() : "请选择";
      trigger.disabled = select.disabled;
    };

    const buildMenu = () => {
      menu.innerHTML = "";
      const options = Array.from(select.options);
      options.forEach(opt => {
        if (opt.hidden || opt.disabled) return;
        const isSel = opt.value === select.value && opt.selected;
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = `ui-select-option${isSel ? " is-selected" : ""}`;
        btn.setAttribute("role", "option");
        btn.setAttribute("aria-selected", isSel ? "true" : "false");

        const txt = document.createElement("span");
        txt.className = "ui-select-option-label";
        txt.textContent = opt.textContent.trim();
        btn.appendChild(txt);
        if (isSel) {
          btn.insertAdjacentHTML("beforeend", checkSvg);
        }

        btn.addEventListener("click", event => {
          event.preventDefault();
          event.stopPropagation();
          const changed = select.value !== opt.value;
          select.value = opt.value;
          syncLabel();
          closeAll();
          trigger.focus();
          if (changed) {
            select.dispatchEvent(new Event("change", { bubbles: true }));
          }
        });

        menu.appendChild(btn);
      });
    };

    const openMenu = () => {
      if (select.disabled) return;
      closeAll(wrapper);
      buildMenu();
      if (menu.children.length === 0) return;

      menu.classList.remove("is-up");
      menu.hidden = false;
      wrapper.classList.add("is-open");
      trigger.setAttribute("aria-expanded", "true");

      const rect = trigger.getBoundingClientRect();
      const spaceBelow = window.innerHeight - rect.bottom;
      if (spaceBelow < 220 && rect.top > spaceBelow) {
        menu.classList.add("is-up");
      }
    };

    trigger.addEventListener("click", event => {
      event.preventDefault();
      event.stopPropagation();
      if (wrapper.classList.contains("is-open")) {
        closeAll();
      } else {
        openMenu();
      }
    });

    associatedLabels.forEach(lbl => {
      lbl.addEventListener("click", event => {
        if (event.target instanceof Element && event.target.closest(".ui-select, input, textarea, a, button")) {
          return;
        }
        event.preventDefault();
        event.stopPropagation();
        if (select.disabled) return;
        trigger.focus();
        if (wrapper.classList.contains("is-open")) {
          closeAll();
        } else {
          openMenu();
        }
      });
    });

    select.addEventListener("change", syncLabel);
    select.addEventListener("ui-select:sync", syncLabel);
    syncLabel();

    instances.push({ wrapper, trigger, menu, select });
  };

  document.querySelectorAll("select").forEach(enhanceSelect);

  document.querySelectorAll("select[data-auto-submit]").forEach(select => {
    select.addEventListener("change", () => {
      const form = select.form;
      if (!form) return;
      if (typeof window.__wsSaveScroll === "function") {
        window.__wsSaveScroll();
      }
      if (typeof form.requestSubmit === "function") {
        form.requestSubmit();
      } else {
        form.submit();
      }
    });
  });

  document.addEventListener("click", event => {
    if (!(event.target instanceof Element) || !event.target.closest(".ui-select")) {
      closeAll();
    }
  });

  document.addEventListener("keydown", event => {
    if (event.key === "Escape") {
      closeAll();
    }
  });
})();

/* 全站聊天未读角标实时同步（非聊天页面挂载轻量 SignalR 监听） */
(() => {
  const navLink = document.querySelector("[data-chat-nav-link]");
  const navBadge = document.querySelector("[data-chat-nav-badge]");
  const navLabelCount = document.querySelector("[data-chat-nav-label-count]");

  const updateChatBadge = count => {
    const safeCount = Math.max(0, Number(count) || 0);
    const label = safeCount > 99 ? "99+" : String(safeCount);
    if (navBadge) {
      navBadge.textContent = label;
      navBadge.hidden = safeCount <= 0;
    }
    if (navLabelCount) {
      navLabelCount.textContent = label;
      navLabelCount.hidden = safeCount <= 0;
    }
  };

  window.__wsUpdateChatUnread = updateChatBadge;

  if (!navLink || document.body.classList.contains("chat-body") || !window.signalR) {
    return;
  }

  const refreshUnreadFromApi = async () => {
    try {
      const resp = await fetch("/api/chat/unread-count", { credentials: "same-origin" });
      if (!resp.ok) return;
      const data = await resp.json();
      updateChatBadge(data?.count ?? 0);
    } catch {}
  };

  const connection = new window.signalR.HubConnectionBuilder()
    .withUrl("/hubs/chat")
    .withAutomaticReconnect()
    .build();

  connection.on("ReceiveUnreadTotal", count => {
    updateChatBadge(count);
  });

  connection.on("ReceiveMessage", () => {
    refreshUnreadFromApi();
  });

  /* 跨页面被 @ 轻量浮窗提醒（点击直达对应会话并滚动高亮该消息行） */
  let mentionToastEl = null;
  let mentionToastTimer = null;

  const showCrossPageMentionToast = alert => {
    if (!alert || !alert.conversationId || !alert.messageId) return;
    if (!mentionToastEl) {
      mentionToastEl = document.createElement("div");
      mentionToastEl.className = "ws-chat-mention-toast";
      document.body.append(mentionToastEl);
    }

    const escHtml = val => String(val ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");

    const tagText = alert.isMentionAll ? "@ 群聊 @所有人 提醒" : "@ 有人在聊天中提到了你";
    const titleText = alert.conversationType === "group"
      ? `${alert.senderName || "成员"} · ${alert.conversationTitle || "群聊"}`
      : `${alert.senderName || "成员"} 引用/提到了你`;

    mentionToastEl.innerHTML = `
      <div class="ws-chat-mention-toast-top">
        <span class="ws-chat-mention-toast-tag">${escHtml(tagText)}</span>
        <button type="button" class="ws-chat-mention-toast-close" data-ws-mention-close aria-label="关闭提醒">×</button>
      </div>
      <div class="ws-chat-mention-toast-title">${escHtml(titleText)}</div>
      <div class="ws-chat-mention-toast-body">${escHtml(alert.previewText || "")}</div>
      <div class="ws-chat-mention-toast-cta">点击直达该消息行 →</div>`;
    mentionToastEl.hidden = false;

    mentionToastEl.onclick = event => {
      if (event.target.closest?.("[data-ws-mention-close]")) {
        event.stopPropagation();
        mentionToastEl.hidden = true;
        return;
      }
      window.location.href = `/Chat?conversationId=${encodeURIComponent(alert.conversationId)}&messageId=${encodeURIComponent(alert.messageId)}`;
    };

    clearTimeout(mentionToastTimer);
    mentionToastTimer = setTimeout(() => {
      if (mentionToastEl) mentionToastEl.hidden = true;
    }, 9000);
  };

  connection.on("ReceiveMention", alert => {
    refreshUnreadFromApi();
    showCrossPageMentionToast(alert);
  });

  connection.onreconnected(() => {
    refreshUnreadFromApi();
  });

  connection.start().catch(() => {});
})();

/* 全站表格参与编辑人员浮层：智能测算视口上下空间自动向下/向上弹出，彻底避免顶部或边缘裁切 */
(() => {
  const wraps = [...document.querySelectorAll(".doc-avatar-stack-wrap")];
  if (wraps.length === 0) return;

  document.documentElement.classList.add("ws-smart-editors-pop");

  const portal = document.createElement("div");
  portal.className = "doc-editors-popover is-portal";
  portal.setAttribute("role", "tooltip");
  portal.hidden = true;
  document.body.append(portal);

  let activeWrap = null;
  let hideTimer = null;

  const positionPortal = wrap => {
    if (!wrap || portal.hidden) return;
    const rect = wrap.getBoundingClientRect();
    const listEl = portal.querySelector(".doc-editors-popover-list");
    if (listEl) listEl.style.maxHeight = "";

    const pad = 12;
    const gap = 8;
    const spaceBelow = Math.max(0, window.innerHeight - rect.bottom - pad - gap);
    const spaceAbove = Math.max(0, rect.top - pad - gap);

    // 测量自然高度并智能选择向下或向上展开
    const headHeight = (portal.querySelector(".doc-editors-popover-head")?.offsetHeight || 28) + 28;
    const naturalHeight = portal.offsetHeight || 220;
    const openBelow = spaceBelow >= naturalHeight || spaceBelow >= spaceAbove;
    const availSpace = Math.max(110, openBelow ? spaceBelow : spaceAbove);

    if (listEl) {
      const listMax = Math.max(72, Math.min(232, availSpace - headHeight));
      listEl.style.maxHeight = `${Math.floor(listMax)}px`;
    }

    const finalRect = portal.getBoundingClientRect();
    const popW = finalRect.width || 268;
    const popH = finalRect.height || naturalHeight;

    let top = openBelow ? (rect.bottom + gap) : (rect.top - popH - gap);
    if (top + popH > window.innerHeight - pad) top = window.innerHeight - popH - pad;
    if (top < pad) top = pad;

    let left = rect.left;
    if (left + popW > window.innerWidth - pad) left = window.innerWidth - popW - pad;
    if (left < pad) left = pad;

    portal.classList.toggle("is-below", openBelow);
    portal.style.left = `${Math.round(left)}px`;
    portal.style.top = `${Math.round(top)}px`;
  };

  const openForWrap = wrap => {
    const source = wrap.querySelector(".doc-editors-popover");
    if (!source) return;
    clearTimeout(hideTimer);
    activeWrap = wrap;
    portal.innerHTML = source.innerHTML;
    portal.hidden = false;
    positionPortal(wrap);
    requestAnimationFrame(() => {
      if (activeWrap === wrap) portal.classList.add("is-open");
    });
  };

  const closePortal = () => {
    clearTimeout(hideTimer);
    portal.classList.remove("is-open");
    activeWrap = null;
    hideTimer = setTimeout(() => {
      if (!activeWrap) portal.hidden = true;
    }, 160);
  };

  const scheduleClose = () => {
    clearTimeout(hideTimer);
    hideTimer = setTimeout(closePortal, 170);
  };

  wraps.forEach(wrap => {
    wrap.addEventListener("mouseenter", () => openForWrap(wrap));
    wrap.addEventListener("mouseleave", scheduleClose);
    wrap.addEventListener("focusin", () => openForWrap(wrap));
    wrap.addEventListener("focusout", ev => {
      if (ev.relatedTarget && (wrap.contains(ev.relatedTarget) || portal.contains(ev.relatedTarget))) return;
      scheduleClose();
    });
    wrap.addEventListener("click", ev => {
      ev.stopPropagation();
      if (activeWrap === wrap && portal.classList.contains("is-open")) {
        closePortal();
      } else {
        openForWrap(wrap);
      }
    });
  });

  portal.addEventListener("mouseenter", () => clearTimeout(hideTimer));
  portal.addEventListener("mouseleave", scheduleClose);

  window.addEventListener("scroll", () => {
    if (activeWrap && !portal.hidden) positionPortal(activeWrap);
  }, true);
  window.addEventListener("resize", () => {
    if (activeWrap && !portal.hidden) positionPortal(activeWrap);
  });
  document.addEventListener("click", ev => {
    if (activeWrap && !portal.contains(ev.target) && !activeWrap.contains(ev.target)) {
      closePortal();
    }
  });
  document.addEventListener("keydown", ev => {
    if (ev.key === "Escape" && activeWrap) closePortal();
  });
})();
