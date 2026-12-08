/* ==========================================================================
   即时聊天工作台前端控制器（钉钉式双栏、发帖 CodeMirror 与托盘复用、@定位跳转、右键菜单与进阶群管理）
   ========================================================================== */
(() => {
  const root = document.querySelector("[data-chat-root]");
  const bootstrapEl = document.getElementById("chat-bootstrap-data");
  if (!root || !bootstrapEl) return;

  let initialData = {};
  try {
    initialData = JSON.parse(bootstrapEl.textContent || "{}");
  } catch {
    initialData = {};
  }

  const currentUser = initialData.currentUser || { id: 0, displayName: "", userName: "", avatarHue: 204, isAdmin: false };
  let conversations = Array.isArray(initialData.conversations) ? initialData.conversations : [];
  let contacts = Array.isArray(initialData.contacts) ? initialData.contacts : [];
  const codeLanguageChoices = Array.isArray(initialData.codeLanguages) ? initialData.codeLanguages : [];
  let activeConversationId = initialData.initialConversationId || null;
  const initialTargetMessageId = initialData.initialTargetMessageId || null;

  let activeFilter = "all";
  let messages = Array.isArray(initialData.initialMessages) ? initialData.initialMessages : [];
  let hasMoreHistory = messages.length >= 40;
  let loadingHistory = false;
  let replyTarget = null;
  let connection = null;
  let typingHideTimer = null;
  let lastTypingSentAt = 0;
  let globalSearchTimer = null;
  let inSearchTimer = null;
  let toastTimer = null;

  // 待发送托盘状态（多图 + 多文件 + CodeMirror 代码块）
  const MAX_DRAFT_IMAGES = 9;
  const MAX_DRAFT_FILES = 10;
  let draftImages = []; // [{ file, previewUrl, name }]
  let draftFiles = [];  // [{ file, name, size }]
  let draftCode = null; // { content, language, label }
  let isSending = false;

  // 撤回后重新编辑缓存（仅当前页面本人可见）与代码折叠展开状态
  const recalledTextCache = new Map();
  const expandedCodeMsgIds = new Set();

  // 群成员缓存与 @ 选择器状态
  const groupMembersCache = new Map();
  const pendingMentionIds = new Set();
  let pendingMentionAll = false;
  let mentionPickerOpen = false;
  let mentionFilter = "";
  let mentionActiveIdx = 0;
  let mentionTriggerPos = -1;

  // 群管理抽屉与双栏弹窗状态
  let drawerView = "main"; // "main" | "allMembers"
  let drawerEditingTitle = false;
  let drawerMembers = [];
  const selectedNewGroupIds = new Set();
  let mpMode = "add"; // "add" | "remove"
  let mpTargetConvId = null;
  const mpSelectedIds = new Set();
  let transferTargetConvId = null;
  let transferSelectedUid = null;
  let confirmOkHandler = null;
  let confirmAltHandler = null;

  /* DOM 节点引用 */
  const workspace = root.querySelector("[data-chat-workspace]");
  const sidebarResizerEl = root.querySelector("[data-chat-sidebar-resizer]");
  const connBannerEl = root.querySelector("[data-chat-conn-banner]");
  const connTextEl = root.querySelector("[data-chat-conn-text]");
  const convListEl = root.querySelector("[data-chat-conv-list]");
  const emptyStage = root.querySelector("[data-chat-empty]");
  const threadShell = root.querySelector("[data-chat-thread]");
  const headAvatarEl = root.querySelector("[data-chat-head-avatar]");
  const headDotEl = root.querySelector("[data-chat-head-dot]");
  const headTitleEl = root.querySelector("[data-chat-head-title]");
  const headMuteEl = root.querySelector("[data-chat-head-mute]");
  const headSubEl = root.querySelector("[data-chat-head-sub]");
  const inSearchToggleBtn = root.querySelector("[data-chat-insearch-toggle]");
  const infoToggleBtn = root.querySelector("[data-chat-info-toggle]");
  const inSearchBar = root.querySelector("[data-chat-insearch-bar]");
  const inSearchInput = root.querySelector("[data-chat-insearch-input]");
  const inSearchResultsEl = root.querySelector("[data-chat-insearch-results]");
  const mentionPillBtn = root.querySelector("[data-chat-mention-pill]");
  const mentionPillTextEl = root.querySelector("[data-chat-mention-pill-text]");
  const msgScrollEl = root.querySelector("[data-chat-messages]");
  const msgListEl = root.querySelector("[data-chat-message-list]");
  const historyLoaderEl = root.querySelector("[data-chat-history-loader]");
  const loadMoreBtn = root.querySelector("[data-chat-load-more]");

  const composerEl = root.querySelector("[data-chat-composer]");
  const resizerEl = root.querySelector("[data-chat-resizer]");
  const inputBox = root.querySelector("[data-chat-input]");
  const sendBtn = root.querySelector("[data-chat-send]");
  const statusEl = root.querySelector("[data-chat-status]");
  const progressEl = root.querySelector("[data-chat-progress]");
  const replyBanner = root.querySelector("[data-chat-reply-banner]");
  const replySenderEl = root.querySelector("[data-chat-reply-sender]");
  const replyPreviewEl = root.querySelector("[data-chat-reply-preview]");
  const draftTrayEl = root.querySelector("[data-chat-draft-tray]");
  const emojiToggleBtn = root.querySelector("[data-chat-emoji-toggle]");
  const emojiPanel = root.querySelector("[data-chat-emoji-panel]");
  const emojiSearchInput = root.querySelector("[data-chat-emoji-search]");
  const emojiRecentEl = root.querySelector("[data-chat-emoji-recent]");
  const emojiGrid = root.querySelector("[data-chat-emoji-grid]");
  const emojiEmptyEl = root.querySelector("[data-chat-emoji-empty]");
  const mentionToggleBtn = root.querySelector("[data-chat-mention-toggle]");
  const mentionPopEl = root.querySelector("[data-chat-mention-pop]");
  const imageInput = root.querySelector("[data-chat-image-input]");
  const fileInput = root.querySelector("[data-chat-file-input]");

  // 复用 _ComposerCodeEditor 节点
  const codeInsertBtn = root.querySelector("[data-code-insert]");
  const codeWrapEl = root.querySelector("[data-chat-code-wrap]");
  const codeEditorPanel = codeWrapEl?.querySelector("[data-code-editor]");
  const codeEditorHeading = codeEditorPanel?.querySelector("[data-code-editor-heading]");
  const codeEditorLines = codeEditorPanel?.querySelector("[data-code-editor-lines]");
  const codeEditorCancel = codeEditorPanel?.querySelector("[data-code-editor-cancel]");
  const codeEditorSave = codeEditorPanel?.querySelector("[data-code-editor-save]");
  const codeEditorHost = codeEditorPanel?.querySelector("[data-code-editor-host]");
  const languagePicker = codeEditorPanel?.querySelector("[data-language-picker]");
  const languageTrigger = languagePicker?.querySelector("[data-language-trigger]");
  const languageDot = languagePicker?.querySelector("[data-language-dot]");
  const languageLabelSpan = languagePicker?.querySelector("[data-language-label]");
  const languageMenu = languagePicker?.querySelector("[data-language-menu]");
  const languageSearch = languagePicker?.querySelector("[data-language-search]");
  const languageQuick = languagePicker?.querySelector("[data-language-quick]");
  const languageRecentBox = languagePicker?.querySelector("[data-language-recent]");
  const languageGroups = languagePicker?.querySelectorAll("[data-language-group]") || [];
  const languageOptions = languagePicker?.querySelectorAll("[data-language-value]") || [];
  const languageCustomBtn = languagePicker?.querySelector("[data-language-custom]");
  const sourceLanguageInput = languagePicker?.querySelector("[data-source-language]");

  const globalSearchInput = root.querySelector("[data-chat-global-search]");
  const globalClearBtn = root.querySelector("[data-chat-global-clear]");
  const globalResultsEl = root.querySelector("[data-chat-global-results]");
  const plusBtn = root.querySelector("[data-chat-plus-btn]");
  const plusMenu = root.querySelector("[data-chat-plus-menu]");

  const drawerScrim = root.querySelector("[data-chat-drawer-scrim]");
  const infoDrawer = root.querySelector("[data-chat-info-drawer]");
  const drawerBackBtn = root.querySelector("[data-chat-drawer-back]");
  const drawerTitleEl = root.querySelector("[data-chat-drawer-title]");
  const drawerBody = root.querySelector("[data-chat-drawer-body]");
  const ctxMenuEl = root.querySelector("[data-chat-ctx-menu]");
  const readersPopEl = root.querySelector("[data-chat-readers-pop]");
  const userCardPopEl = root.querySelector("[data-chat-user-card]");
  const toastEl = root.querySelector("[data-chat-toast]");

  // 消息已读/未读成员小弹窗状态
  let readersPopMsgId = null;
  let readersPopAnchorBtn = null;
  let readersPopTab = "read"; // "read" | "unread"
  let readersPopData = null;
  let readersPopReqSeq = 0;

  // 成员头像名片浮窗状态（支持 Hover 延迟弹出 + Click 锁定）
  let userCardUid = null;
  let userCardAnchorEl = null;
  let userCardPinned = false;
  let userCardHoverTimer = null;
  let userCardHideTimer = null;
  let userCardReqSeq = 0;
  let userCardData = null;

  const newModal = root.querySelector("[data-chat-new-modal]");
  const newModalCard = root.querySelector("[data-chat-new-card]");
  const contactSearchInput = root.querySelector("[data-chat-contact-search]");
  const contactListEl = root.querySelector("[data-chat-contact-list]");
  const groupTitleInput = root.querySelector("[data-chat-group-title]");
  const groupSearchInput = root.querySelector("[data-chat-group-search]");
  const groupMembersEl = root.querySelector("[data-chat-group-members]");
  const groupPickedTitleEl = root.querySelector("[data-chat-group-picked-title]");
  const groupClearBtn = root.querySelector("[data-chat-group-clear]");
  const groupPickedEl = root.querySelector("[data-chat-group-picked]");
  const groupCountEl = root.querySelector("[data-chat-group-count]");

  const mpModal = root.querySelector("[data-chat-member-picker]");
  const mpTitleEl = root.querySelector("[data-chat-mp-title]");
  const mpSubEl = root.querySelector("[data-chat-mp-sub]");
  const mpSearchInput = root.querySelector("[data-chat-mp-search]");
  const mpLeftEl = root.querySelector("[data-chat-mp-left]");
  const mpCountEl = root.querySelector("[data-chat-mp-count]");
  const mpClearBtn = root.querySelector("[data-chat-mp-clear]");
  const mpRightEl = root.querySelector("[data-chat-mp-right]");
  const mpSubmitBtn = root.querySelector("[data-chat-mp-submit]");

  const transferModal = root.querySelector("[data-chat-transfer-modal]");
  const transferSearchInput = root.querySelector("[data-chat-transfer-search]");
  const transferListEl = root.querySelector("[data-chat-transfer-list]");
  const transferSubmitBtn = root.querySelector("[data-chat-transfer-submit]");

  const confirmModal = root.querySelector("[data-chat-confirm-modal]");
  const confirmTitleEl = root.querySelector("[data-chat-confirm-title]");
  const confirmDescEl = root.querySelector("[data-chat-confirm-desc]");
  const confirmAltBtn = root.querySelector("[data-chat-confirm-alt]");
  const confirmOkBtn = root.querySelector("[data-chat-confirm-ok]");

  // 多选操作栏、双栏转发弹窗与居中「聊天记录」阅读弹窗节点与状态
  const selectBarEl = root.querySelector("[data-chat-select-bar]");
  const selectCountEl = root.querySelector("[data-chat-select-count]");
  const selectClearBtn = root.querySelector("[data-chat-select-clear]");
  const actMergeBtn = root.querySelector("[data-chat-act-merge]");
  const actSeparateBtn = root.querySelector("[data-chat-act-separate]");
  const actBatchDeleteBtn = root.querySelector("[data-chat-act-delete]");
  const selectCancelBtn = root.querySelector("[data-chat-select-cancel]");

  const fwdModal = root.querySelector("[data-chat-forward-modal]");
  const fwdTitleEl = root.querySelector("[data-chat-fwd-title]");
  const fwdSearchInput = root.querySelector("[data-chat-fwd-search]");
  const fwdLeftEl = root.querySelector("[data-chat-fwd-left]");
  const fwdCountEl = root.querySelector("[data-chat-fwd-count]");
  const fwdClearBtn = root.querySelector("[data-chat-fwd-clear]");
  const fwdRightEl = root.querySelector("[data-chat-fwd-right]");
  const fwdSummaryEl = root.querySelector("[data-chat-fwd-summary]");
  const fwdCommentInput = root.querySelector("[data-chat-fwd-comment]");
  const fwdSubmitBtn = root.querySelector("[data-chat-fwd-submit]");

  const bundleModal = root.querySelector("[data-chat-bundle-modal]");
  const bundleBackBtn = root.querySelector("[data-chat-bundle-back]");
  const bundleTitleEl = root.querySelector("[data-chat-bundle-title]");
  const bundleSubEl = root.querySelector("[data-chat-bundle-sub]");
  const bundleBodyEl = root.querySelector("[data-chat-bundle-body]");

  const MAX_SELECT_MESSAGES = 50;
  const MAX_FORWARD_TARGETS = 9;
  let selectionMode = false;
  const selectedMessageIds = new Set();
  let fwdMode = "merged"; // "merged" | "separate"
  let fwdMessageIds = [];
  const fwdPickedTargets = new Map(); // key ("conv:12" | "user:5") -> { key, kind, id, title, initial, avatarHue, convType }
  let isForwardSubmitting = false;

  const bundleDetailCache = new Map();
  const expandedBundleCodeIds = new Set();
  let bundleNavStack = []; // [bundleId, ...]
  let bundleReqSeq = 0;

  /* ---------------- 基础工具函数 ---------------- */
  const escapeHtml = value => String(value ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");

  const avatarStyle = hue => `--avatar-bg:hsl(${Number(hue) || 204}, 68%, 42%);--avatar-fg:#fff;`;

  const formatBytes = bytes => {
    if (!Number.isFinite(bytes) || bytes < 1024) return `${bytes || 0} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1).replace(/\.0$/, "")} KB`;
    if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1).replace(/\.0$/, "")} MB`;
    return `${(bytes / (1024 * 1024 * 1024)).toFixed(2).replace(/\.00$/, "")} GB`;
  };

  const formatShortTime = iso => {
    if (!iso) return "";
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return "";
    const now = new Date();
    const sameDay = date.toDateString() === now.toDateString();
    const hh = String(date.getHours()).padStart(2, "0");
    const mm = String(date.getMinutes()).padStart(2, "0");
    if (sameDay) return `${hh}:${mm}`;
    return `${date.getMonth() + 1}-${date.getDate()} ${hh}:${mm}`;
  };

  const formatFullDateTime = iso => {
    if (!iso) return "";
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return "";
    const yyyy = date.getFullYear();
    const mo = String(date.getMonth() + 1).padStart(2, "0");
    const dd = String(date.getDate()).padStart(2, "0");
    const hh = String(date.getHours()).padStart(2, "0");
    const mm = String(date.getMinutes()).padStart(2, "0");
    return `${yyyy}-${mo}-${dd} ${hh}:${mm}`;
  };

  const fileBadgeMeta = fileName => {
    const ext = ((fileName || "").split(".").pop() || "FILE").toUpperCase();
    const label = ext.slice(0, 4) || "FILE";
    if (ext === "PDF") return { label: "PDF", cls: "is-pdf" };
    if (["XLS", "XLSX", "XLSM", "CSV"].includes(ext)) return { label, cls: "is-xls" };
    if (["DOC", "DOCX", "PPT", "PPTX"].includes(ext)) return { label, cls: "is-doc" };
    if (["ZIP", "RAR", "7Z"].includes(ext)) return { label, cls: "is-zip" };
    if (["CS", "PY", "JS", "TS", "SQL", "CPP", "C", "GO", "JAVA", "JSON", "YAML", "YML"].includes(ext)) return { label, cls: "is-code" };
    return { label, cls: "" };
  };

  const showToast = text => {
    if (!toastEl || !text) return;
    toastEl.textContent = text;
    toastEl.classList.toggle("is-empty-stage", !activeConversationId);
    toastEl.classList.remove("is-visible");
    void toastEl.offsetWidth;
    toastEl.classList.add("is-visible");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toastEl.classList.remove("is-visible"); }, 2300);
  };

  const setConnWarning = text => {
    if (!connBannerEl || !connTextEl) return;
    if (!text) {
      connBannerEl.hidden = true;
    } else {
      connTextEl.textContent = text;
      connBannerEl.hidden = false;
    }
  };

  const getActiveConversation = () => conversations.find(c => c.id === activeConversationId) || null;

  const syncGlobalUnreadBadge = async () => {
    try {
      const resp = await fetch("/api/chat/unread-count", { credentials: "same-origin" });
      if (resp.ok) {
        const data = await resp.json();
        window.__wsUpdateChatUnread?.(data?.count ?? 0);
        return;
      }
    } catch {}
    const fallback = conversations.reduce((sum, item) => {
      const badge = Math.max(item.unreadCount || 0, item.manualUnread ? 1 : 0);
      return sum + (item.isMuted ? (item.unreadMentionCount || 0) : badge);
    }, 0);
    window.__wsUpdateChatUnread?.(fallback);
  };

  const closeConfirm = () => {
    if (confirmModal) confirmModal.hidden = true;
    confirmOkHandler = null;
    confirmAltHandler = null;
  };

  const openConfirm = (title, desc, onOk, opts = {}) => {
    if (!confirmModal) {
      if (typeof onOk === "function") onOk();
      return;
    }
    if (confirmTitleEl) confirmTitleEl.textContent = title || "确认操作";
    if (confirmDescEl) confirmDescEl.textContent = desc || "";
    confirmOkHandler = typeof onOk === "function" ? onOk : null;
    confirmAltHandler = typeof opts.onAlt === "function" ? opts.onAlt : null;
    if (confirmAltBtn) {
      if (opts.altLabel && opts.onAlt) {
        confirmAltBtn.textContent = opts.altLabel;
        confirmAltBtn.hidden = false;
      } else {
        confirmAltBtn.hidden = true;
      }
    }
    if (confirmOkBtn) {
      confirmOkBtn.textContent = opts.okLabel || "确认";
    }
    confirmModal.hidden = false;
  };

  const isInfoDrawerOpen = () => Boolean(infoDrawer?.classList.contains("is-open"));

  const closeInfoDrawer = () => {
    if (!infoDrawer) return;
    infoDrawer.classList.remove("is-open");
    infoDrawer.setAttribute("aria-hidden", "true");
    drawerScrim?.classList.remove("is-open");
    infoToggleBtn?.classList.remove("active");
  };

  const closeReadersPopover = () => {
    if (readersPopEl) readersPopEl.hidden = true;
    readersPopAnchorBtn?.classList.remove("is-active");
    readersPopAnchorBtn = null;
    readersPopMsgId = null;
    readersPopData = null;
  };

  const closeUserCardPopover = () => {
    clearTimeout(userCardHoverTimer);
    clearTimeout(userCardHideTimer);
    if (userCardPopEl) userCardPopEl.hidden = true;
    userCardUid = null;
    userCardAnchorEl = null;
    userCardPinned = false;
    userCardData = null;
  };

  const closeAllPopovers = () => {
    if (ctxMenuEl) ctxMenuEl.hidden = true;
    closeReadersPopover();
    closeUserCardPopover();
    if (plusMenu) plusMenu.hidden = true;
    if (globalResultsEl) globalResultsEl.hidden = true;
    if (emojiPanel) emojiPanel.hidden = true;
    emojiToggleBtn?.classList.remove("active");
    if (languageMenu) languageMenu.hidden = true;
    languageTrigger?.setAttribute("aria-expanded", "false");
    if (mentionPopEl) mentionPopEl.hidden = true;
    mentionPickerOpen = false;
  };

  const applyFadeOverflowMask = el => {
    if (!el) return;
    el.classList.toggle("is-fade-overflow", el.scrollWidth > el.clientWidth + 1);
  };

  const syncOverflowFadeMasks = () => {
    if (convListEl) {
      convListEl.querySelectorAll(".chat-conv-name, .chat-conv-preview").forEach(applyFadeOverflowMask);
    }
    applyFadeOverflowMask(headTitleEl);
  };

  /* ---------------- 1. 复用发帖页 CodeMirror 代码块编辑器 ---------------- */
  const RECENT_LANG_KEY = "websystem.recentCodeLangs";
  const codeMirrorModeMap = {
    csharp: "text/x-csharp",
    c: "text/x-csrc",
    cpp: "text/x-c++src",
    java: "text/x-java",
    kotlin: "text/x-kotlin",
    objectivec: "text/x-objectivec",
    python: "python",
    go: "go",
    sql: "text/x-sql",
    javascript: "javascript",
    typescript: "text/typescript",
    json: { name: "javascript", json: true },
    html: "htmlmixed",
    xml: "xml",
    css: "css",
    scss: "text/x-scss",
    less: "text/x-less",
    shell: "shell"
  };

  const langLabelMap = new Map(codeLanguageChoices.map(c => [c.value.toLowerCase(), c.label]));
  const labelForLang = lang => {
    const key = (lang || "text").toLowerCase();
    if (key === "auto") return "自动识别";
    return langLabelMap.get(key) || lang || "代码";
  };

  let codeEditorInstance = null;
  let codeFallbackArea = null;
  let codeSendNowBtn = null;
  let detectedCodeLang = null;

  if (codeEditorSave) {
    codeEditorSave.textContent = "放入待发送区";
    const actionsWrap = codeEditorSave.parentElement;
    if (actionsWrap && !actionsWrap.querySelector("[data-chat-code-send-now]")) {
      codeSendNowBtn = document.createElement("button");
      codeSendNowBtn.type = "button";
      codeSendNowBtn.className = "code-editor-save";
      codeSendNowBtn.style.background = "#0f1419";
      codeSendNowBtn.dataset.chatCodeSendNow = "1";
      codeSendNowBtn.textContent = "立即发送";
      actionsWrap.append(codeSendNowBtn);
    }
  }

  const getEditorRawCode = () => {
    if (codeEditorInstance) return codeEditorInstance.getValue() || "";
    return codeFallbackArea?.value || "";
  };

  const setEditorRawCode = val => {
    if (codeEditorInstance) {
      codeEditorInstance.setValue(val || "");
      setTimeout(() => codeEditorInstance.refresh(), 10);
    } else if (codeFallbackArea) {
      codeFallbackArea.value = val || "";
    }
  };

  const readRecentLangs = () => {
    try {
      const parsed = JSON.parse(localStorage.getItem(RECENT_LANG_KEY) || "null");
      if (Array.isArray(parsed) && parsed.length > 0) return parsed.slice(0, 5);
    } catch {}
    return ["csharp", "sql", "python", "javascript"];
  };

  const rememberRecentLang = lang => {
    if (!lang || lang === "auto") return;
    const next = [lang, ...readRecentLangs().filter(x => x !== lang)].slice(0, 5);
    try { localStorage.setItem(RECENT_LANG_KEY, JSON.stringify(next)); } catch {}
  };

  const renderRecentLangChips = () => {
    if (!languageRecentBox) return;
    const cur = (sourceLanguageInput?.value || "auto").toLowerCase();
    languageRecentBox.innerHTML = ["auto", ...readRecentLangs()].map(val => {
      const selected = val === cur;
      return `<button type="button" class="code-language-chip" data-language-pick="${escapeHtml(val)}" aria-selected="${selected}">${escapeHtml(labelForLang(val))}</button>`;
    }).join("");
  };

  const updateCodeLineCount = () => {
    if (!codeEditorLines) return;
    const raw = getEditorRawCode().replace(/\r\n/g, "\n").replace(/\r/g, "\n").replace(/\n$/, "");
    const cnt = raw.trim().length > 0 ? raw.split("\n").length : 0;
    codeEditorLines.textContent = cnt > 12 ? `共 ${cnt} 行 · 发送后默认折叠` : `共 ${cnt} 行`;
  };

  const resolveEffectiveCodeLang = () => {
    const picked = (sourceLanguageInput?.value || "auto").trim().toLowerCase();
    if (picked !== "auto") return picked;
    if (detectedCodeLang) return detectedCodeLang;
    const raw = getEditorRawCode();
    if (raw.trim() && window.hljs?.highlightAuto) {
      const auto = window.hljs.highlightAuto(raw.slice(0, 2000)).language;
      if (auto) return auto.toLowerCase();
    }
    return "text";
  };

  const syncCodeLanguageUI = () => {
    const picked = (sourceLanguageInput?.value || "auto").trim().toLowerCase();
    const isAuto = picked === "auto";
    const effective = resolveEffectiveCodeLang();
    languageDot?.classList.toggle("is-auto", isAuto);
    if (languageLabelSpan) {
      languageLabelSpan.textContent = isAuto
        ? (detectedCodeLang ? `自动 · ${labelForLang(detectedCodeLang)}` : "自动识别")
        : labelForLang(picked);
    }
    languageOptions.forEach(opt => {
      opt.setAttribute("aria-selected", !isAuto && opt.dataset.languageValue === picked ? "true" : "false");
    });
    renderRecentLangChips();
    if (codeEditorInstance) {
      codeEditorInstance.setOption("mode", codeMirrorModeMap[effective] || null);
    }
  };

  const ensureCodeMirror = () => {
    if (!codeEditorHost) return;
    if (codeEditorInstance || codeFallbackArea) return;
    if (window.CodeMirror) {
      codeEditorInstance = window.CodeMirror(codeEditorHost, {
        value: "",
        mode: codeMirrorModeMap[resolveEffectiveCodeLang()] || null,
        lineNumbers: true,
        lineWrapping: false,
        indentUnit: 4,
        viewportMargin: 20
      });
      codeEditorInstance.on("change", () => {
        updateCodeLineCount();
        if ((sourceLanguageInput?.value || "auto") === "auto" && window.hljs?.highlightAuto) {
          const code = getEditorRawCode().trim();
          detectedCodeLang = code ? (window.hljs.highlightAuto(code.slice(0, 1500)).language || null) : null;
          syncCodeLanguageUI();
        }
      });
    } else {
      codeFallbackArea = document.createElement("textarea");
      codeFallbackArea.className = "chat-input-box";
      codeFallbackArea.style.padding = "10px 12px";
      codeFallbackArea.style.height = "160px";
      codeFallbackArea.style.fontFamily = "Consolas, monospace";
      codeFallbackArea.placeholder = "在此输入或粘贴代码片段…";
      codeFallbackArea.addEventListener("input", updateCodeLineCount);
      codeEditorHost.append(codeFallbackArea);
    }
  };

  const openCodeEditorPanel = (loadFromTray = false) => {
    if (!codeEditorPanel) return;
    closeAllPopovers();
    ensureCodeMirror();
    codeEditorPanel.hidden = false;
    codeInsertBtn?.setAttribute("aria-pressed", "true");
    if (codeEditorHeading) {
      codeEditorHeading.textContent = loadFromTray && draftCode ? "编辑待发送代码块" : "添加代码块";
    }
    if (loadFromTray && draftCode) {
      if (sourceLanguageInput) sourceLanguageInput.value = draftCode.language || "text";
      setEditorRawCode(draftCode.content || "");
    } else if (!draftCode) {
      setEditorRawCode("");
    }
    syncCodeLanguageUI();
    updateCodeLineCount();
    setTimeout(() => {
      if (codeEditorInstance) {
        codeEditorInstance.refresh();
        codeEditorInstance.focus();
      } else {
        codeFallbackArea?.focus();
      }
    }, 20);
  };

  const closeCodeEditorPanel = () => {
    if (codeEditorPanel) codeEditorPanel.hidden = true;
    if (languageMenu) languageMenu.hidden = true;
    codeInsertBtn?.setAttribute("aria-pressed", "false");
  };

  const stageCodeToTray = () => {
    const raw = getEditorRawCode().replace(/\r\n/g, "\n").replace(/\r/g, "\n");
    if (!raw.trim()) {
      showToast("代码块内容不能为空");
      return false;
    }
    const lang = resolveEffectiveCodeLang();
    rememberRecentLang(lang);
    draftCode = { content: raw, language: lang, label: labelForLang(lang) };
    renderDraftTray();
    closeCodeEditorPanel();
    inputBox?.focus();
    return true;
  };

  /* ---------------- 2. 左侧会话列表与四态筛选渲染 ---------------- */
  const renderFilterCounts = () => {
    let unreadConvCnt = 0;
    let mentionConvCnt = 0;
    conversations.forEach(c => {
      const badge = Math.max(c.unreadCount || 0, c.manualUnread ? 1 : 0);
      if (badge > 0) unreadConvCnt++;
      if ((c.unreadMentionCount || 0) > 0) mentionConvCnt++;
    });

    const unreadEl = root.querySelector('[data-chat-filter-cnt="unread"]');
    const mentionEl = root.querySelector('[data-chat-filter-cnt="mention"]');
    const mentionTab = root.querySelector('[data-chat-filter="mention"]');
    if (unreadEl) {
      unreadEl.textContent = String(unreadConvCnt);
      unreadEl.hidden = unreadConvCnt <= 0;
    }
    if (mentionEl) {
      mentionEl.textContent = String(mentionConvCnt);
      mentionEl.hidden = mentionConvCnt <= 0;
    }
    mentionTab?.classList.toggle("has-alert", mentionConvCnt > 0);
  };

  const renderConversationList = () => {
    renderFilterCounts();
    if (!convListEl) return;

    const filtered = conversations.filter(conv => {
      const badge = Math.max(conv.unreadCount || 0, conv.manualUnread ? 1 : 0);
      if (activeFilter === "unread" && badge <= 0) return false;
      if (activeFilter === "mention" && (conv.unreadMentionCount || 0) <= 0) return false;
      if (activeFilter === "group" && conv.type !== "group") return false;
      return true;
    });

    if (filtered.length === 0) {
      const tip = activeFilter === "mention"
        ? "暂无 @ 你的未读会话"
        : activeFilter === "unread"
          ? "暂无未读会话"
          : "暂无会话，点击右上角「+」发起私聊或群聊";
      convListEl.innerHTML = `<div class="chat-search-empty">${escapeHtml(tip)}</div>`;
      return;
    }

    convListEl.innerHTML = filtered.map(conv => {
      const isActive = conv.id === activeConversationId;
      const isGroup = conv.type === "group";
      const hasMention = (conv.unreadMentionCount || 0) > 0;
      const badgeCount = Math.max(conv.unreadCount || 0, conv.manualUnread ? 1 : 0);
      const dotHtml = !isGroup
        ? `<span class="chat-online-dot ${conv.isOnline ? "is-online" : ""}"></span>`
        : "";

      const pinSvg = conv.isPinned
        ? `<svg class="chat-conv-flag is-pin" viewBox="0 0 24 24" aria-label="已置顶"><path d="M9 4v6l-2 4v2h5v5l1 1 1-1v-5h5v-2l-2-4V4H9z"/></svg>`
        : "";
      const muteSvg = conv.isMuted
        ? `<svg class="chat-conv-flag" viewBox="0 0 24 24" aria-label="已免打扰"><path d="M18 8a6 6 0 0 0-9.33-5"/><path d="M6.26 6.26A5.86 5.86 0 0 0 6 8c0 7-3 9-3 9h14"/><line x1="1" y1="1" x2="23" y2="23"/></svg>`
        : "";

      let unreadHtml = "";
      if (badgeCount > 0) {
        unreadHtml = (conv.isMuted && !hasMention)
          ? `<span class="chat-conv-muted-dot" aria-label="免打扰未读消息"></span>`
          : `<span class="chat-conv-unread">${badgeCount > 99 ? "99+" : badgeCount}</span>`;
      }

      const mentionHtml = hasMention ? `<span class="chat-mention-prefix">[有人@我]</span>` : "";
      const rawPreview = conv.lastMessagePreview || "";
      const senderPrefixText = isGroup && conv.lastMessageSenderName && rawPreview !== "暂无消息"
        ? `${conv.lastMessageSenderName}: `
        : "";
      const senderPrefix = senderPrefixText ? escapeHtml(senderPrefixText) : "";

      return `
        <button type="button"
                class="chat-conv-item ${isActive ? "active" : ""} ${conv.isPinned ? "is-pinned" : ""}"
                data-conv-id="${conv.id}">
          <span class="chat-avatar-wrap">
            <span class="chat-conv-avatar ${isGroup ? "is-group" : ""}" style="${avatarStyle(conv.avatarHue)}">${escapeHtml(conv.initial)}</span>
            ${dotHtml}
          </span>
          <span class="chat-conv-meta">
            <span class="chat-conv-top">
              <span class="chat-conv-title-wrap">
                <span class="chat-conv-name">${escapeHtml(conv.title)}</span>
                ${pinSvg}
                ${muteSvg}
              </span>
              <span class="chat-conv-time">${escapeHtml(formatShortTime(conv.lastMessageAt))}</span>
            </span>
            <span class="chat-conv-bottom">
              <span class="chat-conv-preview">${mentionHtml}${senderPrefix}${escapeHtml(rawPreview)}</span>
              ${unreadHtml}
            </span>
          </span>
        </button>`;
    }).join("");

    requestAnimationFrame(syncOverflowFadeMasks);
  };

  /* ---------------- 3. 对话头部与「有人@你」悬浮胶囊 ---------------- */
  const renderMentionFloatPill = () => {
    const conv = getActiveConversation();
    const ids = Array.isArray(conv?.unreadMentionMessageIds) ? conv.unreadMentionMessageIds : [];
    if (!mentionPillBtn || !mentionPillTextEl) return;
    if (!conv || ids.length === 0) {
      mentionPillBtn.hidden = true;
      return;
    }
    mentionPillBtn.hidden = false;
    mentionPillTextEl.textContent = ids.length > 1 ? `有人@你 (${ids.length}条)` : "有人@你 · 点击定位";
  };

  const renderThreadHeader = typingName => {
    const conv = getActiveConversation();
    if (!conv) {
      if (emptyStage) emptyStage.hidden = false;
      if (threadShell) threadShell.hidden = true;
      return;
    }

    if (emptyStage) emptyStage.hidden = true;
    if (threadShell) threadShell.hidden = false;
    const isGroup = conv.type === "group";

    if (headAvatarEl) {
      headAvatarEl.textContent = conv.initial || "?";
      headAvatarEl.setAttribute("style", avatarStyle(conv.avatarHue));
      headAvatarEl.classList.toggle("is-group", isGroup);
      headAvatarEl.classList.toggle("chat-head-peer-avatar-clickable", !isGroup && Boolean(conv.peerUserId));
      if (!isGroup && conv.peerUserId) {
        headAvatarEl.dataset.userCardUid = String(conv.peerUserId);
        headAvatarEl.dataset.userCardName = conv.title || "";
        headAvatarEl.dataset.userCardUsername = conv.peerUserName || "";
        headAvatarEl.dataset.userCardInitial = conv.initial || "?";
        headAvatarEl.dataset.userCardHue = String(conv.avatarHue || 204);
      } else {
        delete headAvatarEl.dataset.userCardUid;
      }
    }
    if (headDotEl) {
      headDotEl.hidden = isGroup;
      headDotEl.classList.toggle("is-online", Boolean(conv.isOnline));
    }
    if (headTitleEl) {
      headTitleEl.textContent = conv.title || "会话";
    }
    if (headMuteEl) headMuteEl.hidden = !conv.isMuted;
    if (mentionToggleBtn) mentionToggleBtn.hidden = !isGroup;

    if (headSubEl) {
      if (typingName) {
        headSubEl.textContent = `${typingName} 正在输入…`;
        headSubEl.classList.add("is-online");
      } else if (!isGroup) {
        headSubEl.textContent = conv.isOnline
          ? `● 当前在线${conv.peerUserName ? ` · 工号 ${conv.peerUserName}` : ""}`
          : `离线${conv.peerUserName ? ` · 工号 ${conv.peerUserName}` : ""}`;
        headSubEl.classList.toggle("is-online", Boolean(conv.isOnline));
      } else {
        headSubEl.textContent = `群聊 · ${conv.memberCount} 名成员${conv.onlineCount > 0 ? `（${conv.onlineCount} 人在线）` : ""}`;
        headSubEl.classList.remove("is-online");
      }
    }

    renderMentionFloatPill();
    requestAnimationFrame(() => applyFadeOverflowMask(headTitleEl));
  };

  /* ---------------- 3.5 消息已读 / 未读成员明细悬浮小弹窗 ---------------- */
  const formatReadReceiptLabel = (readCnt, otherCnt) => {
    const safeRead = Math.max(0, Number(readCnt) || 0);
    const safeOther = Math.max(0, Number(otherCnt) || 0);
    if (safeOther <= 1) {
      return safeRead > 0 ? "已读" : "未读";
    }
    if (safeRead >= safeOther) {
      return "全部已读";
    }
    return safeRead > 0 ? `${safeRead}/${safeOther} 已读` : `0/${safeOther} 已读`;
  };

  const positionReadersPopover = anchorEl => {
    if (!readersPopEl || !anchorEl) return;
    const anchorRect = anchorEl.getBoundingClientRect();
    const popRect = readersPopEl.getBoundingClientRect();
    const pad = 10;
    const gap = 8;

    // 优先贴靠已读标记左侧显示（因本人消息气泡在右侧，向左展开最自然不遮挡气泡）
    let left = anchorRect.left - popRect.width - gap;
    if (left < pad) {
      left = Math.min(window.innerWidth - popRect.width - pad, anchorRect.right + gap);
    }
    if (left < pad) {
      left = Math.max(pad, window.innerWidth - popRect.width - pad);
    }

    let top = anchorRect.top - 12;
    if (top + popRect.height > window.innerHeight - pad) {
      top = window.innerHeight - popRect.height - pad;
    }
    if (top < pad) top = pad;

    readersPopEl.style.left = `${Math.round(left)}px`;
    readersPopEl.style.top = `${Math.round(top)}px`;
  };

  const renderReadersPopover = () => {
    if (!readersPopEl) return;
    if (!readersPopData) {
      readersPopEl.innerHTML = `
        <div class="chat-readers-head">
          <strong style="font-size:12.5px;">已读成员</strong>
          <button type="button" class="chat-readers-close" data-readers-close aria-label="关闭">×</button>
        </div>
        <div class="chat-readers-empty">正在加载已读状态…</div>`;
      if (readersPopAnchorBtn) positionReadersPopover(readersPopAnchorBtn);
      return;
    }

    const readMembers = Array.isArray(readersPopData.readMembers) ? readersPopData.readMembers : [];
    const unreadMembers = Array.isArray(readersPopData.unreadMembers) ? readersPopData.unreadMembers : [];
    const list = readersPopTab === "read" ? readMembers : unreadMembers;
    const isReadTab = readersPopTab === "read";

    const rowsHtml = list.length > 0
      ? list.map(m => `
          <div class="chat-readers-row">
            <span class="chat-readers-user">
              <span class="chat-avatar-wrap">
                <span class="chat-conv-avatar chat-readers-avatar" style="${avatarStyle(m.avatarHue)}">${escapeHtml(m.initial)}</span>
                <span class="chat-online-dot chat-readers-dot ${m.isOnline ? "is-online" : ""}"></span>
              </span>
              <span class="chat-readers-copy">
                <strong>${escapeHtml(m.displayName)}</strong>
                <em>工号 ${escapeHtml(m.userName)}</em>
              </span>
            </span>
            <span class="chat-readers-badge ${isReadTab ? "is-read" : "is-unread"}">${isReadTab ? "已读" : "未读"}</span>
          </div>`).join("")
      : `<div class="chat-readers-empty">${isReadTab ? "暂无人阅读此消息" : "所有成员均已阅读"}</div>`;

    readersPopEl.innerHTML = `
      <div class="chat-readers-head">
        <div class="chat-readers-tabs" role="tablist">
          <button type="button" role="tab" aria-selected="${isReadTab}" class="chat-readers-tab is-read-tab ${isReadTab ? "active" : ""}" data-readers-tab="read">已读 (${readMembers.length})</button>
          <button type="button" role="tab" aria-selected="${!isReadTab}" class="chat-readers-tab ${!isReadTab ? "active" : ""}" data-readers-tab="unread">未读 (${unreadMembers.length})</button>
        </div>
        <button type="button" class="chat-readers-close" data-readers-close aria-label="关闭">×</button>
      </div>
      <div class="chat-readers-body">${rowsHtml}</div>`;

    if (readersPopAnchorBtn) positionReadersPopover(readersPopAnchorBtn);
  };

  const fetchAndSyncReadersPopover = async (convId, messageId, initialOpen) => {
    const seq = ++readersPopReqSeq;
    try {
      const resp = await fetch(`/api/chat/conversations/${convId}/messages/${messageId}/readers`, { credentials: "same-origin" });
      if (seq !== readersPopReqSeq || readersPopMsgId !== messageId) return;
      if (!resp.ok) {
        if (readersPopEl) {
          readersPopEl.innerHTML = `<div class="chat-readers-empty">无法获取已读成员列表</div>`;
        }
        return;
      }
      const data = await resp.json();
      if (seq !== readersPopReqSeq || readersPopMsgId !== messageId) return;
      readersPopData = data;
      if (initialOpen) {
        readersPopTab = (data?.readCount || 0) > 0 ? "read" : "unread";
      }

      // 将服务端最新已读统计回写至当前消息按钮，保证数据绝对一致
      const targetMsg = messages.find(m => m.id === messageId);
      if (targetMsg) {
        const totalOthers = (data?.readCount || 0) + (data?.unreadCount || 0);
        targetMsg.readByCount = data?.readCount || 0;
        if (totalOthers > 0) targetMsg.otherMemberCount = totalOthers;
        if (readersPopAnchorBtn) {
          readersPopAnchorBtn.textContent = formatReadReceiptLabel(targetMsg.readByCount, targetMsg.otherMemberCount);
          readersPopAnchorBtn.classList.toggle("is-read", targetMsg.readByCount > 0);
        }
      }

      renderReadersPopover();
    } catch {
      if (seq === readersPopReqSeq && readersPopEl) {
        readersPopEl.innerHTML = `<div class="chat-readers-empty">网络异常，请稍后重试</div>`;
      }
    }
  };

  const openReadersPopover = (anchorBtn, msg) => {
    if (!readersPopEl || !activeConversationId || !msg) return;
    if (!readersPopEl.hidden && readersPopMsgId === msg.id) {
      closeReadersPopover();
      return;
    }

    closeAllPopovers();
    readersPopMsgId = msg.id;
    readersPopAnchorBtn = anchorBtn;
    readersPopData = null;
    readersPopTab = (msg.readByCount || 0) > 0 ? "read" : "unread";
    anchorBtn.classList.add("is-active");
    readersPopEl.hidden = false;
    renderReadersPopover();
    fetchAndSyncReadersPopover(activeConversationId, msg.id, true);
  };

  /* ---------------- 3.6 成员头像名片浮窗（支持群聊与私聊、Hover 延迟 + Click 锁定） ---------------- */
  const positionUserCardPopover = anchorEl => {
    if (!userCardPopEl || !anchorEl) return;
    const anchorRect = anchorEl.getBoundingClientRect();
    const popRect = userCardPopEl.getBoundingClientRect();
    const pad = 12;
    const gap = 10;

    // 优先根据头像位于屏幕左侧还是右侧自然展开，空间不足时自动翻转
    const preferRight = anchorRect.left < window.innerWidth * 0.55;
    let left = preferRight ? (anchorRect.right + gap) : (anchorRect.left - popRect.width - gap);
    if (left + popRect.width > window.innerWidth - pad) {
      left = anchorRect.left - popRect.width - gap;
    }
    if (left < pad) {
      left = Math.min(window.innerWidth - popRect.width - pad, anchorRect.right + gap);
    }
    if (left < pad) left = pad;

    let top = anchorRect.top - 6;
    if (top + popRect.height > window.innerHeight - pad) {
      top = window.innerHeight - popRect.height - pad;
    }
    if (top < pad) top = pad;

    userCardPopEl.style.left = `${Math.round(left)}px`;
    userCardPopEl.style.top = `${Math.round(top)}px`;
  };

  const buildLocalUserCardSeed = (uid, anchorEl) => {
    const conv = getActiveConversation();
    const cachedMembers = activeConversationId ? groupMembersCache.get(activeConversationId) : null;
    const member = Array.isArray(cachedMembers) ? cachedMembers.find(m => m.userId === uid) : null;
    const contact = contacts.find(c => c.id === uid);
    const isSelf = uid === currentUser.id;

    return {
      userId: uid,
      userName: member?.userName || contact?.userName || (isSelf ? currentUser.userName : (anchorEl?.dataset.userCardUsername || "")),
      displayName: member?.displayName || contact?.displayName || (isSelf ? currentUser.displayName : (anchorEl?.dataset.userCardName || "成员")),
      initial: member?.initial || contact?.initial || (anchorEl?.dataset.userCardInitial || "?"),
      avatarHue: member?.avatarHue ?? contact?.avatarHue ?? (isSelf ? currentUser.avatarHue : (Number(anchorEl?.dataset.userCardHue) || 204)),
      systemRole: isSelf && currentUser.isAdmin ? "Admin" : "Member",
      isActive: true,
      isOnline: isSelf ? true : (member?.isOnline ?? contact?.isOnline ?? (!conv || conv.type !== "group" ? Boolean(conv?.isOnline) : false)),
      isInConversation: isSelf ? true : (member ? true : (conv?.type !== "group")),
      conversationRole: member?.role || (isSelf ? conv?.myRole : null)
    };
  };

  const renderUserCardPopover = () => {
    if (!userCardPopEl || !userCardData) return;
    const conv = getActiveConversation();
    const isGroup = conv?.type === "group";
    const isSelf = userCardData.userId === currentUser.id;
    const isOwner = isGroup && userCardData.conversationRole === "owner";
    const isSysAdmin = String(userCardData.systemRole || "").toLowerCase() === "admin";

    const badges = [];
    if (isSelf) badges.push(`<span class="chat-ucard-tag">本人</span>`);
    if (isOwner) badges.push(`<span class="chat-ucard-tag is-owner">群主</span>`);
    if (isSysAdmin) badges.push(`<span class="chat-ucard-tag">管理员</span>`);
    if (isGroup && !userCardData.isInConversation && !isSelf) badges.push(`<span class="chat-ucard-tag is-muted">已退群</span>`);
    if (userCardData.isActive === false) badges.push(`<span class="chat-ucard-tag is-muted">已停用</span>`);

    const identityText = isGroup
      ? (isOwner ? "当前群主" : (userCardData.isInConversation ? "群成员" : "已不在当前群聊"))
      : (isSelf ? (isSysAdmin ? "系统管理员" : "当前账号") : (isSysAdmin ? "系统管理员 · 私聊对象" : "私聊对象"));

    let actionsHtml = "";
    // 需求：群聊中非本人保留「发起私聊 + @提醒TA」双按钮；私聊及本人名片隐藏操作按钮
    if (isGroup && !isSelf) {
      const dmDisabled = userCardData.isActive === false;
      const canMention = userCardData.isInConversation !== false;
      actionsHtml = `
        <div class="chat-ucard-actions">
          <button type="button" class="chat-primary-btn" data-ucard-dm="${userCardData.userId}" ${dmDisabled ? "disabled" : ""}>${dmDisabled ? "账号已停用" : "发起私聊"}</button>
          ${canMention ? `<button type="button" class="chat-ghost-btn" data-ucard-mention="${userCardData.userId}" data-ucard-name="${escapeHtml(userCardData.displayName)}">@ 提醒 TA</button>` : ""}
        </div>`;
    }

    userCardPopEl.innerHTML = `
      <div class="chat-ucard-head">
        <span class="chat-avatar-wrap">
          <span class="chat-conv-avatar chat-ucard-avatar" style="${avatarStyle(userCardData.avatarHue)}">${escapeHtml(userCardData.initial)}</span>
        </span>
        <div class="chat-ucard-title-col">
          <div class="chat-ucard-name-row">
            <strong>${escapeHtml(userCardData.displayName)}</strong>
            ${badges.join("")}
          </div>
          <span class="chat-ucard-status ${userCardData.isOnline ? "is-online" : ""}">
            <i aria-hidden="true"></i>${userCardData.isOnline ? "当前在线" : "离线"}
          </span>
        </div>
      </div>
      <div class="chat-ucard-info">
        <div class="chat-ucard-row">
          <span>工号</span>
          <span class="chat-ucard-val">
            <span>${escapeHtml(userCardData.userName || "-")}</span>
            ${userCardData.userName ? `<button type="button" class="chat-ucard-copy-btn" data-ucard-copy="${escapeHtml(userCardData.userName)}">复制</button>` : ""}
          </span>
        </div>
        <div class="chat-ucard-row">
          <span>身份</span>
          <span class="chat-ucard-val">${escapeHtml(identityText)}</span>
        </div>
      </div>
      ${actionsHtml}`;

    if (userCardAnchorEl) positionUserCardPopover(userCardAnchorEl);
  };

  const openUserCardPopover = async (anchorEl, uid, pinned = false) => {
    if (!userCardPopEl || !anchorEl || !uid) return;
    clearTimeout(userCardHoverTimer);
    clearTimeout(userCardHideTimer);

    if (pinned && !userCardPopEl.hidden && userCardUid === uid && userCardPinned) {
      closeUserCardPopover();
      return;
    }

    closeReadersPopover();
    if (ctxMenuEl) ctxMenuEl.hidden = true;
    userCardUid = uid;
    userCardAnchorEl = anchorEl;
    userCardPinned = pinned;
    userCardData = buildLocalUserCardSeed(uid, anchorEl);
    userCardPopEl.hidden = false;
    renderUserCardPopover();

    const seq = ++userCardReqSeq;
    try {
      const qs = activeConversationId ? `?conversationId=${activeConversationId}` : "";
      const resp = await fetch(`/api/chat/users/${uid}/card${qs}`, { credentials: "same-origin" });
      if (!resp.ok || seq !== userCardReqSeq || userCardUid !== uid || userCardPopEl.hidden) return;
      userCardData = await resp.json();
      renderUserCardPopover();
      // 顺带同步群聊消息流中该成员头像的在线状态小圆点
      if (msgListEl) {
        msgListEl.querySelectorAll(`.chat-msg-avatar[data-user-card-uid="${uid}"] .chat-msg-online-dot`).forEach(dot => {
          dot.classList.toggle("is-online", Boolean(userCardData.isOnline));
        });
      }
    } catch {}
  };

  const scheduleHoverUserCard = (anchorEl, uid) => {
    clearTimeout(userCardHideTimer);
    clearTimeout(userCardHoverTimer);
    if (userCardPinned && userCardUid && userCardUid !== uid) return;
    if (!userCardPopEl?.hidden && userCardUid === uid) return;
    userCardHoverTimer = setTimeout(() => {
      openUserCardPopover(anchorEl, uid, false);
    }, 260);
  };

  const scheduleHideUserCard = () => {
    clearTimeout(userCardHoverTimer);
    if (userCardPinned) return;
    clearTimeout(userCardHideTimer);
    userCardHideTimer = setTimeout(() => {
      if (!userCardPinned) closeUserCardPopover();
    }, 200);
  };

  /* ---------------- 4. 消息流渲染（支持混排图文码、@高亮、折叠与撤回重编） ---------------- */
  const canStillRecall = msg => {
    if (!msg || msg.senderId !== currentUser.id || msg.isRecalled || msg.messageType === "system") return false;
    const createdMs = new Date(msg.createdAt).getTime();
    return Number.isFinite(createdMs) && (Date.now() - createdMs) <= 2 * 60 * 1000;
  };

  const buildHighlightedTextFragment = text => {
    const container = document.createElement("div");
    container.className = "chat-msg-text";
    const raw = String(text || "");
    const regex = /(@所有人|@[\u4e00-\u9fa5A-Za-z0-9_-]{1,32})/g;
    let lastIdx = 0;
    let match;
    while ((match = regex.exec(raw)) !== null) {
      if (match.index > lastIdx) {
        container.append(document.createTextNode(raw.slice(lastIdx, match.index)));
      }
      const token = match[0];
      const bare = token.slice(1).toLowerCase();
      const isMe = token === "@所有人"
        || (currentUser.displayName && bare === currentUser.displayName.toLowerCase())
        || (currentUser.userName && bare === currentUser.userName.toLowerCase());
      const span = document.createElement("span");
      span.className = `chat-at-token ${isMe ? "is-me" : ""}`;
      span.textContent = token;
      container.append(span);
      lastIdx = regex.lastIndex;
    }
    if (lastIdx < raw.length) {
      container.append(document.createTextNode(raw.slice(lastIdx)));
    }
    return container;
  };

  const openSessionImageLightbox = targetPreviewUrl => {
    const gallery = [];
    messages.forEach(m => {
      if (m.isRecalled || !Array.isArray(m.attachments)) return;
      m.attachments.filter(a => a.displayKind === "image").forEach(a => {
        gallery.push({ src: a.previewUrl, name: a.fileName, downloadUrl: a.downloadUrl });
      });
    });
    const idx = Math.max(0, gallery.findIndex(g => g.src === targetPreviewUrl));
    if (window.openImageLightbox && gallery.length > 0) {
      window.openImageLightbox(gallery, idx);
    } else {
      window.open(targetPreviewUrl, "_blank", "noopener");
    }
  };

  const buildForwardCardElement = (bundle, onOpen) => {
    const card = document.createElement("div");
    card.className = "chat-forward-card";
    const title = bundle?.title || "聊天记录";
    const lines = Array.isArray(bundle?.previewLines) ? bundle.previewLines.slice(0, 4) : [];
    const count = bundle?.itemCount || lines.length || 0;

    card.innerHTML = `
      <div class="chat-forward-card-body">
        <div class="chat-forward-card-title">${escapeHtml(title)}</div>
        <div class="chat-forward-card-lines">
          ${lines.length > 0
            ? lines.map(l => `<div class="chat-forward-card-line">${escapeHtml(l)}</div>`).join("")
            : `<div class="chat-forward-card-line">点击查看完整聊天记录</div>`}
        </div>
      </div>
      <div class="chat-forward-card-foot">
        <span class="chat-forward-card-tag">
          <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="4" y="4" width="16" height="16" rx="2"/><path d="M8 9h8M8 13h8M8 17h5"/></svg>
          <span>聊天记录</span>
        </span>
        <span>共 ${count} 条 ›</span>
      </div>`;

    card.addEventListener("click", ev => {
      if (selectionMode) return;
      ev.stopPropagation();
      onOpen?.();
    });
    return card;
  };

  const buildBubbleBody = msg => {
    // 合并转发合集消息（若无引用头则直接以独立干净的聊天记录卡片呈现，避免双层外框）
    if (msg.messageType === "forward" && msg.forwardBundle) {
      if (!msg.replyTo) {
        const card = buildForwardCardElement(msg.forwardBundle, () => openForwardBundleModal(msg.forwardBundle.bundleId));
        card.dataset.bubbleMsgId = String(msg.id);
        return card;
      }
      const wrapBubble = document.createElement("div");
      wrapBubble.className = "chat-msg-bubble";
      wrapBubble.dataset.bubbleMsgId = String(msg.id);
      const quote = document.createElement("div");
      quote.className = "chat-reply-quote";
      const senderStrong = document.createElement("strong");
      senderStrong.textContent = `${msg.replyTo.senderName}：`;
      const previewSpan = document.createElement("span");
      previewSpan.textContent = msg.replyTo.isRecalled ? "原消息已撤回" : (msg.replyTo.previewText || "");
      quote.append(senderStrong, previewSpan);
      quote.addEventListener("click", () => { if (!selectionMode) jumpToMessage(msg.replyTo.messageId); });
      wrapBubble.append(quote, buildForwardCardElement(msg.forwardBundle, () => openForwardBundleModal(msg.forwardBundle.bundleId)));
      return wrapBubble;
    }

    const bubble = document.createElement("div");
    bubble.className = "chat-msg-bubble";
    bubble.dataset.bubbleMsgId = String(msg.id);

    // 1. 引用块
    if (msg.replyTo) {
      const quote = document.createElement("div");
      quote.className = "chat-reply-quote";
      const senderStrong = document.createElement("strong");
      senderStrong.textContent = `${msg.replyTo.senderName}：`;
      const previewSpan = document.createElement("span");
      previewSpan.textContent = msg.replyTo.isRecalled ? "原消息已撤回" : (msg.replyTo.previewText || "");
      quote.append(senderStrong, previewSpan);
      quote.addEventListener("click", () => jumpToMessage(msg.replyTo.messageId));
      bubble.append(quote);
    }

    // 2. 文本内容
    const effectiveCode = msg.codeContent || (msg.messageType === "code" ? msg.content : null);
    const effectiveText = (msg.messageType === "code" && !msg.codeContent) ? "" : (msg.content || "");
    if (effectiveText.trim()) {
      bubble.append(buildHighlightedTextFragment(effectiveText));
    }

    // 3. 图片网格（支持 1~9 张图自适应布局）
    const attachments = Array.isArray(msg.attachments) ? msg.attachments : [];
    const images = attachments.filter(a => a.displayKind === "image");
    const files = attachments.filter(a => a.displayKind !== "image");

    if (images.length > 0) {
      const grid = document.createElement("div");
      const layoutCls = images.length === 1 ? "is-single" : images.length === 2 ? "is-two" : "is-multi";
      grid.className = `chat-img-grid ${layoutCls}`;
      images.forEach(att => {
        const link = document.createElement("a");
        link.className = "chat-img-card";
        link.href = att.previewUrl;
        link.addEventListener("click", ev => {
          ev.preventDefault();
          openSessionImageLightbox(att.previewUrl);
        });
        const img = document.createElement("img");
        img.src = att.previewUrl;
        img.alt = att.fileName || "聊天图片";
        img.loading = "lazy";
        link.append(img);
        grid.append(link);
      });
      bubble.append(grid);
    }

    // 4. 文件卡片列表
    if (files.length > 0) {
      const fileWrap = document.createElement("div");
      fileWrap.className = "chat-file-list";
      files.forEach(att => {
        const card = document.createElement("a");
        card.className = "chat-msg-file-card";
        card.href = att.downloadUrl;
        card.setAttribute("download", att.fileName || "file");
        const meta = fileBadgeMeta(att.fileName);
        card.innerHTML = `
          <span class="chat-file-badge ${meta.cls}">${escapeHtml(meta.label)}</span>
          <span class="chat-file-meta">
            <strong>${escapeHtml(att.fileName)}</strong>
            <span>${escapeHtml(formatBytes(att.fileSize))} · 点击下载</span>
          </span>`;
        fileWrap.append(card);
      });
      bubble.append(fileWrap);
    }

    // 5. 代码块卡片（复用 highlight.js 高亮 + 超 12 行折叠）
    if (effectiveCode && effectiveCode.trim()) {
      const lines = effectiveCode.replace(/\r\n/g, "\n").split("\n").length;
      const isExpanded = expandedCodeMsgIds.has(msg.id);
      const collapsible = lines > 12;

      const card = document.createElement("div");
      card.className = "chat-msg-code-card";

      const head = document.createElement("div");
      head.className = "chat-msg-code-head";
      const titleSpan = document.createElement("span");
      titleSpan.textContent = `</> ${msg.codeLanguageLabel || msg.codeLanguage || "代码"} · ${lines} 行`;
      const copyBtn = document.createElement("button");
      copyBtn.type = "button";
      copyBtn.className = "chat-code-copy-btn";
      copyBtn.textContent = "复制代码";
      copyBtn.addEventListener("click", async () => {
        if (window.copyTextWithFeedback) {
          await window.copyTextWithFeedback(copyBtn, effectiveCode);
          return;
        }
        try {
          await navigator.clipboard.writeText(effectiveCode);
          copyBtn.classList.add("is-copied");
          copyBtn.textContent = "✓ 已复制";
          setTimeout(() => {
            copyBtn.classList.remove("is-copied");
            copyBtn.textContent = "复制代码";
          }, 1600);
        } catch {}
      });
      head.append(titleSpan, copyBtn);

      const pre = document.createElement("pre");
      if (collapsible && !isExpanded) pre.classList.add("is-collapsed");
      const codeEl = document.createElement("code");
      if (msg.codeLanguage && msg.codeLanguage !== "text") {
        codeEl.className = `language-${msg.codeLanguage}`;
      }
      codeEl.textContent = effectiveCode;
      if (window.hljs) {
        try {
          if (msg.codeLanguage && window.hljs.getLanguage?.(msg.codeLanguage)) {
            codeEl.innerHTML = window.hljs.highlight(effectiveCode, { language: msg.codeLanguage, ignoreIllegals: true }).value;
          } else {
            codeEl.innerHTML = window.hljs.highlightAuto(effectiveCode).value;
          }
        } catch {}
      }
      pre.append(codeEl);
      card.append(head, pre);

      if (collapsible) {
        const expBtn = document.createElement("button");
        expBtn.type = "button";
        expBtn.className = "chat-code-expand-btn";
        expBtn.textContent = isExpanded ? "收起代码 ▴" : `展开全部 ${lines} 行 ▾`;
        expBtn.addEventListener("click", () => {
          if (expandedCodeMsgIds.has(msg.id)) expandedCodeMsgIds.delete(msg.id);
          else expandedCodeMsgIds.add(msg.id);
          renderMessages("none");
        });
        card.append(expBtn);
      }

      bubble.append(card);
    }

    return bubble;
  };

  const buildMessageNodes = (msg, prevMsg) => {
    const nodes = [];
    const msgTime = new Date(msg.createdAt).getTime();
    const prevTime = prevMsg ? new Date(prevMsg.createdAt).getTime() : 0;
    if (!prevMsg || (msgTime - prevTime) > 5 * 60 * 1000) {
      const divider = document.createElement("div");
      divider.className = "chat-time-divider";
      divider.textContent = formatShortTime(msg.createdAt);
      nodes.push(divider);
    }

    if (msg.messageType === "system") {
      const note = document.createElement("div");
      note.className = "chat-system-note";
      note.dataset.messageId = String(msg.id);
      note.textContent = msg.content || "";
      nodes.push(note);
      return nodes;
    }

    const isMine = msg.senderId === currentUser.id;
    if (msg.isRecalled) {
      const note = document.createElement("div");
      note.className = "chat-system-note";
      note.dataset.messageId = String(msg.id);
      const txt = document.createElement("span");
      txt.textContent = isMine ? "你撤回了一条消息" : `${msg.senderName} 撤回了一条消息`;
      note.append(txt);

      const cachedText = recalledTextCache.get(msg.id);
      if (isMine && cachedText) {
        const reeditBtn = document.createElement("button");
        reeditBtn.type = "button";
        reeditBtn.className = "chat-reedit-btn";
        reeditBtn.textContent = "重新编辑";
        reeditBtn.addEventListener("click", () => {
          if (!inputBox) return;
          inputBox.value = cachedText;
          inputBox.focus();
          showToast("已将撤回前文本回填至输入框");
        });
        note.append(reeditBtn);
      }

      note.addEventListener("contextmenu", ev => {
        ev.preventDefault();
        openMessageContextMenu(ev.clientX, ev.clientY, msg);
      });
      nodes.push(note);
      return nodes;
    }

    const row = document.createElement("div");
    row.className = `chat-msg-row ${isMine ? "is-mine" : ""} ${selectedMessageIds.has(msg.id) ? "is-selected" : ""}`;
    row.dataset.messageId = String(msg.id);

    const checkEl = document.createElement("span");
    checkEl.className = "chat-msg-check";
    checkEl.setAttribute("aria-hidden", "true");
    checkEl.innerHTML = `<svg viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg>`;

    const avatar = document.createElement("span");
    avatar.className = "chat-msg-avatar";
    avatar.setAttribute("style", avatarStyle(msg.senderAvatarHue));
    avatar.textContent = msg.senderInitial || "?";
    avatar.dataset.userCardUid = String(msg.senderId);
    avatar.dataset.userCardName = msg.senderName || "";
    avatar.dataset.userCardUsername = msg.senderUserName || "";
    avatar.dataset.userCardInitial = msg.senderInitial || "?";
    avatar.dataset.userCardHue = String(msg.senderAvatarHue || 204);

    // 群聊内容框中的成员头像保留在线状态小圆点显示
    const activeConvForRow = getActiveConversation();
    if (activeConvForRow?.type === "group") {
      const cachedMembers = groupMembersCache.get(activeConvForRow.id);
      const cachedMember = Array.isArray(cachedMembers) ? cachedMembers.find(m => m.userId === msg.senderId) : null;
      const contactInfo = contacts.find(c => c.id === msg.senderId);
      const isOnline = isMine
        ? true
        : (cachedMember ? Boolean(cachedMember.isOnline) : (contactInfo ? Boolean(contactInfo.isOnline) : Boolean(msg.senderIsOnline)));
      const dot = document.createElement("span");
      dot.className = `chat-online-dot chat-msg-online-dot ${isOnline ? "is-online" : ""}`;
      dot.setAttribute("aria-hidden", "true");
      avatar.append(dot);
    }

    const stack = document.createElement("div");
    stack.className = "chat-msg-stack";

    if (!isMine) {
      const senderEl = document.createElement("div");
      senderEl.className = "chat-msg-sender";
      senderEl.textContent = `${msg.senderName || ""} · ${formatShortTime(msg.createdAt)}`;
      stack.append(senderEl);
    }

    const stage = document.createElement("div");
    stage.className = "chat-msg-bubble-stage";

    const bubbleEl = buildBubbleBody(msg);
    bubbleEl.addEventListener("contextmenu", ev => {
      ev.preventDefault();
      openMessageContextMenu(ev.clientX, ev.clientY, msg);
    });

    const side = document.createElement("div");
    side.className = "chat-msg-side";

    const hoverTools = document.createElement("div");
    hoverTools.className = "chat-hover-tools";

    const qReplyBtn = document.createElement("button");
    qReplyBtn.type = "button";
    qReplyBtn.className = "chat-hover-btn";
    qReplyBtn.setAttribute("aria-label", "引用回复");
    qReplyBtn.innerHTML = `<svg viewBox="0 0 24 24"><path d="M17 6H3"/><path d="M21 12H8"/><path d="M21 18H8"/><path d="M3 12v6"/></svg>`;
    qReplyBtn.addEventListener("click", () => setReplyTarget(msg));

    const qFwdBtn = document.createElement("button");
    qFwdBtn.type = "button";
    qFwdBtn.className = "chat-hover-btn";
    qFwdBtn.setAttribute("aria-label", "转发消息");
    qFwdBtn.innerHTML = `<svg viewBox="0 0 24 24"><path d="M22 2 11 13"/><path d="M22 2 15 22 11 13 2 9 22 2Z"/></svg>`;
    qFwdBtn.addEventListener("click", ev => {
      ev.stopPropagation();
      openForwardModal("separate", [msg.id]);
    });

    const qMoreBtn = document.createElement("button");
    qMoreBtn.type = "button";
    qMoreBtn.className = "chat-hover-btn";
    qMoreBtn.setAttribute("aria-label", "更多操作");
    qMoreBtn.innerHTML = `<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="1.5"/><circle cx="19" cy="12" r="1.5"/><circle cx="5" cy="12" r="1.5"/></svg>`;
    qMoreBtn.addEventListener("click", ev => {
      ev.stopPropagation();
      const r = qMoreBtn.getBoundingClientRect();
      openMessageContextMenu(r.left, r.bottom + 4, msg);
    });

    hoverTools.append(qReplyBtn, qFwdBtn, qMoreBtn);
    side.append(hoverTools);

    if (isMine) {
      const readEl = document.createElement("button");
      readEl.type = "button";
      const readCnt = msg.readByCount || 0;
      const otherCnt = msg.otherMemberCount || 0;
      readEl.className = `chat-msg-read ${readCnt > 0 ? "is-read" : ""} ${readersPopMsgId === msg.id ? "is-active" : ""}`;
      readEl.dataset.readMsgId = String(msg.id);
      readEl.setAttribute("aria-label", "查看已读未读成员列表");
      readEl.textContent = formatReadReceiptLabel(readCnt, otherCnt);
      readEl.addEventListener("click", ev => {
        ev.stopPropagation();
        openReadersPopover(readEl, msg);
      });
      if (readersPopMsgId === msg.id) {
        readersPopAnchorBtn = readEl;
      }
      side.append(readEl);
    }

    stage.append(bubbleEl, side);
    stack.append(stage);
    row.append(checkEl, avatar, stack);
    nodes.push(row);
    return nodes;
  };

  const renderMessages = (scrollMode = "bottom") => {
    if (!msgListEl || !msgScrollEl) return;
    msgListEl.classList.toggle("is-selecting", selectionMode);
    const prevHeight = msgScrollEl.scrollHeight;
    const prevTop = msgScrollEl.scrollTop;

    msgListEl.innerHTML = "";
    const frag = document.createDocumentFragment();
    messages.forEach((msg, idx) => {
      buildMessageNodes(msg, idx > 0 ? messages[idx - 1] : null).forEach(n => frag.append(n));
    });
    msgListEl.append(frag);

    if (historyLoaderEl) {
      historyLoaderEl.hidden = !hasMoreHistory || messages.length === 0;
    }

    if (scrollMode === "bottom") {
      msgScrollEl.scrollTop = msgScrollEl.scrollHeight;
    } else if (scrollMode === "preserve") {
      msgScrollEl.scrollTop = prevTop + (msgScrollEl.scrollHeight - prevHeight);
    }
  };

  const highlightMessageElement = messageId => {
    const row = msgListEl?.querySelector(`[data-message-id="${messageId}"]`);
    if (!row) return false;
    row.scrollIntoView({ behavior: "smooth", block: "center" });
    row.classList.remove("is-highlighted");
    void row.offsetWidth;
    row.classList.add("is-highlighted");
    return true;
  };

  const jumpToMessage = async (messageId, targetConversationId = null) => {
    if (!messageId) return;
    if (targetConversationId && targetConversationId !== activeConversationId) {
      await selectConversation(targetConversationId, { aroundId: messageId });
      highlightMessageElement(messageId);
      return;
    }
    if (highlightMessageElement(messageId)) return;

    if (!activeConversationId) return;
    try {
      const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages?aroundId=${messageId}&take=40`, { credentials: "same-origin" });
      if (!resp.ok) return;
      const fetched = await resp.json();
      if (Array.isArray(fetched) && fetched.length > 0) {
        messages = fetched;
        hasMoreHistory = true;
        renderMessages("none");
        if (!highlightMessageElement(messageId)) {
          showToast("目标消息已被删除或无法定位");
        }
      }
    } catch {}
  };

  /* ---------------- 5. 引用自动 @、手动 @ 选人与待发送托盘 ---------------- */
  const buildLocalPreview = msg => {
    if (!msg || msg.isRecalled) return "原消息已撤回";
    if (msg.messageType === "forward") {
      const title = msg.forwardBundle?.title || msg.content || "";
      return title ? `[聊天记录] ${title}` : "[聊天记录]";
    }
    const effectiveCode = msg.codeContent || (msg.messageType === "code" ? msg.content : null);
    const effectiveText = (msg.messageType === "code" && !msg.codeContent) ? "" : (msg.content || "").trim();
    const parts = [];
    if (effectiveText) parts.push(effectiveText.slice(0, 46));
    const imgs = (msg.attachments || []).filter(a => a.displayKind === "image");
    const files = (msg.attachments || []).filter(a => a.displayKind !== "image");
    if (imgs.length === 1) parts.push("[图片]");
    else if (imgs.length > 1) parts.push(`[${imgs.length}张图片]`);
    if (files.length >= 1) parts.push(`[文件] ${files[0].fileName}`);
    if (effectiveCode) parts.push(`[代码 · ${msg.codeLanguageLabel || msg.codeLanguage || "代码"}]`);
    return parts.join(" ") || "消息";
  };

  const setReplyTarget = msg => {
    if (!msg || msg.isRecalled) return;
    replyTarget = msg;
    if (replySenderEl) replySenderEl.textContent = `引用 ${msg.senderName}：`;
    if (replyPreviewEl) replyPreviewEl.textContent = buildLocalPreview(msg);
    if (replyBanner) replyBanner.hidden = false;

    // 需求：引用他人消息时自动 @ 消息发送人员
    if (msg.senderId !== currentUser.id && inputBox && msg.senderName) {
      const token = `@${msg.senderName} `;
      if (!inputBox.value.includes(`@${msg.senderName}`)) {
        inputBox.value = `${token}${inputBox.value}`;
      }
      pendingMentionIds.add(msg.senderId);
    }
    inputBox?.focus();
  };

  const clearReplyTarget = () => {
    replyTarget = null;
    if (replyBanner) replyBanner.hidden = true;
  };

  const revokeDraftImageUrls = () => {
    draftImages.forEach(item => {
      if (item.previewUrl?.startsWith("blob:")) {
        try { URL.revokeObjectURL(item.previewUrl); } catch {}
      }
    });
  };

  const clearDraftTray = () => {
    revokeDraftImageUrls();
    draftImages = [];
    draftFiles = [];
    draftCode = null;
    renderDraftTray();
  };

  const renderDraftTray = () => {
    if (!draftTrayEl) return;
    const hasAny = draftImages.length > 0 || draftFiles.length > 0 || Boolean(draftCode);
    draftTrayEl.hidden = !hasAny;
    if (!hasAny) {
      draftTrayEl.innerHTML = "";
      return;
    }

    let html = "";
    draftImages.forEach((img, idx) => {
      html += `
        <div class="chat-draft-img">
          <img src="${escapeHtml(img.previewUrl)}" alt="${escapeHtml(img.name)}" data-draft-img-preview="${idx}" />
          <button type="button" class="chat-draft-rm" data-draft-rm-img="${idx}" aria-label="移除图片">×</button>
        </div>`;
    });

    draftFiles.forEach((f, idx) => {
      html += `
        <div class="chat-draft-chip">
          <span aria-hidden="true">📎</span>
          <span class="chat-draft-chip-label">${escapeHtml(f.name)}</span>
          <button type="button" class="chat-draft-rm" data-draft-rm-file="${idx}" aria-label="移除文件">×</button>
        </div>`;
    });

    if (draftCode) {
      const lineCnt = draftCode.content.split("\n").length;
      html += `
        <div class="chat-draft-chip" data-draft-edit-code>
          <span style="font-family:Consolas,monospace;color:#1d9bf0;font-weight:800;">{ }</span>
          <span class="chat-draft-chip-label">${escapeHtml(draftCode.label)} · ${lineCnt}行</span>
          <button type="button" class="chat-draft-rm" data-draft-rm-code aria-label="移除代码块">×</button>
        </div>`;
    }

    draftTrayEl.innerHTML = html;
  };

  const queueImagesToTray = fileList => {
    Array.from(fileList || []).forEach(file => {
      if (!file.type.startsWith("image/")) return;
      if (draftImages.length >= MAX_DRAFT_IMAGES) {
        showToast(`单条消息最多附带 ${MAX_DRAFT_IMAGES} 张图片`);
        return;
      }
      const name = file.name || `截图_${Date.now()}.png`;
      draftImages.push({ file, name, previewUrl: URL.createObjectURL(file) });
    });
    renderDraftTray();
  };

  const queueFilesToTray = fileList => {
    Array.from(fileList || []).forEach(file => {
      if (draftFiles.length >= MAX_DRAFT_FILES) {
        showToast(`单条消息最多附带 ${MAX_DRAFT_FILES} 个文件`);
        return;
      }
      draftFiles.push({ file, name: file.name || "附件", size: file.size || 0 });
    });
    renderDraftTray();
  };

  /* 分片上传单个 File，返回 uploadId */
  const uploadSingleFileInChunks = async (file, displayKind, indexLabel) => {
    const startResp = await fetch("/api/uploads/sessions", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      credentials: "same-origin",
      body: JSON.stringify({
        fileName: file.name || (displayKind === "image" ? "image.png" : "file.bin"),
        contentType: file.type || "application/octet-stream",
        fileSize: file.size,
        displayKind
      })
    });
    const session = await startResp.json().catch(() => ({}));
    if (!startResp.ok) throw new Error(session?.message || `无法上传 ${file.name}`);

    for (let i = 0; i < session.totalChunks; i++) {
      const start = i * session.chunkSizeBytes;
      const end = Math.min(file.size, start + session.chunkSizeBytes);
      const chunkResp = await fetch(`/api/uploads/${encodeURIComponent(session.uploadId)}/chunks/${i}`, {
        method: "PUT",
        credentials: "same-origin",
        body: file.slice(start, end)
      });
      if (!chunkResp.ok) {
        const err = await chunkResp.json().catch(() => ({}));
        throw new Error(err?.message || `${file.name} 分片上传失败`);
      }
      const pct = Math.round(((i + 1) / session.totalChunks) * 100);
      if (progressEl) progressEl.textContent = `正在上传 ${indexLabel} ${file.name} (${pct}%)…`;
    }

    const completeResp = await fetch(`/api/uploads/${encodeURIComponent(session.uploadId)}/complete`, {
      method: "POST",
      credentials: "same-origin"
    });
    if (!completeResp.ok) {
      const err = await completeResp.json().catch(() => ({}));
      throw new Error(err?.message || `${file.name} 合并失败`);
    }

    return session.uploadId;
  };

  const sendCurrentMessage = async () => {
    if (isSending || !activeConversationId) return;
    const text = (inputBox?.value || "").trim();
    const hasImages = draftImages.length > 0;
    const hasFiles = draftFiles.length > 0;
    const hasCode = Boolean(draftCode?.content?.trim());

    if (!text && !hasImages && !hasFiles && !hasCode) return;

    isSending = true;
    if (sendBtn) sendBtn.disabled = true;
    try {
      const imageUploadIds = [];
      const fileUploadIds = [];
      const totalUploads = draftImages.length + draftFiles.length;
      let currentIdx = 0;

      for (const item of draftImages) {
        currentIdx++;
        const uid = await uploadSingleFileInChunks(item.file, "image", `[${currentIdx}/${totalUploads}]`);
        imageUploadIds.push(uid);
      }
      for (const item of draftFiles) {
        currentIdx++;
        const uid = await uploadSingleFileInChunks(item.file, "file", `[${currentIdx}/${totalUploads}]`);
        fileUploadIds.push(uid);
      }

      if (progressEl && totalUploads > 0) progressEl.textContent = "正在发送消息…";

      const kindCount = (text ? 1 : 0) + (hasCode ? 1 : 0) + (hasImages ? 1 : 0) + (hasFiles ? 1 : 0);
      const messageType = kindCount > 1 || imageUploadIds.length > 1 || fileUploadIds.length > 1
        ? "mixed"
        : hasCode ? "code"
        : hasImages ? "image"
        : hasFiles ? "file"
        : "text";

      const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({
          messageType,
          content: text,
          codeContent: hasCode ? draftCode.content : null,
          codeLanguage: hasCode ? draftCode.language : null,
          replyToMessageId: replyTarget?.id || null,
          imageUploadIds,
          fileUploadIds,
          mentionedUserIds: Array.from(pendingMentionIds),
          isMentionAll: pendingMentionAll || text.includes("@所有人")
        })
      });
      const saved = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        throw new Error(saved?.message || "发送失败，请稍后重试");
      }

      if (inputBox) inputBox.value = "";
      pendingMentionIds.clear();
      pendingMentionAll = false;
      clearReplyTarget();
      clearDraftTray();
      if (progressEl) progressEl.textContent = "";
      appendOrReplaceMessage(saved);
      await refreshConversations();
    } catch (err) {
      if (progressEl) progressEl.textContent = "";
      showToast(err.message || "消息发送失败");
    } finally {
      isSending = false;
      if (sendBtn) sendBtn.disabled = false;
      inputBox?.focus();
    }
  };

  /* ---------------- 6. 群聊 @ 成员选择浮层 ---------------- */
  const ensureGroupMembersLoaded = async convId => {
    if (groupMembersCache.has(convId)) return groupMembersCache.get(convId);
    try {
      const resp = await fetch(`/api/chat/conversations/${convId}/members`, { credentials: "same-origin" });
      if (resp.ok) {
        const list = await resp.json();
        groupMembersCache.set(convId, list);
        if (convId === activeConversationId && msgListEl) {
          const onlineMap = new Map(list.map(m => [m.userId, Boolean(m.isOnline)]));
          msgListEl.querySelectorAll(".chat-msg-avatar[data-user-card-uid]").forEach(av => {
            const uid = Number(av.dataset.userCardUid);
            const dot = av.querySelector(".chat-msg-online-dot");
            if (dot && onlineMap.has(uid)) {
              dot.classList.toggle("is-online", uid === currentUser.id || onlineMap.get(uid));
            }
          });
        }
        return list;
      }
    } catch {}
    return [];
  };

  const getMentionOptions = () => {
    const conv = getActiveConversation();
    if (!conv || conv.type !== "group") return [];
    const members = groupMembersCache.get(conv.id) || [];
    const q = (mentionFilter || "").trim().toLowerCase();
    const opts = [];
    if (!q || "所有人all".includes(q)) {
      opts.push({
        id: "all",
        displayName: "所有人",
        sub: `提醒群内其余 ${Math.max(0, conv.memberCount - 1)} 名成员`,
        initial: "@",
        avatarHue: 204
      });
    }
    members.forEach(m => {
      if (m.userId === currentUser.id) return;
      if (!q || `${m.displayName} ${m.userName}`.toLowerCase().includes(q)) {
        opts.push({
          id: m.userId,
          displayName: m.displayName,
          sub: `工号 ${m.userName} · ${m.isOnline ? "在线" : "离线"}`,
          initial: m.initial,
          avatarHue: m.avatarHue
        });
      }
    });
    return opts;
  };

  const renderMentionPopover = () => {
    if (!mentionPopEl) return;
    const opts = getMentionOptions();
    if (!mentionPickerOpen || opts.length === 0) {
      mentionPopEl.hidden = true;
      return;
    }
    mentionActiveIdx = Math.min(mentionActiveIdx, opts.length - 1);
    mentionPopEl.innerHTML = opts.map((opt, idx) => `
      <button type="button" class="chat-mention-opt ${idx === mentionActiveIdx ? "active" : ""}" data-mention-idx="${idx}">
        <span class="chat-conv-avatar" style="width:26px;height:26px;font-size:11.5px;${avatarStyle(opt.avatarHue)}">${escapeHtml(opt.initial)}</span>
        <span class="chat-mention-opt-copy">
          <strong>${escapeHtml(opt.displayName)}</strong>
          <span>${escapeHtml(opt.sub)}</span>
        </span>
      </button>`).join("");
    mentionPopEl.hidden = false;

    mentionPopEl.querySelectorAll("[data-mention-idx]").forEach(btn => {
      btn.addEventListener("click", () => applyMentionPick(opts[Number(btn.dataset.mentionIdx)]));
    });
  };

  const applyMentionPick = opt => {
    if (!opt || !inputBox) return;
    const val = inputBox.value;
    const pos = inputBox.selectionStart ?? val.length;
    const start = mentionTriggerPos >= 0 ? mentionTriggerPos : pos;
    const inserted = `@${opt.displayName} `;
    inputBox.value = `${val.slice(0, start)}${inserted}${val.slice(pos)}`;
    const nextCursor = start + inserted.length;
    inputBox.setSelectionRange(nextCursor, nextCursor);

    if (opt.id === "all") pendingMentionAll = true;
    else pendingMentionIds.add(Number(opt.id));

    mentionPickerOpen = false;
    mentionTriggerPos = -1;
    if (mentionPopEl) mentionPopEl.hidden = true;
    inputBox.focus();
  };

  /* ---------------- 7. 会话切换、消息撤回、单向删除与已读 ---------------- */
  const refreshConversations = async () => {
    try {
      const resp = await fetch("/api/chat/conversations", { credentials: "same-origin" });
      if (!resp.ok) return;
      conversations = await resp.json();
      renderConversationList();
      renderThreadHeader();
      await syncGlobalUnreadBadge();
    } catch {}
  };

  const markActiveRead = async (upToId = null, clearMentions = false) => {
    if (!activeConversationId) return;
    const conv = getActiveConversation();
    if (conv) {
      conv.unreadCount = 0;
      conv.manualUnread = false;
      if (clearMentions) {
        conv.unreadMentionCount = 0;
        conv.unreadMentionMessageIds = [];
      }
      renderConversationList();
      renderMentionFloatPill();
    }

    try {
      await fetch(`/api/chat/conversations/${activeConversationId}/read`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ upToMessageId: upToId || null, clearMentions })
      });
      await syncGlobalUnreadBadge();
    } catch {}
  };

  const selectConversation = async (convId, opts = {}) => {
    activeConversationId = convId;
    exitSelectionMode();
    clearReplyTarget();
    closeAllPopovers();
    closeCodeEditorPanel();
    closeInfoDrawer();
    if (inSearchBar) inSearchBar.hidden = true;
    inSearchToggleBtn?.classList.remove("active");
    workspace?.classList.add("is-detail-open");
    renderConversationList();
    renderThreadHeader();

    const conv = getActiveConversation();
    if (conv?.type === "group") {
      ensureGroupMembersLoaded(convId);
    }

    try {
      const query = opts.aroundId ? `aroundId=${opts.aroundId}&take=40` : "take=40";
      const resp = await fetch(`/api/chat/conversations/${convId}/messages?${query}`, { credentials: "same-origin" });
      if (!resp.ok) return;
      messages = await resp.json();
      hasMoreHistory = messages.length >= 40 || Boolean(opts.aroundId);
      renderMessages(opts.aroundId ? "none" : "bottom");
      const lastId = messages.length > 0 ? messages[messages.length - 1].id : null;
      await markActiveRead(lastId, false);
    } catch {}
  };

  const loadOlderMessages = async () => {
    if (!activeConversationId || loadingHistory || !hasMoreHistory || messages.length === 0) return;
    loadingHistory = true;
    if (loadMoreBtn) loadMoreBtn.textContent = "加载中…";
    try {
      const oldestId = messages[0].id;
      const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages?beforeId=${oldestId}&take=40`, { credentials: "same-origin" });
      if (!resp.ok) return;
      const older = await resp.json();
      hasMoreHistory = Array.isArray(older) && older.length >= 40;
      if (Array.isArray(older) && older.length > 0) {
        const existingIds = new Set(messages.map(m => m.id));
        const uniqueOlder = older.filter(m => !existingIds.has(m.id));
        messages = [...uniqueOlder, ...messages];
        renderMessages("preserve");
      } else {
        renderMessages("none");
      }
    } finally {
      loadingHistory = false;
      if (loadMoreBtn) loadMoreBtn.textContent = "加载更早消息";
    }
  };

  const appendOrReplaceMessage = incoming => {
    if (!incoming || incoming.conversationId !== activeConversationId) return;
    const idx = messages.findIndex(m => m.id === incoming.id);
    const nearBottom = msgScrollEl ? (msgScrollEl.scrollHeight - msgScrollEl.scrollTop - msgScrollEl.clientHeight) < 120 : true;
    if (idx >= 0) {
      messages[idx] = incoming;
      renderMessages("none");
    } else {
      messages.push(incoming);
      renderMessages(nearBottom || incoming.senderId === currentUser.id ? "bottom" : "none");
    }
  };

  const recallMessage = async messageId => {
    try {
      const localMsg = messages.find(m => m.id === messageId);
      const localText = localMsg?.content || "";
      const resp = await fetch(`/api/chat/messages/${messageId}/recall`, {
        method: "POST",
        credentials: "same-origin"
      });
      const data = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        showToast(data?.message || "撤回失败");
        return;
      }
      const savedText = data?.recalledText || localText;
      if (savedText) {
        recalledTextCache.set(messageId, savedText);
      }
      if (localMsg) {
        localMsg.isRecalled = true;
        localMsg.content = "";
        localMsg.codeContent = null;
        localMsg.attachments = [];
        renderMessages("none");
      }
      await refreshConversations();
      showToast("已撤回一条消息");
    } catch {}
  };

  const deleteMessageForMe = messageId => {
    openConfirm("删除这条消息？", "删除后该消息将仅对你隐藏，群内或对话中的其他成员仍可查看。", async () => {
      try {
        const resp = await fetch(`/api/chat/messages/${messageId}`, {
          method: "DELETE",
          credentials: "same-origin"
        });
        if (!resp.ok) {
          const err = await resp.json().catch(() => ({}));
          showToast(err?.message || "删除消息失败");
          return;
        }
        messages = messages.filter(m => m.id !== messageId);
        renderMessages("none");
        await refreshConversations();
        showToast("已删除该消息");
      } catch {}
    }, { okLabel: "确认删除" });
  };

  /* ---------------- 8. 统一自定义右键菜单（会话 + 消息气泡） ---------------- */
  const showContextMenu = (clientX, clientY, items) => {
    if (!ctxMenuEl || !items.length) return;
    ctxMenuEl.innerHTML = items.map((it, idx) => {
      if (it.sep) return `<div class="chat-ctx-sep"></div>`;
      return `<button type="button" class="chat-ctx-item ${it.danger ? "is-danger" : ""}" data-ctx-idx="${idx}">${it.icon || ""}<span>${escapeHtml(it.label)}</span></button>`;
    }).join("");
    ctxMenuEl.hidden = false;

    const rect = ctxMenuEl.getBoundingClientRect();
    const left = Math.min(clientX, window.innerWidth - rect.width - 10);
    const top = Math.min(clientY, window.innerHeight - rect.height - 10);
    ctxMenuEl.style.left = `${Math.max(8, left)}px`;
    ctxMenuEl.style.top = `${Math.max(8, top)}px`;

    ctxMenuEl.querySelectorAll("[data-ctx-idx]").forEach(btn => {
      btn.addEventListener("click", () => {
        const handler = items[Number(btn.dataset.ctxIdx)]?.onClick;
        ctxMenuEl.hidden = true;
        handler?.();
      });
    });
  };

  const toggleConversationFlag = async (convId, endpoint, enabled, toastMsg) => {
    try {
      const resp = await fetch(`/api/chat/conversations/${convId}/${endpoint}`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ enabled })
      });
      if (resp.ok) {
        await refreshConversations();
        if (isInfoDrawerOpen() && convId === activeConversationId) {
          await openInfoDrawer(drawerView);
        }
        if (toastMsg) showToast(toastMsg);
      }
    } catch {}
  };

  const openConversationContextMenu = (ev, convId) => {
    ev.preventDefault();
    const conv = conversations.find(c => c.id === convId);
    if (!conv) return;
    const hasUnread = (conv.unreadCount || 0) > 0 || conv.manualUnread || (conv.unreadMentionCount || 0) > 0;

    const items = [
      {
        label: hasUnread ? "标记为已读" : "标记为未读",
        icon: `<svg viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg>`,
        onClick: async () => {
          if (hasUnread) {
            await fetch(`/api/chat/conversations/${conv.id}/read`, {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              credentials: "same-origin",
              body: JSON.stringify({ upToMessageId: null, clearMentions: true })
            });
            await refreshConversations();
            showToast("已标记为已读");
          } else {
            await toggleConversationFlag(conv.id, "unread", true, "已标记为未读");
          }
        }
      },
      {
        label: conv.isPinned ? "取消置顶" : "置顶会话",
        icon: `<svg viewBox="0 0 24 24"><path d="M9 4v6l-2 4v2h5v5l1 1 1-1v-5h5v-2l-2-4V4H9z"/></svg>`,
        onClick: () => toggleConversationFlag(conv.id, "pin", !conv.isPinned, conv.isPinned ? "已取消置顶" : "已置顶该会话")
      },
      {
        label: conv.isMuted ? "取消免打扰" : "消息免打扰",
        icon: `<svg viewBox="0 0 24 24"><path d="M18 8a6 6 0 0 0-9.33-5"/><path d="M6.26 6.26A5.86 5.86 0 0 0 6 8c0 7-3 9-3 9h14"/><line x1="1" y1="1" x2="23" y2="23"/></svg>`,
        onClick: () => toggleConversationFlag(conv.id, "mute", !conv.isMuted, conv.isMuted ? "已关闭免打扰" : "已开启免打扰（被 @ 仍提醒）")
      },
      {
        label: "查看会话详情",
        icon: `<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9"/><line x1="12" y1="16" x2="12" y2="12"/><line x1="12" y1="8" x2="12.01" y2="8"/></svg>`,
        onClick: async () => {
          if (activeConversationId !== conv.id) await selectConversation(conv.id);
          await openInfoDrawer("main");
        }
      },
      { sep: true }
    ];

    if (conv.type === "group") {
      items.push({
        label: "退出群聊",
        danger: true,
        icon: `<svg viewBox="0 0 24 24"><path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/></svg>`,
        onClick: () => promptLeaveGroup(conv)
      });
    }

    items.push({
      label: "删除会话",
      danger: true,
      icon: `<svg viewBox="0 0 24 24"><path d="M5 7h14"/><path d="M10 11v6"/><path d="M14 11v6"/><path d="M8 7l.6 12h6.8L16 7"/><path d="M9 7V5h6v2"/></svg>`,
      onClick: () => {
        openConfirm(`删除会话「${conv.title}」？`, "删除后仅从你的会话列表中隐藏，收到新消息或重新发起私聊时将自动恢复。", async () => {
          const resp = await fetch(`/api/chat/conversations/${conv.id}/hide`, { method: "POST", credentials: "same-origin" });
          if (resp.ok) {
            if (activeConversationId === conv.id) {
              activeConversationId = null;
              messages = [];
            }
            await refreshConversations();
            if (!activeConversationId && conversations.length > 0) {
              await selectConversation(conversations[0].id);
            } else {
              renderThreadHeader();
            }
            showToast("会话已隐藏");
          }
        }, { okLabel: "删除会话" });
      }
    });

    showContextMenu(ev.clientX, ev.clientY, items);
  };

  const openMessageContextMenu = (clientX, clientY, msg) => {
    if (selectionMode || !msg || msg.messageType === "system") return;
    const items = [];
    const isForwardMsg = msg.messageType === "forward";
    const effectiveCode = msg.codeContent || (msg.messageType === "code" ? msg.content : null);
    const effectiveText = (isForwardMsg || (msg.messageType === "code" && !msg.codeContent)) ? "" : (msg.content || "");
    const images = (msg.attachments || []).filter(a => a.displayKind === "image");
    const files = (msg.attachments || []).filter(a => a.displayKind !== "image");

    if (!msg.isRecalled) {
      if (isForwardMsg && msg.forwardBundle?.bundleId) {
        items.push({
          label: "查看聊天记录",
          icon: `<svg viewBox="0 0 24 24"><rect x="4" y="4" width="16" height="16" rx="2"/><path d="M8 9h8M8 13h8M8 17h5"/></svg>`,
          onClick: () => openForwardBundleModal(msg.forwardBundle.bundleId)
        });
      }

      items.push({
        label: "引用回复",
        icon: `<svg viewBox="0 0 24 24"><path d="M17 6H3"/><path d="M21 12H8"/><path d="M21 18H8"/><path d="M3 12v6"/></svg>`,
        onClick: () => setReplyTarget(msg)
      });

      items.push({
        label: "转发",
        icon: `<svg viewBox="0 0 24 24"><path d="M22 2 11 13"/><path d="M22 2 15 22 11 13 2 9 22 2Z"/></svg>`,
        onClick: () => openForwardModal("separate", [msg.id])
      });

      items.push({
        label: "多选消息",
        icon: `<svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="16" rx="3"/><polyline points="8.5 12 11 14.5 15.5 9.5"/></svg>`,
        onClick: () => enterSelectionMode(msg.id)
      });

      if (effectiveText.trim()) {
        items.push({
          label: "复制文本",
          icon: `<svg viewBox="0 0 24 24"><rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg>`,
          onClick: async () => {
            try { await navigator.clipboard.writeText(effectiveText); showToast("文本已复制"); } catch {}
          }
        });
      }

      if (effectiveCode?.trim()) {
        items.push({
          label: "复制代码",
          icon: `<svg viewBox="0 0 24 24"><polyline points="16 18 22 12 16 6"/><polyline points="8 6 2 12 8 18"/></svg>`,
          onClick: async () => {
            try { await navigator.clipboard.writeText(effectiveCode); showToast("代码已复制"); } catch {}
          }
        });
      }

      if (images.length > 0) {
        items.push({
          label: "查看大图",
          icon: `<svg viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="3"/><circle cx="8.5" cy="10" r="1.5"/></svg>`,
          onClick: () => openSessionImageLightbox(images[0].previewUrl)
        });
      }

      if (files.length > 0) {
        items.push({
          label: "下载文件",
          icon: `<svg viewBox="0 0 24 24"><path d="M12 3v12"/><path d="m7 10 5 5 5-5"/><path d="M5 21h14"/></svg>`,
          onClick: () => { window.location.href = files[0].downloadUrl; }
        });
      }

      if (canStillRecall(msg)) {
        items.push({ sep: true });
        items.push({
          label: "撤回",
          danger: true,
          icon: `<svg viewBox="0 0 24 24"><path d="M3 7v6h6"/><path d="M21 17a9 9 0 0 0-9-9 9 9 0 0 0-6 2.3L3 13"/></svg>`,
          onClick: () => recallMessage(msg.id)
        });
      }
    }

    if (items.length > 0 && !items[items.length - 1].sep && !canStillRecall(msg)) {
      items.push({ sep: true });
    }
    items.push({
      label: "删除",
      danger: true,
      icon: `<svg viewBox="0 0 24 24"><path d="M5 7h14"/><path d="M10 11v6"/><path d="M14 11v6"/><path d="M8 7l.6 12h6.8L16 7"/></svg>`,
      onClick: () => deleteMessageForMe(msg.id)
    });

    showContextMenu(clientX, clientY, items);
  };

  /* ---------------- 8.5 消息多选模式、双栏转发目标选择器与居中「聊天记录」阅读弹窗 ---------------- */
  const isSelectableMessage = msg => Boolean(msg && !msg.isRecalled && msg.messageType !== "system");

  const syncSelectionBarUI = () => {
    if (composerEl) composerEl.hidden = selectionMode;
    if (selectBarEl) selectBarEl.hidden = !selectionMode;
    msgListEl?.classList.toggle("is-selecting", selectionMode);

    const cnt = selectedMessageIds.size;
    if (selectCountEl) selectCountEl.textContent = `已选 ${cnt} / ${MAX_SELECT_MESSAGES} 条`;
    if (selectClearBtn) selectClearBtn.hidden = cnt === 0;
    if (actMergeBtn) actMergeBtn.disabled = cnt === 0;
    if (actSeparateBtn) actSeparateBtn.disabled = cnt === 0;
    if (actBatchDeleteBtn) actBatchDeleteBtn.disabled = cnt === 0;
  };

  const enterSelectionMode = initialMsgId => {
    closeAllPopovers();
    closeCodeEditorPanel();
    selectionMode = true;
    selectedMessageIds.clear();
    if (initialMsgId) {
      const target = messages.find(m => m.id === initialMsgId);
      if (isSelectableMessage(target)) {
        selectedMessageIds.add(initialMsgId);
      }
    }
    msgListEl?.querySelectorAll(".chat-msg-row[data-message-id]").forEach(row => {
      const mid = Number(row.dataset.messageId);
      row.classList.toggle("is-selected", selectedMessageIds.has(mid));
    });
    syncSelectionBarUI();
  };

  const exitSelectionMode = () => {
    if (!selectionMode && selectedMessageIds.size === 0) return;
    selectionMode = false;
    selectedMessageIds.clear();
    msgListEl?.querySelectorAll(".chat-msg-row.is-selected").forEach(row => row.classList.remove("is-selected"));
    syncSelectionBarUI();
  };

  const toggleMessageSelection = msgId => {
    if (!selectionMode || !msgId) return;
    const msg = messages.find(m => m.id === msgId);
    if (!isSelectableMessage(msg)) return;

    if (selectedMessageIds.has(msgId)) {
      selectedMessageIds.delete(msgId);
    } else {
      if (selectedMessageIds.size >= MAX_SELECT_MESSAGES) {
        showToast(`单次最多选择 ${MAX_SELECT_MESSAGES} 条消息`);
        return;
      }
      selectedMessageIds.add(msgId);
    }

    const row = msgListEl?.querySelector(`.chat-msg-row[data-message-id="${msgId}"]`);
    row?.classList.toggle("is-selected", selectedMessageIds.has(msgId));
    syncSelectionBarUI();
  };

  const batchDeleteSelectedMessages = () => {
    if (!activeConversationId || selectedMessageIds.size === 0) return;
    const ids = Array.from(selectedMessageIds);
    openConfirm(
      `确认删除选中的 ${ids.length} 条消息？`,
      "删除后仅从你自己的聊天记录中隐藏，不影响对方或群内其他成员查看。",
      async () => {
        try {
          const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages/delete-batch`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            credentials: "same-origin",
            body: JSON.stringify({ messageIds: ids })
          });
          if (!resp.ok) {
            const err = await resp.json().catch(() => ({}));
            showToast(err?.message || "批量删除消息失败");
            return;
          }
          const delSet = new Set(ids);
          messages = messages.filter(m => !delSet.has(m.id));
          exitSelectionMode();
          renderMessages("none");
          await refreshConversations();
          showToast(`已删除 ${ids.length} 条消息`);
        } catch {}
      },
      { okLabel: "确认删除" }
    );
  };

  /* 双栏穿梭转发目标选择弹窗 */
  const renderForwardModalLists = () => {
    if (!fwdLeftEl || !fwdRightEl) return;
    const kw = (fwdSearchInput?.value || "").trim().toLowerCase();

    // 收集已有私聊对应的联系人 ID，避免同一同事在“最近会话”与“更多联系人”中重复出现
    const directPeerIds = new Set();
    conversations.forEach(c => {
      if (c.type === "direct" && c.peerUserId) directPeerIds.add(c.peerUserId);
    });

    const convCandidates = conversations.filter(c => {
      if (!kw) return true;
      return `${c.title || ""} ${c.peerUserName || ""}`.toLowerCase().includes(kw);
    });
    const contactCandidates = contacts.filter(u => {
      if (directPeerIds.has(u.id)) return false;
      if (!kw) return true;
      return `${u.displayName || ""} ${u.userName || ""}`.toLowerCase().includes(kw);
    });

    let leftHtml = "";
    if (convCandidates.length > 0) {
      leftHtml += `<div class="chat-fwd-group-label">最近会话</div>` + convCandidates.map(c => {
        const key = `conv:${c.id}`;
        const checked = fwdPickedTargets.has(key);
        const isGrp = c.type === "group";
        const sub = isGrp ? `群聊 · ${c.memberCount} 人` : `私聊${c.peerUserName ? ` · 工号 ${c.peerUserName}` : ""}`;
        return `
          <label class="chat-contact-row">
            <span class="chat-contact-left">
              <span class="chat-avatar-wrap">
                <span class="chat-conv-avatar ${isGrp ? "is-group" : ""}" style="width:34px;height:34px;font-size:13px;${avatarStyle(c.avatarHue)}">${escapeHtml(c.initial)}</span>
                ${!isGrp ? `<span class="chat-online-dot ${c.isOnline ? "is-online" : ""}"></span>` : ""}
              </span>
              <span class="chat-contact-copy">
                <strong>${escapeHtml(c.title)}</strong>
                <em>${escapeHtml(sub)}</em>
              </span>
            </span>
            <input type="checkbox"
                   data-fwd-pick-key="${key}"
                   data-fwd-kind="conv"
                   data-fwd-id="${c.id}"
                   data-fwd-title="${escapeHtml(c.title)}"
                   data-fwd-initial="${escapeHtml(c.initial)}"
                   data-fwd-hue="${c.avatarHue || 204}"
                   data-fwd-convtype="${isGrp ? "group" : "direct"}"
                   ${checked ? "checked" : ""} />
          </label>`;
      }).join("");
    }

    if (contactCandidates.length > 0) {
      leftHtml += `<div class="chat-fwd-group-label">更多联系人</div>` + contactCandidates.map(u => {
        const key = `user:${u.id}`;
        const checked = fwdPickedTargets.has(key);
        return `
          <label class="chat-contact-row">
            <span class="chat-contact-left">
              <span class="chat-avatar-wrap">
                <span class="chat-conv-avatar" style="width:34px;height:34px;font-size:13px;${avatarStyle(u.avatarHue)}">${escapeHtml(u.initial)}</span>
                <span class="chat-online-dot ${u.isOnline ? "is-online" : ""}"></span>
              </span>
              <span class="chat-contact-copy">
                <strong>${escapeHtml(u.displayName)}</strong>
                <em>工号 ${escapeHtml(u.userName)} · ${u.isOnline ? "在线" : "离线"}</em>
              </span>
            </span>
            <input type="checkbox"
                   data-fwd-pick-key="${key}"
                   data-fwd-kind="user"
                   data-fwd-id="${u.id}"
                   data-fwd-title="${escapeHtml(u.displayName)}"
                   data-fwd-initial="${escapeHtml(u.initial)}"
                   data-fwd-hue="${u.avatarHue || 204}"
                   data-fwd-convtype="direct"
                   ${checked ? "checked" : ""} />
          </label>`;
      }).join("");
    }

    fwdLeftEl.innerHTML = leftHtml || `<div class="chat-search-empty">未找到匹配的会话或联系人</div>`;

    const pickedList = Array.from(fwdPickedTargets.values());
    if (fwdCountEl) fwdCountEl.textContent = `已选目标 (${pickedList.length}/${MAX_FORWARD_TARGETS})`;
    if (fwdClearBtn) fwdClearBtn.hidden = pickedList.length === 0;
    fwdRightEl.innerHTML = pickedList.length > 0
      ? pickedList.map(t => `
          <div class="chat-picked-row">
            <span class="chat-contact-left">
              <span class="chat-conv-avatar ${t.convType === "group" ? "is-group" : ""}" style="width:26px;height:26px;font-size:11px;${avatarStyle(t.avatarHue)}">${escapeHtml(t.initial)}</span>
              <strong style="font-size:12.5px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${escapeHtml(t.title)}</strong>
            </span>
            <button type="button" class="chat-picked-rm" data-fwd-unpick="${escapeHtml(t.key)}" aria-label="移除目标">×</button>
          </div>`).join("")
      : `<div class="chat-search-empty">请在左侧勾选要转发的群聊或联系人</div>`;

    if (fwdSubmitBtn) {
      fwdSubmitBtn.disabled = isForwardSubmitting || pickedList.length === 0;
      fwdSubmitBtn.textContent = isForwardSubmitting
        ? "发送中…"
        : (pickedList.length > 0 ? `发送 (${pickedList.length})` : "发送");
    }
  };

  const openForwardModal = (mode, rawIds) => {
    if (!fwdModal || !activeConversationId) return;
    const validMsgs = messages
      .filter(m => rawIds.includes(m.id) && isSelectableMessage(m))
      .sort((a, b) => a.id - b.id);
    if (validMsgs.length === 0) {
      showToast("所选消息不可转发");
      return;
    }

    closeAllPopovers();
    fwdMode = mode === "separate" ? "separate" : "merged";
    fwdMessageIds = validMsgs.map(m => m.id);
    fwdPickedTargets.clear();
    isForwardSubmitting = false;

    if (fwdSearchInput) fwdSearchInput.value = "";
    if (fwdCommentInput) fwdCommentInput.value = "";
    if (fwdTitleEl) {
      fwdTitleEl.textContent = fwdMode === "merged"
        ? "合并转发"
        : (validMsgs.length === 1 ? "转发消息" : "逐条转发");
    }

    const conv = getActiveConversation();
    if (fwdSummaryEl) {
      let imgTotal = 0;
      let fileTotal = 0;
      validMsgs.forEach(m => {
        (m.attachments || []).forEach(a => {
          if (a.displayKind === "image") imgTotal++;
          else fileTotal++;
        });
      });
      const extra = [fileTotal > 0 ? `${fileTotal} 个文件` : "", imgTotal > 0 ? `${imgTotal} 张图片` : ""].filter(Boolean).join("、");

      if (fwdMode === "merged") {
        const bundleName = conv?.type === "group"
          ? `「${conv.title}」的聊天记录`
          : `${currentUser.displayName}与${conv?.title || "对方"}的聊天记录`;
        fwdSummaryEl.innerHTML = `<strong>[合并转发]</strong>${escapeHtml(bundleName)}（共 ${validMsgs.length} 条${extra ? `，含 ${extra}` : ""}）`;
      } else if (validMsgs.length === 1) {
        fwdSummaryEl.innerHTML = `<strong>[转发]</strong>${escapeHtml(buildLocalPreview(validMsgs[0]))}`;
      } else {
        fwdSummaryEl.innerHTML = `<strong>[逐条转发]</strong>共 ${validMsgs.length} 条消息（将按时间顺序逐条发送${extra ? `，含 ${extra}` : ""}）`;
      }
    }

    renderForwardModalLists();
    fwdModal.hidden = false;
    setTimeout(() => fwdSearchInput?.focus(), 20);
  };

  const closeForwardModal = () => {
    if (fwdModal) fwdModal.hidden = true;
    isForwardSubmitting = false;
  };

  const submitForwardMessages = async () => {
    if (isForwardSubmitting || !activeConversationId || fwdMessageIds.length === 0 || fwdPickedTargets.size === 0) return;
    isForwardSubmitting = true;
    renderForwardModalLists();

    const targetConversationIds = [];
    const targetUserIds = [];
    fwdPickedTargets.forEach(t => {
      if (t.kind === "conv") targetConversationIds.push(t.id);
      else if (t.kind === "user") targetUserIds.push(t.id);
    });

    try {
      const resp = await fetch("/api/chat/messages/forward", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({
          sourceConversationId: activeConversationId,
          messageIds: fwdMessageIds,
          mode: fwdMode,
          targetConversationIds,
          targetUserIds,
          comment: fwdCommentInput?.value || ""
        })
      });
      const data = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        isForwardSubmitting = false;
        renderForwardModalLists();
        showToast(data?.message || "转发失败");
        return;
      }

      // 若转发目标包含当前打开的会话，本地立即合入避免等待重拉
      if (Array.isArray(data?.targets)) {
        const selfTarget = data.targets.find(t => t.conversationId === activeConversationId);
        if (selfTarget && Array.isArray(selfTarget.messages)) {
          selfTarget.messages.forEach(appendOrReplaceMessage);
        }
      }

      closeForwardModal();
      exitSelectionMode();
      await refreshConversations();
      showToast(`已转发至 ${data?.targetCount || fwdPickedTargets.size} 个会话`);
    } catch {
      isForwardSubmitting = false;
      renderForwardModalLists();
      showToast("网络异常，转发未成功");
    }
  };

  /* 居中「聊天记录」合并转发详情阅读器（支持多图灯箱、文件下载、代码高亮复制与嵌套钻取） */
  const closeBundleModal = () => {
    if (bundleModal) bundleModal.hidden = true;
    bundleNavStack = [];
  };

  const renderBundleDetailView = (detail, animDir = "") => {
    if (!bundleBodyEl || !detail) return;
    if (bundleBackBtn) bundleBackBtn.hidden = bundleNavStack.length <= 1;
    if (bundleTitleEl) bundleTitleEl.textContent = detail.title || "聊天记录";
    if (bundleSubEl) {
      const layerNote = bundleNavStack.length > 1 ? ` · 第 ${bundleNavStack.length} 层嵌套` : "";
      bundleSubEl.textContent = `共 ${detail.itemCount || (detail.items?.length || 0)} 条消息${layerNote}`;
    }

    const items = Array.isArray(detail.items) ? detail.items : [];
    // 聚合当前层所有图片供灯箱左右翻页浏览
    const bundleGallery = [];
    items.forEach(it => {
      (it.attachments || []).filter(a => a.displayKind === "image").forEach(a => {
        bundleGallery.push({ src: a.previewUrl, name: a.fileName, downloadUrl: a.downloadUrl });
      });
    });

    bundleBodyEl.innerHTML = "";
    if (items.length === 0) {
      bundleBodyEl.innerHTML = `<div class="chat-search-empty">该聊天记录合集暂无内容</div>`;
      return;
    }

    const frag = document.createDocumentFragment();
    items.forEach(it => {
      const row = document.createElement("div");
      row.className = "chat-bundle-item";

      const av = document.createElement("span");
      av.className = "chat-conv-avatar chat-bundle-item-avatar";
      av.setAttribute("style", avatarStyle(it.senderAvatarHue));
      av.textContent = it.senderInitial || "?";

      const main = document.createElement("div");
      main.className = "chat-bundle-item-main";

      const head = document.createElement("div");
      head.className = "chat-bundle-item-head";
      head.innerHTML = `<strong>${escapeHtml(it.senderName)}</strong><span>${escapeHtml(formatFullDateTime(it.originalCreatedAt))}</span>`;
      main.append(head);

      // 嵌套合并转发子卡片
      if (it.messageType === "forward" && it.nestedForward?.bundleId) {
        main.append(buildForwardCardElement(it.nestedForward, () => openForwardBundleModal(it.nestedForward.bundleId, false)));
      } else {
        const text = (it.content || "").trim();
        if (text) {
          main.append(buildHighlightedTextFragment(text));
        }

        const atts = Array.isArray(it.attachments) ? it.attachments : [];
        const imgs = atts.filter(a => a.displayKind === "image");
        const files = atts.filter(a => a.displayKind !== "image");

        if (imgs.length > 0) {
          const grid = document.createElement("div");
          const layoutCls = imgs.length === 1 ? "is-single" : imgs.length === 2 ? "is-two" : "is-multi";
          grid.className = `chat-img-grid ${layoutCls}`;
          imgs.forEach(att => {
            const link = document.createElement("a");
            link.className = "chat-img-card";
            link.href = att.previewUrl;
            link.addEventListener("click", ev => {
              ev.preventDefault();
              const idx = Math.max(0, bundleGallery.findIndex(g => g.src === att.previewUrl));
              if (window.openImageLightbox && bundleGallery.length > 0) {
                window.openImageLightbox(bundleGallery, idx);
              } else {
                window.open(att.previewUrl, "_blank", "noopener");
              }
            });
            const imgEl = document.createElement("img");
            imgEl.src = att.previewUrl;
            imgEl.alt = att.fileName || "图片";
            imgEl.loading = "lazy";
            link.append(imgEl);
            grid.append(link);
          });
          main.append(grid);
        }

        if (files.length > 0) {
          const fileWrap = document.createElement("div");
          fileWrap.className = "chat-file-list";
          files.forEach(att => {
            const card = document.createElement("a");
            card.className = "chat-msg-file-card";
            card.href = att.downloadUrl;
            card.setAttribute("download", att.fileName || "file");
            const meta = fileBadgeMeta(att.fileName);
            card.innerHTML = `
              <span class="chat-file-badge ${meta.cls}">${escapeHtml(meta.label)}</span>
              <span class="chat-file-meta">
                <strong>${escapeHtml(att.fileName)}</strong>
                <span>${escapeHtml(formatBytes(att.fileSize))} · 点击下载</span>
              </span>`;
            fileWrap.append(card);
          });
          main.append(fileWrap);
        }

        const code = (it.codeContent || "").trim();
        if (code) {
          const lines = code.replace(/\r\n/g, "\n").split("\n").length;
          const expandKey = `b:${it.id}`;
          const isExpanded = expandedBundleCodeIds.has(expandKey);
          const collapsible = lines > 12;

          const card = document.createElement("div");
          card.className = "chat-msg-code-card";
          const codeHead = document.createElement("div");
          codeHead.className = "chat-msg-code-head";
          const titleSpan = document.createElement("span");
          titleSpan.textContent = `</> ${it.codeLanguageLabel || it.codeLanguage || "代码"} · ${lines} 行`;
          const copyBtn = document.createElement("button");
          copyBtn.type = "button";
          copyBtn.className = "chat-code-copy-btn";
          copyBtn.textContent = "复制代码";
          copyBtn.addEventListener("click", async () => {
            if (window.copyTextWithFeedback) {
              await window.copyTextWithFeedback(copyBtn, it.codeContent);
              return;
            }
            try {
              await navigator.clipboard.writeText(it.codeContent);
              copyBtn.classList.add("is-copied");
              copyBtn.textContent = "✓ 已复制";
              setTimeout(() => {
                copyBtn.classList.remove("is-copied");
                copyBtn.textContent = "复制代码";
              }, 1600);
            } catch {}
          });
          codeHead.append(titleSpan, copyBtn);

          const pre = document.createElement("pre");
          if (collapsible && !isExpanded) pre.classList.add("is-collapsed");
          const codeEl = document.createElement("code");
          if (it.codeLanguage && it.codeLanguage !== "text") {
            codeEl.className = `language-${it.codeLanguage}`;
          }
          codeEl.textContent = it.codeContent;
          if (window.hljs) {
            try {
              if (it.codeLanguage && window.hljs.getLanguage?.(it.codeLanguage)) {
                codeEl.innerHTML = window.hljs.highlight(it.codeContent, { language: it.codeLanguage, ignoreIllegals: true }).value;
              } else {
                codeEl.innerHTML = window.hljs.highlightAuto(it.codeContent).value;
              }
            } catch {}
          }
          pre.append(codeEl);
          card.append(codeHead, pre);

          if (collapsible) {
            const expBtn = document.createElement("button");
            expBtn.type = "button";
            expBtn.className = "chat-code-expand-btn";
            expBtn.textContent = isExpanded ? "收起代码 ▴" : `展开全部 ${lines} 行 ▾`;
            expBtn.addEventListener("click", () => {
              if (expandedBundleCodeIds.has(expandKey)) expandedBundleCodeIds.delete(expandKey);
              else expandedBundleCodeIds.add(expandKey);
              renderBundleDetailView(detail);
            });
            card.append(expBtn);
          }
          main.append(card);
        }
      }

      row.append(av, main);
      frag.append(row);
    });

    bundleBodyEl.append(frag);
    bundleBodyEl.scrollTop = 0;

    if (animDir) {
      bundleBodyEl.classList.remove("is-drilling-in", "is-drilling-back");
      void bundleBodyEl.offsetWidth;
      bundleBodyEl.classList.add(animDir === "back" ? "is-drilling-back" : "is-drilling-in");
    }
  };

  const openForwardBundleModal = async (bundleId, resetStack = true) => {
    if (!bundleModal || !bundleBodyEl || !bundleId) return;
    closeAllPopovers();

    if (resetStack) {
      bundleNavStack = [bundleId];
    } else {
      bundleNavStack.push(bundleId);
    }

    bundleModal.hidden = false;
    const animDir = resetStack ? "" : "in";

    if (bundleDetailCache.has(bundleId)) {
      renderBundleDetailView(bundleDetailCache.get(bundleId), animDir);
      return;
    }

    if (bundleBackBtn) bundleBackBtn.hidden = bundleNavStack.length <= 1;
    if (bundleTitleEl) bundleTitleEl.textContent = "聊天记录";
    if (bundleSubEl) bundleSubEl.textContent = "正在加载记录…";
    bundleBodyEl.innerHTML = `<div class="chat-search-empty">正在加载聊天记录详情…</div>`;

    const seq = ++bundleReqSeq;
    try {
      const resp = await fetch(`/api/chat/forward-bundles/${bundleId}`, { credentials: "same-origin" });
      if (seq !== bundleReqSeq || bundleModal.hidden) return;
      if (!resp.ok) {
        const err = await resp.json().catch(() => ({}));
        bundleBodyEl.innerHTML = `<div class="chat-search-empty">${escapeHtml(err?.message || "无法加载该聊天记录")}</div>`;
        return;
      }
      const detail = await resp.json();
      bundleDetailCache.set(bundleId, detail);
      if (bundleNavStack[bundleNavStack.length - 1] === bundleId) {
        renderBundleDetailView(detail, animDir);
      }
    } catch {
      if (seq === bundleReqSeq) {
        bundleBodyEl.innerHTML = `<div class="chat-search-empty">网络异常，请稍后重试</div>`;
      }
    }
  };

  const popForwardBundleLayer = async () => {
    if (bundleNavStack.length <= 1) return;
    bundleNavStack.pop();
    const prevId = bundleNavStack[bundleNavStack.length - 1];
    if (bundleDetailCache.has(prevId)) {
      renderBundleDetailView(bundleDetailCache.get(prevId), "back");
    } else {
      bundleNavStack.pop();
      await openForwardBundleModal(prevId, false);
    }
  };

  /* ---------------- 9. 进阶群聊成员管理抽屉 & 双栏穿梭弹窗 & 转让/解散 ---------------- */
  const startOrOpenDirectChat = async targetUserId => {
    if (!targetUserId || targetUserId === currentUser.id) return;
    try {
      const resp = await fetch("/api/chat/conversations/direct", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ targetUserId })
      });
      if (resp.ok) {
        const conv = await resp.json();
        await refreshConversations();
        await selectConversation(conv.id);
      }
    } catch {}
  };

  const promptLeaveGroup = async conv => {
    const isOwner = conv.myRole === "owner";
    if (isOwner && conv.memberCount > 1) {
      openConfirm(
        `退出群聊「${conv.title}」？`,
        "你当前是该群群主，直接退出后群主将自动顺延给最早加入的群成员；你也可以先手动指定一位新群主再退出。",
        () => executeLeaveGroup(conv.id),
        {
          okLabel: "直接退出",
          altLabel: "先去转让群主",
          onAlt: async () => {
            if (activeConversationId !== conv.id) await selectConversation(conv.id);
            await openTransferOwnerModal(conv.id);
          }
        }
      );
    } else {
      openConfirm(`退出群聊「${conv.title}」？`, "退出后将不再接收该群聊消息。", () => executeLeaveGroup(conv.id), { okLabel: "退出群聊" });
    }
  };

  const executeLeaveGroup = async convId => {
    const resp = await fetch(`/api/chat/conversations/${convId}/members/${currentUser.id}`, {
      method: "DELETE",
      credentials: "same-origin"
    });
    if (resp.ok) {
      closeInfoDrawer();
      if (activeConversationId === convId) {
        activeConversationId = null;
        messages = [];
      }
      await refreshConversations();
      if (!activeConversationId && conversations.length > 0) {
        await selectConversation(conversations[0].id);
      } else {
        renderThreadHeader();
      }
      showToast("已退出群聊");
    }
  };

  const promptDissolveGroup = conv => {
    openConfirm(
      `确认解散群聊「${conv.title}」？`,
      "解散后该群聊及全部成员关系将被永久移除，所有成员无法继续在该群收发消息，此操作不可撤销。",
      async () => {
        const resp = await fetch(`/api/chat/conversations/${conv.id}`, {
          method: "DELETE",
          credentials: "same-origin"
        });
        if (resp.ok) {
          closeInfoDrawer();
          activeConversationId = null;
          messages = [];
          await refreshConversations();
          if (conversations.length > 0) await selectConversation(conversations[0].id);
          else renderThreadHeader();
          showToast(`群聊「${conv.title}」已解散`);
        } else {
          const err = await resp.json().catch(() => ({}));
          showToast(err?.message || "解散群聊失败");
        }
      },
      { okLabel: "确认解散" }
    );
  };

  const openInfoDrawer = async (view = "main") => {
    const conv = getActiveConversation();
    if (!conv || !infoDrawer || !drawerBody) return;
    const wasOpen = isInfoDrawerOpen();
    const viewChanged = wasOpen && drawerView !== view;
    drawerView = view;

    infoDrawer.classList.add("is-open");
    infoDrawer.setAttribute("aria-hidden", "false");
    drawerScrim?.classList.add("is-open");
    infoToggleBtn?.classList.add("active");
    if (drawerBackBtn) drawerBackBtn.hidden = view !== "allMembers";
    if (drawerTitleEl) {
      drawerTitleEl.textContent = view === "allMembers"
        ? `全部群成员 (${conv.memberCount})`
        : (conv.type === "group" ? "群聊设置" : "会话详情");
    }

    if (!wasOpen) {
      drawerBody.innerHTML = `<div class="chat-search-empty">正在加载详情…</div>`;
    }
    const animateDrawerBody = () => {
      if (!viewChanged) return;
      drawerBody.classList.remove("is-view-entering");
      void drawerBody.offsetWidth;
      drawerBody.classList.add("is-view-entering");
    };
    try {
      const resp = await fetch(`/api/chat/conversations/${conv.id}/members`, { credentials: "same-origin" });
      if (!resp.ok) return;
      drawerMembers = await resp.json();
      groupMembersCache.set(conv.id, drawerMembers);

      const isGroup = conv.type === "group";
      const myMember = drawerMembers.find(m => m.userId === currentUser.id);
      const canManage = isGroup && (myMember?.role === "owner" || conv.myRole === "owner" || currentUser.isAdmin);

      // 子视图：全部群成员搜索与行内管理
      if (isGroup && view === "allMembers") {
        if (drawerTitleEl) drawerTitleEl.textContent = `全部群成员 (${drawerMembers.length})`;
        drawerBody.innerHTML = `
          <div class="chat-dir-search-row">
            <input type="search" data-drawer-dir-search placeholder="搜索群成员姓名或工号…" autocomplete="off" />
            <button type="button" class="chat-primary-btn" data-drawer-dir-add style="height:34px;padding:0 12px;">+ 添加</button>
          </div>
          <div class="chat-dir-list" data-drawer-dir-list></div>`;
        animateDrawerBody();

        const listBox = drawerBody.querySelector("[data-drawer-dir-list]");
        const renderDirRows = (q = "") => {
          const kw = q.trim().toLowerCase();
          const rows = drawerMembers.filter(m => !kw || `${m.displayName} ${m.userName}`.toLowerCase().includes(kw));
          listBox.innerHTML = rows.map(m => {
            const isMe = m.userId === currentUser.id;
            const isOwner = m.role === "owner";
            return `
              <div class="chat-dir-item">
                <div class="chat-dir-left">
                  <span class="chat-avatar-wrap">
                    <span class="chat-conv-avatar" style="width:32px;height:32px;font-size:12.5px;${avatarStyle(m.avatarHue)}">${escapeHtml(m.initial)}</span>
                    <span class="chat-online-dot ${m.isOnline ? "is-online" : ""}" style="width:9px;height:9px;"></span>
                  </span>
                  <div style="min-width:0;">
                    <div style="display:flex;align-items:center;gap:4px;">
                      <strong style="font-size:13px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${escapeHtml(m.displayName)}${isMe ? " (我)" : ""}</strong>
                      ${isOwner ? `<span class="chat-role-tag">群主</span>` : ""}
                    </div>
                    <div style="font-size:11px;color:#536471;">工号 ${escapeHtml(m.userName)} · ${m.isOnline ? "在线" : "离线"}</div>
                  </div>
                </div>
                <div class="chat-dir-ops">
                  ${!isMe ? `<button type="button" class="chat-mini-op" data-dir-dm="${m.userId}">私聊</button>` : ""}
                  ${canManage && !isMe && !isOwner ? `<button type="button" class="chat-mini-op is-danger" data-dir-kick="${m.userId}" data-dir-name="${escapeHtml(m.displayName)}">移出</button>` : ""}
                </div>
              </div>`;
          }).join("") || `<div class="chat-search-empty">未找到匹配的群成员</div>`;

          listBox.querySelectorAll("[data-dir-dm]").forEach(btn => {
            btn.addEventListener("click", () => startOrOpenDirectChat(Number(btn.dataset.dirDm)));
          });
          listBox.querySelectorAll("[data-dir-kick]").forEach(btn => {
            btn.addEventListener("click", () => {
              const uid = Number(btn.dataset.dirKick);
              const uname = btn.dataset.dirName || "该成员";
              openConfirm(`移出群成员「${uname}」？`, "移出后该成员将不再接收本群消息。", async () => {
                const r = await fetch(`/api/chat/conversations/${conv.id}/members/${uid}`, { method: "DELETE", credentials: "same-origin" });
                if (r.ok) {
                  await refreshConversations();
                  await openInfoDrawer("allMembers");
                  showToast(`已将 ${uname} 移出群聊`);
                }
              }, { okLabel: "确认移出" });
            });
          });
        };

        renderDirRows();
        drawerBody.querySelector("[data-drawer-dir-search]")?.addEventListener("input", ev => renderDirRows(ev.target.value));
        drawerBody.querySelector("[data-drawer-dir-add]")?.addEventListener("click", () => openMemberPickerModal("add", conv.id));
        return;
      }

      // 主视图
      let html = "";
      if (isGroup) {
        const onlineCnt = drawerMembers.filter(m => m.isOnline).length;
        html += `
          <div class="chat-drawer-card">
            <div class="chat-group-profile">
              <span class="chat-conv-avatar is-group" style="width:44px;height:44px;font-size:16px;flex:0 0 44px;${avatarStyle(conv.avatarHue)}">${escapeHtml(conv.initial)}</span>
              <div style="min-width:0;flex:1;">
                ${drawerEditingTitle ? `
                  <div class="chat-inline-rename">
                    <input type="text" maxlength="60" value="${escapeHtml(conv.title)}" data-drawer-rename-input />
                    <button type="button" class="chat-primary-btn" data-drawer-rename-save style="height:30px;min-height:30px;padding:0 12px;font-size:12px;">保存</button>
                  </div>
                ` : `
                  <div class="chat-group-title-line">
                    <span class="chat-group-title-text">${escapeHtml(conv.title)}</span>
                    ${canManage ? `
                      <button type="button" class="chat-icon-btn is-sm" data-drawer-start-rename aria-label="修改群名称" style="width:24px;height:24px;min-height:24px;">
                        <svg viewBox="0 0 24 24" style="width:14px;height:14px;"><path d="M12 20h9"/><path d="M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z"/></svg>
                      </button>` : ""}
                  </div>
                `}
                <div style="font-size:12px;color:#536471;margin-top:2px;">共 ${drawerMembers.length} 名成员 · ${onlineCnt} 人在线</div>
              </div>
            </div>
          </div>`;

        const previewLimit = canManage ? 13 : 14;
        const gridMembers = drawerMembers.slice(0, previewLimit);
        html += `
          <div class="chat-drawer-card">
            <div class="chat-drawer-card-head">
              <h4>群成员 (${drawerMembers.length})</h4>
              <button type="button" class="chat-link-btn" data-drawer-view-all>查看全部 ›</button>
            </div>
            <div class="chat-member-grid">
              ${gridMembers.map(m => `
                <button type="button" class="chat-member-tile" data-grid-member="${m.userId}">
                  <span class="chat-member-tile-avatar" style="${avatarStyle(m.avatarHue)}">
                    ${escapeHtml(m.initial)}
                    ${m.role === "owner" ? `<span class="chat-owner-mini-tag">主</span>` : ""}
                    <span class="chat-online-dot ${m.isOnline ? "is-online" : ""}" style="width:9px;height:9px;"></span>
                  </span>
                  <span class="chat-member-tile-name">${escapeHtml(m.displayName)}</span>
                </button>`).join("")}
              <button type="button" class="chat-member-tile" data-grid-add aria-label="邀请新成员入群">
                <span class="chat-member-tile-op is-add">+</span>
                <span class="chat-member-tile-name" style="color:#1d9bf0;">添加</span>
              </button>
              ${canManage ? `
                <button type="button" class="chat-member-tile" data-grid-remove aria-label="批量移出群成员">
                  <span class="chat-member-tile-op is-remove">−</span>
                  <span class="chat-member-tile-name" style="color:#dc2626;">移除</span>
                </button>` : ""}
            </div>
          </div>`;
      } else {
        const peer = drawerMembers.find(m => m.userId !== currentUser.id) || drawerMembers[0];
        if (peer) {
          html += `
            <div class="chat-drawer-card">
              <div class="chat-group-profile">
                <span class="chat-conv-avatar" style="width:44px;height:44px;font-size:16px;${avatarStyle(peer.avatarHue)}">${escapeHtml(peer.initial)}</span>
                <div>
                  <div style="font-size:14.5px;font-weight:800;">${escapeHtml(peer.displayName)}</div>
                  <div style="font-size:12px;color:#536471;margin-top:2px;">工号 ${escapeHtml(peer.userName)} · ${peer.isOnline ? "当前在线" : "离线"}</div>
                </div>
              </div>
            </div>`;
        }
      }

      // 会话偏好双向开关
      html += `
        <div class="chat-drawer-card">
          <h4>会话偏好</h4>
          <div class="chat-switch-row">
            <span>置顶会话</span>
            <button type="button" class="chat-switch ${conv.isPinned ? "is-on" : ""}" data-drawer-pin aria-label="置顶会话"></button>
          </div>
          <div class="chat-switch-row">
            <span>消息免打扰</span>
            <button type="button" class="chat-switch ${conv.isMuted ? "is-on" : ""}" data-drawer-mute aria-label="消息免打扰"></button>
          </div>
        </div>`;

      if (isGroup) {
        html += `<div class="chat-drawer-actions">`;
        if (canManage && drawerMembers.length > 1) {
          html += `<button type="button" class="chat-drawer-btn" data-drawer-transfer>转让群主</button>`;
        }
        html += `<button type="button" class="chat-drawer-btn is-danger" data-drawer-leave>退出群聊</button>`;
        if (canManage) {
          html += `<button type="button" class="chat-drawer-btn is-danger-solid" data-drawer-dissolve>解散群聊</button>`;
        }
        html += `</div>`;
      }

      drawerBody.innerHTML = html;
      animateDrawerBody();

      // 绑定抽屉事件
      drawerBody.querySelector("[data-drawer-start-rename]")?.addEventListener("click", () => {
        drawerEditingTitle = true;
        openInfoDrawer("main");
      });
      drawerBody.querySelector("[data-drawer-rename-save]")?.addEventListener("click", async () => {
        const nextTitle = (drawerBody.querySelector("[data-drawer-rename-input]")?.value || "").trim();
        drawerEditingTitle = false;
        if (!nextTitle || nextTitle === conv.title) {
          await openInfoDrawer("main");
          return;
        }
        const r = await fetch(`/api/chat/conversations/${conv.id}/rename`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          credentials: "same-origin",
          body: JSON.stringify({ title: nextTitle })
        });
        if (r.ok) {
          await refreshConversations();
          await openInfoDrawer("main");
          showToast("群名称已更新");
        } else {
          const err = await r.json().catch(() => ({}));
          showToast(err?.message || "修改群名失败");
        }
      });

      drawerBody.querySelector("[data-drawer-view-all]")?.addEventListener("click", () => openInfoDrawer("allMembers"));
      drawerBody.querySelector("[data-grid-add]")?.addEventListener("click", () => openMemberPickerModal("add", conv.id));
      drawerBody.querySelector("[data-grid-remove]")?.addEventListener("click", () => openMemberPickerModal("remove", conv.id));

      drawerBody.querySelectorAll("[data-grid-member]").forEach(tile => {
        tile.addEventListener("click", ev => {
          ev.stopPropagation();
          const uid = Number(tile.dataset.gridMember);
          if (uid === currentUser.id) return;
          const member = drawerMembers.find(m => m.userId === uid);
          if (!member) return;
          const rect = tile.getBoundingClientRect();
          const menu = [
            { label: `与 ${member.displayName} 发起私聊`, onClick: () => startOrOpenDirectChat(uid) }
          ];
          if (canManage && member.role !== "owner") {
            menu.push({
              label: "设为新群主",
              onClick: () => executeTransferOwner(conv.id, uid, member.displayName)
            });
            menu.push({ sep: true });
            menu.push({
              label: "移出该群聊",
              danger: true,
              onClick: () => {
                openConfirm(`移出成员「${member.displayName}」？`, "移出后该成员将不再接收本群消息。", async () => {
                  const r = await fetch(`/api/chat/conversations/${conv.id}/members/${uid}`, { method: "DELETE", credentials: "same-origin" });
                  if (r.ok) {
                    await refreshConversations();
                    await openInfoDrawer("main");
                    showToast(`已移出 ${member.displayName}`);
                  }
                }, { okLabel: "确认移出" });
              }
            });
          }
          showContextMenu(rect.left, rect.bottom + 4, menu);
        });
      });

      drawerBody.querySelector("[data-drawer-pin]")?.addEventListener("click", () => {
        toggleConversationFlag(conv.id, "pin", !conv.isPinned, conv.isPinned ? "已取消置顶" : "已置顶该会话");
      });
      drawerBody.querySelector("[data-drawer-mute]")?.addEventListener("click", () => {
        toggleConversationFlag(conv.id, "mute", !conv.isMuted, conv.isMuted ? "已关闭免打扰" : "已开启免打扰");
      });
      drawerBody.querySelector("[data-drawer-transfer]")?.addEventListener("click", () => openTransferOwnerModal(conv.id));
      drawerBody.querySelector("[data-drawer-leave]")?.addEventListener("click", () => promptLeaveGroup(conv));
      drawerBody.querySelector("[data-drawer-dissolve]")?.addEventListener("click", () => promptDissolveGroup(conv));
    } catch {}
  };

  /* 双栏穿梭式：新增群成员 / 批量移出群成员弹窗 */
  const openMemberPickerModal = async (mode, convId) => {
    mpMode = mode;
    mpTargetConvId = convId;
    mpSelectedIds.clear();
    if (mpSearchInput) mpSearchInput.value = "";
    const conv = conversations.find(c => c.id === convId);

    try {
      const [contactsResp, membersResp] = await Promise.all([
        fetch("/api/chat/contacts", { credentials: "same-origin" }),
        fetch(`/api/chat/conversations/${convId}/members`, { credentials: "same-origin" })
      ]);
      if (contactsResp.ok) contacts = await contactsResp.json();
      if (membersResp.ok) {
        drawerMembers = await membersResp.json();
        groupMembersCache.set(convId, drawerMembers);
      }
    } catch {}

    if (mpTitleEl) mpTitleEl.textContent = mode === "add" ? "添加群成员" : "移出群成员";
    if (mpSubEl) {
      mpSubEl.textContent = mode === "add"
        ? `向「${conv?.title || "群聊"}」邀请新成员（已在群内的成员自动置灰）`
        : `从「${conv?.title || "群聊"}」中批量移出成员（自动保护群主与本人）`;
    }
    if (mpSubmitBtn) {
      mpSubmitBtn.style.background = mode === "remove" ? "#dc2626" : "";
    }
    renderMemberPickerModal();
    if (mpModal) mpModal.hidden = false;
    mpSearchInput?.focus();
  };

  const renderMemberPickerModal = () => {
    if (!mpLeftEl || !mpRightEl) return;
    const kw = (mpSearchInput?.value || "").trim().toLowerCase();
    const memberSet = new Set(drawerMembers.map(m => m.userId));

    let candidates = [];
    if (mpMode === "add") {
      candidates = [...contacts]
        .sort((a, b) => Number(memberSet.has(a.id)) - Number(memberSet.has(b.id)) || Number(b.isOnline) - Number(a.isOnline))
        .filter(u => !kw || `${u.displayName} ${u.userName}`.toLowerCase().includes(kw))
        .map(u => ({
          id: u.id,
          displayName: u.displayName,
          userName: u.userName,
          initial: u.initial,
          avatarHue: u.avatarHue,
          isOnline: u.isOnline,
          disabled: memberSet.has(u.id)
        }));
    } else {
      candidates = drawerMembers
        .filter(m => m.userId !== currentUser.id && m.role !== "owner")
        .filter(m => !kw || `${m.displayName} ${m.userName}`.toLowerCase().includes(kw))
        .map(m => ({
          id: m.userId,
          displayName: m.displayName,
          userName: m.userName,
          initial: m.initial,
          avatarHue: m.avatarHue,
          isOnline: m.isOnline,
          disabled: false
        }));
    }

    mpLeftEl.innerHTML = candidates.map(u => `
      <label class="chat-contact-row ${u.disabled ? "is-disabled" : ""}">
        <span class="chat-contact-left">
          <span class="chat-avatar-wrap">
            <span class="chat-conv-avatar" style="width:32px;height:32px;font-size:12.5px;${avatarStyle(u.avatarHue)}">${escapeHtml(u.initial)}</span>
            <span class="chat-online-dot ${u.isOnline ? "is-online" : ""}" style="width:9px;height:9px;"></span>
          </span>
          <span class="chat-contact-copy">
            <strong>${escapeHtml(u.displayName)}</strong>
            <em>工号 ${escapeHtml(u.userName)} · ${u.isOnline ? "在线" : "离线"}</em>
          </span>
        </span>
        ${u.disabled
          ? `<span class="chat-in-group-badge">已在群中</span>`
          : `<input type="checkbox" data-mp-pick="${u.id}" ${mpSelectedIds.has(u.id) ? "checked" : ""} />`}
      </label>`).join("") || `<div class="chat-search-empty">${mpMode === "remove" ? "暂无可移出的其他群成员" : "未找到匹配成员"}</div>`;

    const allUserPool = new Map();
    contacts.forEach(u => allUserPool.set(u.id, u));
    drawerMembers.forEach(m => allUserPool.set(m.userId, { id: m.userId, displayName: m.displayName, initial: m.initial, avatarHue: m.avatarHue }));

    const pickedUsers = Array.from(mpSelectedIds).map(id => allUserPool.get(id)).filter(Boolean);
    if (mpCountEl) mpCountEl.textContent = `已选择 ${pickedUsers.length} 人`;
    if (mpClearBtn) mpClearBtn.hidden = pickedUsers.length === 0;
    mpRightEl.innerHTML = pickedUsers.map(u => `
      <div class="chat-picked-row">
        <span class="chat-contact-left">
          <span class="chat-conv-avatar" style="width:24px;height:24px;font-size:11px;${avatarStyle(u.avatarHue)}">${escapeHtml(u.initial)}</span>
          <strong style="font-size:12.5px;">${escapeHtml(u.displayName)}</strong>
        </span>
        <button type="button" class="chat-picked-rm" data-mp-unpick="${u.id}" aria-label="移除">×</button>
      </div>`).join("") || `<div class="chat-search-empty">请从左侧勾选成员</div>`;

    if (mpSubmitBtn) {
      mpSubmitBtn.disabled = pickedUsers.length === 0;
      mpSubmitBtn.textContent = mpMode === "add"
        ? `确认添加${pickedUsers.length ? ` (${pickedUsers.length})` : ""}`
        : `确认移出${pickedUsers.length ? ` (${pickedUsers.length})` : ""}`;
    }
  };

  /* 主动转让群主弹窗 */
  const executeTransferOwner = (convId, targetUid, targetName) => {
    openConfirm(`确认将群主转让给「${targetName}」？`, "转让完成后你将变为普通群成员，新群主将获得修改群名、移出成员与解散群聊权限。", async () => {
      const resp = await fetch(`/api/chat/conversations/${convId}/transfer-owner`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ newOwnerUserId: targetUid })
      });
      if (resp.ok) {
        if (transferModal) transferModal.hidden = true;
        await refreshConversations();
        if (isInfoDrawerOpen()) await openInfoDrawer(drawerView);
        showToast(`已将群主转让给 ${targetName}`);
      } else {
        const err = await resp.json().catch(() => ({}));
        showToast(err?.message || "转让群主失败");
      }
    }, { okLabel: "确认转让" });
  };

  const openTransferOwnerModal = async convId => {
    transferTargetConvId = convId;
    transferSelectedUid = null;
    if (transferSearchInput) transferSearchInput.value = "";
    try {
      const resp = await fetch(`/api/chat/conversations/${convId}/members`, { credentials: "same-origin" });
      if (resp.ok) drawerMembers = await resp.json();
    } catch {}
    renderTransferOwnerList();
    if (transferModal) transferModal.hidden = false;
  };

  const renderTransferOwnerList = () => {
    if (!transferListEl) return;
    const kw = (transferSearchInput?.value || "").trim().toLowerCase();
    const list = drawerMembers
      .filter(m => m.role !== "owner" && m.userId !== currentUser.id)
      .filter(m => !kw || `${m.displayName} ${m.userName}`.toLowerCase().includes(kw));

    transferListEl.innerHTML = list.map(m => `
      <label class="chat-contact-row">
        <span class="chat-contact-left">
          <span class="chat-conv-avatar" style="width:32px;height:32px;font-size:12.5px;${avatarStyle(m.avatarHue)}">${escapeHtml(m.initial)}</span>
          <span class="chat-contact-copy">
            <strong>${escapeHtml(m.displayName)}</strong>
            <em>工号 ${escapeHtml(m.userName)} · ${m.isOnline ? "在线" : "离线"}</em>
          </span>
        </span>
        <input type="radio" name="chatTransferOwnerPick" value="${m.userId}" ${transferSelectedUid === m.userId ? "checked" : ""} />
      </label>`).join("") || `<div class="chat-search-empty">暂无其他可转让成员</div>`;

    if (transferSubmitBtn) transferSubmitBtn.disabled = !transferSelectedUid;
  };

  /* ---------------- 10. 发起私聊 & 创建群聊弹窗 ---------------- */
  const switchNewModalTab = mode => {
    root.querySelectorAll("[data-chat-new-tab]").forEach(tab => {
      const active = tab.dataset.chatNewTab === mode;
      tab.classList.toggle("active", active);
      tab.setAttribute("aria-selected", String(active));
    });
    root.querySelectorAll("[data-chat-new-pane]").forEach(pane => {
      pane.hidden = pane.dataset.chatNewPane !== mode;
    });
    newModalCard?.classList.toggle("is-dual", mode === "group");
  };

  const renderNewModalLists = () => {
    const q1 = (contactSearchInput?.value || "").trim().toLowerCase();
    if (contactListEl) {
      const list = contacts.filter(c => !q1 || `${c.displayName} ${c.userName}`.toLowerCase().includes(q1));
      contactListEl.innerHTML = list.map(c => `
        <button type="button" class="chat-contact-row" data-pick-direct="${c.id}">
          <span class="chat-contact-left">
            <span class="chat-avatar-wrap">
              <span class="chat-conv-avatar" style="width:34px;height:34px;font-size:13px;${avatarStyle(c.avatarHue)}">${escapeHtml(c.initial)}</span>
              <span class="chat-online-dot ${c.isOnline ? "is-online" : ""}"></span>
            </span>
            <span class="chat-contact-copy">
              <strong>${escapeHtml(c.displayName)}</strong>
              <em>工号 ${escapeHtml(c.userName)} · ${c.isOnline ? "在线" : "离线"}</em>
            </span>
          </span>
          <span style="font-size:12px;color:#1d9bf0;font-weight:750;">发消息</span>
        </button>`).join("") || `<div class="chat-search-empty">未找到匹配成员</div>`;
    }

    const q2 = (groupSearchInput?.value || "").trim().toLowerCase();
    if (groupMembersEl) {
      const list = contacts.filter(c => !q2 || `${c.displayName} ${c.userName}`.toLowerCase().includes(q2));
      groupMembersEl.innerHTML = list.map(c => `
        <label class="chat-contact-row">
          <span class="chat-contact-left">
            <span class="chat-conv-avatar" style="width:30px;height:30px;font-size:12px;${avatarStyle(c.avatarHue)}">${escapeHtml(c.initial)}</span>
            <span class="chat-contact-copy">
              <strong>${escapeHtml(c.displayName)}</strong>
              <em>工号 ${escapeHtml(c.userName)} · ${c.isOnline ? "在线" : "离线"}</em>
            </span>
          </span>
          <input type="checkbox" data-pick-group-user="${c.id}" ${selectedNewGroupIds.has(c.id) ? "checked" : ""} />
        </label>`).join("") || `<div class="chat-search-empty">未找到匹配成员</div>`;
    }

    const picked = Array.from(selectedNewGroupIds).map(id => contacts.find(c => c.id === id)).filter(Boolean);
    if (groupPickedTitleEl) groupPickedTitleEl.textContent = `已选成员 (${picked.length})`;
    if (groupClearBtn) groupClearBtn.hidden = picked.length === 0;
    if (groupCountEl) groupCountEl.textContent = `已选 ${picked.length} 人（创建后你将自动成为群主）`;
    if (groupPickedEl) {
      groupPickedEl.innerHTML = picked.map(u => `
        <div class="chat-picked-row">
          <span class="chat-contact-left">
            <span class="chat-conv-avatar" style="width:24px;height:24px;font-size:11px;${avatarStyle(u.avatarHue)}">${escapeHtml(u.initial)}</span>
            <strong style="font-size:12.5px;">${escapeHtml(u.displayName)}</strong>
          </span>
          <button type="button" class="chat-picked-rm" data-unpick-group-user="${u.id}" aria-label="移除">×</button>
        </div>`).join("") || `<div class="chat-search-empty">从左侧勾选群成员</div>`;
    }
  };

  const openNewModal = async (mode = "direct") => {
    closeAllPopovers();
    selectedNewGroupIds.clear();
    if (groupTitleInput) groupTitleInput.value = "";
    if (contactSearchInput) contactSearchInput.value = "";
    if (groupSearchInput) groupSearchInput.value = "";
    switchNewModalTab(mode);
    try {
      const resp = await fetch("/api/chat/contacts", { credentials: "same-origin" });
      if (resp.ok) contacts = await resp.json();
    } catch {}
    renderNewModalLists();
    if (newModal) newModal.hidden = false;
    (mode === "group" ? groupSearchInput : contactSearchInput)?.focus();
  };

  /* ---------------- 11. 统一搜索（本地联系人/群聊 + 远程消息/文件名） ---------------- */
  const runUnifiedGlobalSearch = async rawQuery => {
    const q = (rawQuery || "").trim();
    if (!q) {
      if (globalResultsEl) globalResultsEl.hidden = true;
      return;
    }
    const ql = q.toLowerCase();

    const localConvs = conversations.filter(c => `${c.title || ""} ${c.peerUserName || ""}`.toLowerCase().includes(ql)).slice(0, 6);
    const existingPeerIds = new Set(conversations.filter(c => c.type === "direct").map(c => c.peerUserId));
    const localContacts = contacts
      .filter(u => !existingPeerIds.has(u.id) && `${u.displayName} ${u.userName}`.toLowerCase().includes(ql))
      .slice(0, 5);

    let remoteHits = [];
    try {
      const resp = await fetch(`/api/chat/search?q=${encodeURIComponent(q)}`, { credentials: "same-origin" });
      if (resp.ok) remoteHits = await resp.json();
    } catch {}

    let html = "";
    if (localConvs.length > 0 || localContacts.length > 0) {
      html += `<div class="chat-search-group-title">会话与联系人</div>`;
      html += localConvs.map(c => `
        <button type="button" class="chat-search-hit" data-search-conv="${c.id}">
          <span class="chat-search-hit-top">
            <strong>${escapeHtml(c.title)}</strong>
            <span>${c.type === "group" ? "群聊" : "私聊"}</span>
          </span>
        </button>`).join("");
      html += localContacts.map(u => `
        <button type="button" class="chat-search-hit" data-search-direct-user="${u.id}">
          <span class="chat-search-hit-top">
            <strong>${escapeHtml(u.displayName)}（${escapeHtml(u.userName)}）</strong>
            <span>发起私聊</span>
          </span>
        </button>`).join("");
    }

    if (Array.isArray(remoteHits) && remoteHits.length > 0) {
      html += `<div class="chat-search-group-title">聊天记录与文件 (${remoteHits.length})</div>`;
      html += remoteHits.map(hit => `
        <button type="button" class="chat-search-hit" data-hit-conv="${hit.conversationId}" data-hit-msg="${hit.messageId}">
          <span class="chat-search-hit-top">
            <strong>${escapeHtml(hit.conversationTitle)} · ${escapeHtml(hit.senderName)}</strong>
            <span>${escapeHtml(formatShortTime(hit.createdAt))}</span>
          </span>
          <span class="chat-search-hit-snippet">${escapeHtml(hit.snippet)}</span>
        </button>`).join("");
    }

    if (!html) {
      html = `<div class="chat-search-empty">未找到与“${escapeHtml(q)}”相关的联系人或聊天记录</div>`;
    }
    if (globalResultsEl) {
      globalResultsEl.innerHTML = html;
      globalResultsEl.hidden = false;
    }
  };

  const runInConversationSearch = async rawQuery => {
    const q = (rawQuery || "").trim();
    if (!q || !activeConversationId) {
      if (inSearchResultsEl) inSearchResultsEl.hidden = true;
      return;
    }
    try {
      const resp = await fetch(`/api/chat/search?q=${encodeURIComponent(q)}&conversationId=${activeConversationId}`, { credentials: "same-origin" });
      if (!resp.ok) return;
      const hits = await resp.json();
      if (!inSearchResultsEl) return;
      inSearchResultsEl.innerHTML = (Array.isArray(hits) && hits.length > 0)
        ? hits.map(hit => `
            <button type="button" class="chat-search-hit" data-hit-conv="${hit.conversationId}" data-hit-msg="${hit.messageId}">
              <span class="chat-search-hit-top">
                <strong>${escapeHtml(hit.senderName)}</strong>
                <span>${escapeHtml(formatShortTime(hit.createdAt))}</span>
              </span>
              <span class="chat-search-hit-snippet">${escapeHtml(hit.snippet)}</span>
            </button>`).join("")
        : `<div class="chat-search-empty">当前会话未找到匹配记录</div>`;
      inSearchResultsEl.hidden = false;
    } catch {}
  };

  /* ---------------- 12. SignalR 实时通信绑定 ---------------- */
  const startSignalR = () => {
    if (!window.signalR) {
      setConnWarning("实时通信组件未能加载，消息将通过刷新同步");
      return;
    }

    connection = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/chat")
      .withAutomaticReconnect()
      .build();

    connection.on("ReceiveMessage", async msg => {
      await refreshConversations();
      if (msg && msg.conversationId === activeConversationId) {
        appendOrReplaceMessage(msg);
        if (msg.senderId !== currentUser.id) {
          await markActiveRead(msg.id, false);
        }
      }
    });

    connection.on("ReceiveMention", async alert => {
      await refreshConversations();
      if (alert && alert.conversationId !== activeConversationId) {
        showToast(`@ ${alert.senderName} 在「${alert.conversationTitle}」中提到了你`);
      }
    });

    connection.on("ReceiveMessageRecalled", async payload => {
      if (payload && payload.conversationId === activeConversationId) {
        const target = messages.find(m => m.id === payload.messageId);
        if (target) {
          target.isRecalled = true;
          target.content = "";
          target.codeContent = null;
          target.attachments = [];
          renderMessages("none");
        }
      }
      await refreshConversations();
    });

    connection.on("ReceiveReadReceipt", payload => {
      if (!payload || payload.conversationId !== activeConversationId || payload.userId === currentUser.id) return;
      refreshActiveMessagesReadState(payload.userId, payload.lastReadMessageId);
    });

    connection.on("ReceiveConversationUpdated", async payload => {
      const removedIds = Array.isArray(payload?.removedUserIds) ? payload.removedUserIds : [];
      const isMeRemoved = payload?.removedUserId === currentUser.id || removedIds.includes(currentUser.id);
      if (payload?.conversationId) groupMembersCache.delete(payload.conversationId);

      await refreshConversations();
      if (isMeRemoved && payload?.conversationId === activeConversationId) {
        closeInfoDrawer();
        activeConversationId = conversations[0]?.id || null;
        if (activeConversationId) await selectConversation(activeConversationId);
        else { messages = []; renderThreadHeader(); }
        showToast("你已被移出该群聊");
      } else if (payload?.conversationId === activeConversationId) {
        const lastId = messages.length > 0 ? messages[messages.length - 1].id : 0;
        const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages?afterId=${lastId}`, { credentials: "same-origin" });
        if (resp.ok) {
          const extra = await resp.json();
          if (Array.isArray(extra)) extra.forEach(appendOrReplaceMessage);
        }
        if (isInfoDrawerOpen()) await openInfoDrawer(drawerView);
      }
    });

    connection.on("ReceiveGroupDissolved", async payload => {
      if (payload?.conversationId) groupMembersCache.delete(payload.conversationId);
      const wasActive = payload?.conversationId === activeConversationId;
      await refreshConversations();
      if (wasActive) {
        closeInfoDrawer();
        activeConversationId = conversations[0]?.id || null;
        if (activeConversationId) await selectConversation(activeConversationId);
        else { messages = []; renderThreadHeader(); }
      }
      showToast(`群聊「${payload?.title || ""}」已被 ${payload?.operatorName || "群主"} 解散`);
    });

    connection.on("ReceiveTyping", payload => {
      if (!payload || payload.conversationId !== activeConversationId || payload.userId === currentUser.id) return;
      renderThreadHeader(payload.displayName || "对方");
      clearTimeout(typingHideTimer);
      typingHideTimer = setTimeout(() => renderThreadHeader(), 2600);
    });

    connection.on("ReceiveUnreadTotal", count => {
      window.__wsUpdateChatUnread?.(count);
    });

    connection.onreconnecting(() => setConnWarning("⚠️ 实时消息通道网络波动，正在自动重连…"));
    connection.onreconnected(async () => {
      setConnWarning("");
      await refreshConversations();
      if (activeConversationId) {
        const lastId = messages.length > 0 ? messages[messages.length - 1].id : 0;
        const resp = await fetch(`/api/chat/conversations/${activeConversationId}/messages?afterId=${lastId}`, { credentials: "same-origin" });
        if (resp.ok) {
          const missed = await resp.json();
          if (Array.isArray(missed) && missed.length > 0) {
            missed.forEach(appendOrReplaceMessage);
            await markActiveRead(missed[missed.length - 1].id, false);
          }
        }
      }
    });
    connection.onclose(() => setConnWarning("⚠️ 实时连接已断开，刷新页面可重新连接"));

    connection.start()
      .then(() => setConnWarning(""))
      .catch(() => setConnWarning("⚠️ 实时通道暂不可用"));
  };

  const refreshActiveMessagesReadState = (readerUserId, lastReadId) => {
    const cachedMembers = activeConversationId ? groupMembersCache.get(activeConversationId) : null;
    let changed = false;

    if (Array.isArray(cachedMembers) && cachedMembers.length > 0 && readerUserId) {
      const member = cachedMembers.find(m => m.userId === readerUserId);
      if (member && lastReadId > (member.lastReadMessageId || 0)) {
        member.lastReadMessageId = lastReadId;
      }
      const otherMembers = cachedMembers.filter(m => m.userId !== currentUser.id);
      messages.forEach(m => {
        if (m.senderId === currentUser.id) {
          const exactRead = otherMembers.filter(om => (om.lastReadMessageId || 0) >= m.id).length;
          if (m.readByCount !== exactRead || m.otherMemberCount !== otherMembers.length) {
            m.readByCount = exactRead;
            m.otherMemberCount = otherMembers.length;
            changed = true;
          }
        }
      });
    } else {
      messages.forEach(m => {
        if (m.senderId === currentUser.id && m.id <= lastReadId && (m.readByCount || 0) < (m.otherMemberCount || 1)) {
          m.readByCount = Math.min(m.otherMemberCount || 1, (m.readByCount || 0) + 1);
          changed = true;
        }
      });
    }

    if (changed) renderMessages("none");

    // 若当前正打开某条消息的已读成员小弹窗，实时刷新其内容
    if (readersPopEl && !readersPopEl.hidden && readersPopMsgId && activeConversationId) {
      fetchAndSyncReadersPopover(activeConversationId, readersPopMsgId, false);
    }
  };

  /* ---------------- 13. DOM 事件绑定 ---------------- */
  // 四态筛选切换
  root.querySelectorAll("[data-chat-filter]").forEach(btn => {
    btn.addEventListener("click", () => {
      activeFilter = btn.dataset.chatFilter || "all";
      root.querySelectorAll("[data-chat-filter]").forEach(b => {
        const active = b === btn;
        b.classList.toggle("active", active);
        b.setAttribute("aria-selected", String(active));
      });
      renderConversationList();
    });
  });

  // 会话列表左键与右键
  convListEl?.addEventListener("click", ev => {
    const item = ev.target.closest?.("[data-conv-id]");
    if (item) selectConversation(Number(item.dataset.convId));
  });
  convListEl?.addEventListener("contextmenu", ev => {
    const item = ev.target.closest?.("[data-conv-id]");
    if (item) openConversationContextMenu(ev, Number(item.dataset.convId));
  });

  // 移动端返回列表
  root.querySelector("[data-chat-mobile-back]")?.addEventListener("click", () => {
    workspace?.classList.remove("is-detail-open");
  });

  // 历史消息分页加载
  loadMoreBtn?.addEventListener("click", loadOlderMessages);
  msgScrollEl?.addEventListener("scroll", () => {
    if (readersPopEl && !readersPopEl.hidden) closeReadersPopover();
    if (userCardPopEl && !userCardPopEl.hidden) closeUserCardPopover();
    if (msgScrollEl.scrollTop < 48 && hasMoreHistory && !loadingHistory) {
      loadOlderMessages();
    }
  });

  // 多选模式下捕获消息行点击，直接切换勾选状态并阻断灯箱/文件下载/名片等子控件触发
  msgListEl?.addEventListener("click", ev => {
    if (!selectionMode) return;
    const row = ev.target.closest?.(".chat-msg-row[data-message-id]");
    if (!row) return;
    ev.preventDefault();
    ev.stopPropagation();
    toggleMessageSelection(Number(row.dataset.messageId));
  }, true);

  // 成员头像 Hover / Click 名片浮窗交互（覆盖群聊与私聊消息头像及私聊顶栏头像）
  msgListEl?.addEventListener("mouseover", ev => {
    if (selectionMode) return;
    const avatar = ev.target.closest?.("[data-user-card-uid]");
    if (!avatar || (ev.relatedTarget && avatar.contains(ev.relatedTarget))) return;
    const uid = Number(avatar.dataset.userCardUid);
    if (uid > 0) scheduleHoverUserCard(avatar, uid);
  });
  msgListEl?.addEventListener("mouseout", ev => {
    const avatar = ev.target.closest?.("[data-user-card-uid]");
    if (!avatar || (ev.relatedTarget && avatar.contains(ev.relatedTarget))) return;
    scheduleHideUserCard();
  });
  msgListEl?.addEventListener("click", ev => {
    const avatar = ev.target.closest?.("[data-user-card-uid]");
    if (!avatar) return;
    ev.stopPropagation();
    const uid = Number(avatar.dataset.userCardUid);
    if (uid > 0) openUserCardPopover(avatar, uid, true);
  });

  headAvatarEl?.addEventListener("mouseenter", () => {
    const uid = Number(headAvatarEl.dataset.userCardUid);
    if (uid > 0) scheduleHoverUserCard(headAvatarEl, uid);
  });
  headAvatarEl?.addEventListener("mouseleave", () => {
    if (headAvatarEl.dataset.userCardUid) scheduleHideUserCard();
  });
  headAvatarEl?.addEventListener("click", ev => {
    const uid = Number(headAvatarEl.dataset.userCardUid);
    if (uid > 0) {
      ev.stopPropagation();
      openUserCardPopover(headAvatarEl, uid, true);
    }
  });

  userCardPopEl?.addEventListener("mouseenter", () => {
    clearTimeout(userCardHideTimer);
  });
  userCardPopEl?.addEventListener("mouseleave", () => {
    scheduleHideUserCard();
  });
  userCardPopEl?.addEventListener("click", async ev => {
    ev.stopPropagation();
    const copyBtn = ev.target.closest?.("[data-ucard-copy]");
    if (copyBtn) {
      const no = copyBtn.dataset.ucardCopy || "";
      if (window.copyTextWithFeedback) {
        const ok = await window.copyTextWithFeedback(copyBtn, no);
        if (ok) showToast(`已复制工号 ${no}`);
        return;
      }
      try {
        await navigator.clipboard.writeText(no);
        showToast(`已复制工号 ${no}`);
      } catch {}
      return;
    }
    const dmBtn = ev.target.closest?.("[data-ucard-dm]");
    if (dmBtn && !dmBtn.disabled) {
      const uid = Number(dmBtn.dataset.ucardDm);
      closeUserCardPopover();
      if (uid > 0) await startOrOpenDirectChat(uid);
      return;
    }
    const mentionBtn = ev.target.closest?.("[data-ucard-mention]");
    if (mentionBtn) {
      const uid = Number(mentionBtn.dataset.ucardMention);
      const name = mentionBtn.dataset.ucardName || "";
      closeUserCardPopover();
      if (inputBox && name) {
        const token = `@${name} `;
        if (!inputBox.value.includes(`@${name}`)) {
          const pos = inputBox.selectionStart ?? inputBox.value.length;
          const needSpace = pos > 0 && !/\s/.test(inputBox.value[pos - 1]);
          const insert = `${needSpace ? " " : ""}${token}`;
          inputBox.value = `${inputBox.value.slice(0, pos)}${insert}${inputBox.value.slice(pos)}`;
          const nextPos = pos + insert.length;
          inputBox.setSelectionRange(nextPos, nextPos);
        }
        if (uid > 0) pendingMentionIds.add(uid);
        inputBox.focus();
      }
    }
  });

  // 已读/未读成员小弹窗交互（切页签 / 关闭）
  readersPopEl?.addEventListener("click", ev => {
    ev.stopPropagation();
    if (ev.target.closest?.("[data-readers-close]")) {
      closeReadersPopover();
      return;
    }
    const tab = ev.target.closest?.("[data-readers-tab]");
    if (tab) {
      readersPopTab = tab.dataset.readersTab === "unread" ? "unread" : "read";
      renderReadersPopover();
    }
  });

  // 左侧会话栏左右拖拽调宽（持久化至 localStorage，双击恢复默认 296px）
  const SIDEBAR_WIDTH_KEY = "websystem.chatSidebarWidth";
  const DEFAULT_SIDEBAR_W = 296;
  const MIN_SIDEBAR_W = 236;
  const getMaxSidebarW = () => {
    const wsW = workspace?.clientWidth || window.innerWidth || 1200;
    return Math.min(480, Math.max(280, Math.floor(wsW * 0.46)));
  };
  const applySidebarWidth = (rawW, persist = false) => {
    if (!workspace) return DEFAULT_SIDEBAR_W;
    const clamped = Math.round(Math.min(getMaxSidebarW(), Math.max(MIN_SIDEBAR_W, Number(rawW) || DEFAULT_SIDEBAR_W)));
    workspace.style.setProperty("--chat-sidebar-w", `${clamped}px`);
    if (persist) {
      try { localStorage.setItem(SIDEBAR_WIDTH_KEY, String(clamped)); } catch {}
    }
    return clamped;
  };
  try {
    const savedW = Number(localStorage.getItem(SIDEBAR_WIDTH_KEY));
    if (Number.isFinite(savedW) && savedW >= MIN_SIDEBAR_W) {
      applySidebarWidth(savedW, false);
    }
  } catch {}

  let sidebarResizing = false;
  let sidebarStartX = 0;
  let sidebarStartW = DEFAULT_SIDEBAR_W;
  let sidebarCurrentW = DEFAULT_SIDEBAR_W;
  sidebarResizerEl?.addEventListener("mousedown", ev => {
    if (!workspace || window.innerWidth <= 820) return;
    sidebarResizing = true;
    sidebarStartX = ev.clientX;
    const curStr = getComputedStyle(workspace).getPropertyValue("--chat-sidebar-w");
    sidebarStartW = parseFloat(curStr) || DEFAULT_SIDEBAR_W;
    sidebarCurrentW = sidebarStartW;
    workspace.classList.add("is-resizing-sidebar");
    sidebarResizerEl.classList.add("is-dragging");
    document.body.style.cursor = "col-resize";
    ev.preventDefault();
  });
  sidebarResizerEl?.addEventListener("dblclick", () => {
    applySidebarWidth(DEFAULT_SIDEBAR_W, false);
    try { localStorage.removeItem(SIDEBAR_WIDTH_KEY); } catch {}
    requestAnimationFrame(syncOverflowFadeMasks);
  });
  window.addEventListener("mousemove", ev => {
    if (!sidebarResizing) return;
    sidebarCurrentW = applySidebarWidth(sidebarStartW + (ev.clientX - sidebarStartX), false);
  });
  window.addEventListener("mouseup", () => {
    if (!sidebarResizing) return;
    sidebarResizing = false;
    workspace?.classList.remove("is-resizing-sidebar");
    sidebarResizerEl?.classList.remove("is-dragging");
    document.body.style.cursor = "";
    applySidebarWidth(sidebarCurrentW, true);
    requestAnimationFrame(syncOverflowFadeMasks);
  });

  // 窗口缩放时重新检测会话列表与顶栏的渐变蒙版溢出状态，并约束会话栏最大宽度
  let fadeMaskResizeTimer = null;
  window.addEventListener("resize", () => {
    if (workspace && window.innerWidth > 820) {
      const curStr = getComputedStyle(workspace).getPropertyValue("--chat-sidebar-w");
      const curW = parseFloat(curStr);
      if (Number.isFinite(curW)) applySidebarWidth(curW, false);
    }
    if (readersPopEl && !readersPopEl.hidden && readersPopAnchorBtn) {
      positionReadersPopover(readersPopAnchorBtn);
    }
    if (userCardPopEl && !userCardPopEl.hidden && userCardAnchorEl) {
      positionUserCardPopover(userCardAnchorEl);
    }
    clearTimeout(fadeMaskResizeTimer);
    fadeMaskResizeTimer = setTimeout(syncOverflowFadeMasks, 80);
  });
  if (typeof ResizeObserver !== "undefined" && convListEl) {
    new ResizeObserver(() => syncOverflowFadeMasks()).observe(convListEl);
  }

  // 点击「有人@你」悬浮胶囊 → 依次定位并脉冲高亮
  mentionPillBtn?.addEventListener("click", async () => {
    const conv = getActiveConversation();
    if (!conv || !Array.isArray(conv.unreadMentionMessageIds) || conv.unreadMentionMessageIds.length === 0) return;
    const targetMsgId = conv.unreadMentionMessageIds.shift();
    conv.unreadMentionCount = conv.unreadMentionMessageIds.length;
    renderMentionFloatPill();
    renderConversationList();

    await jumpToMessage(targetMsgId);
    try {
      await fetch(`/api/chat/conversations/${conv.id}/mentions/read`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ messageId: targetMsgId })
      });
      await syncGlobalUnreadBadge();
    } catch {}
  });

  // 输入框：@ 成员检测、键盘选择、Enter 发送、正在输入心跳、Ctrl+V 粘贴截图与拖拽
  inputBox?.addEventListener("input", async () => {
    const now = Date.now();
    if (activeConversationId && connection?.state === window.signalR?.HubConnectionState.Connected && now - lastTypingSentAt > 1800) {
      lastTypingSentAt = now;
      connection.invoke("SendTyping", activeConversationId).catch(() => {});
    }

    const conv = getActiveConversation();
    if (!conv || conv.type !== "group") {
      mentionPickerOpen = false;
      if (mentionPopEl) mentionPopEl.hidden = true;
      return;
    }

    const pos = inputBox.selectionStart ?? inputBox.value.length;
    const before = inputBox.value.slice(0, pos);
    const match = before.match(/(?:^|\s)@([^\s@]{0,20})$/);
    if (match) {
      await ensureGroupMembersLoaded(conv.id);
      mentionTriggerPos = pos - match[1].length - 1;
      mentionFilter = match[1];
      mentionActiveIdx = 0;
      mentionPickerOpen = true;
      renderMentionPopover();
    } else if (mentionPickerOpen) {
      mentionPickerOpen = false;
      if (mentionPopEl) mentionPopEl.hidden = true;
    }
  });

  inputBox?.addEventListener("keydown", ev => {
    if (mentionPickerOpen && mentionPopEl && !mentionPopEl.hidden) {
      const opts = getMentionOptions();
      if (opts.length > 0) {
        if (ev.key === "ArrowDown") { ev.preventDefault(); mentionActiveIdx = (mentionActiveIdx + 1) % opts.length; renderMentionPopover(); return; }
        if (ev.key === "ArrowUp") { ev.preventDefault(); mentionActiveIdx = (mentionActiveIdx - 1 + opts.length) % opts.length; renderMentionPopover(); return; }
        if (ev.key === "Enter" || ev.key === "Tab") { ev.preventDefault(); applyMentionPick(opts[mentionActiveIdx]); return; }
        if (ev.key === "Escape") { ev.preventDefault(); mentionPickerOpen = false; mentionPopEl.hidden = true; return; }
      }
    }
    if (ev.key === "Enter" && !ev.shiftKey && !ev.isComposing) {
      ev.preventDefault();
      sendCurrentMessage();
    }
  });

  inputBox?.addEventListener("paste", ev => {
    const imgs = Array.from(ev.clipboardData?.files || []).filter(f => f.type.startsWith("image/"));
    if (imgs.length > 0) {
      ev.preventDefault();
      queueImagesToTray(imgs);
      showToast("截图已加入待发送托盘，可附文字一起发送");
    }
  });

  composerEl?.addEventListener("dragover", ev => { ev.preventDefault(); composerEl.classList.add("is-dragover"); });
  composerEl?.addEventListener("dragleave", () => composerEl.classList.remove("is-dragover"));
  composerEl?.addEventListener("drop", ev => {
    ev.preventDefault();
    composerEl.classList.remove("is-dragover");
    const files = Array.from(ev.dataTransfer?.files || []);
    const imgs = files.filter(f => f.type.startsWith("image/"));
    const others = files.filter(f => !f.type.startsWith("image/"));
    if (imgs.length) queueImagesToTray(imgs);
    if (others.length) queueFilesToTray(others);
  });

  sendBtn?.addEventListener("click", sendCurrentMessage);
  root.querySelector("[data-chat-reply-cancel]")?.addEventListener("click", clearReplyTarget);

  // 工具栏：图片、文件、@ 按钮
  imageInput?.addEventListener("change", () => { queueImagesToTray(imageInput.files); imageInput.value = ""; });
  fileInput?.addEventListener("change", () => { queueFilesToTray(fileInput.files); fileInput.value = ""; });
  mentionToggleBtn?.addEventListener("click", async ev => {
    ev.stopPropagation();
    const conv = getActiveConversation();
    if (!conv || conv.type !== "group" || !inputBox) return;
    await ensureGroupMembersLoaded(conv.id);
    const pos = inputBox.selectionStart ?? inputBox.value.length;
    const needSpace = pos > 0 && !/\s/.test(inputBox.value[pos - 1]);
    const prefix = needSpace ? " @" : "@";
    inputBox.value = `${inputBox.value.slice(0, pos)}${prefix}${inputBox.value.slice(pos)}`;
    const nextPos = pos + prefix.length;
    inputBox.setSelectionRange(nextPos, nextPos);
    mentionTriggerPos = nextPos - 1;
    mentionFilter = "";
    mentionActiveIdx = 0;
    mentionPickerOpen = true;
    renderMentionPopover();
    inputBox.focus();
  });

  // 待发送托盘点击：预览大图、重编代码、移除单个项
  draftTrayEl?.addEventListener("click", ev => {
    const rmImg = ev.target.closest?.("[data-draft-rm-img]");
    if (rmImg) {
      const idx = Number(rmImg.dataset.draftRmImg);
      const removed = draftImages.splice(idx, 1)[0];
      if (removed?.previewUrl?.startsWith("blob:")) URL.revokeObjectURL(removed.previewUrl);
      renderDraftTray();
      return;
    }
    const rmFile = ev.target.closest?.("[data-draft-rm-file]");
    if (rmFile) {
      draftFiles.splice(Number(rmFile.dataset.draftRmFile), 1);
      renderDraftTray();
      return;
    }
    if (ev.target.closest?.("[data-draft-rm-code]")) {
      draftCode = null;
      renderDraftTray();
      return;
    }
    if (ev.target.closest?.("[data-draft-edit-code]")) {
      openCodeEditorPanel(true);
      return;
    }
    const previewImg = ev.target.closest?.("[data-draft-img-preview]");
    if (previewImg) {
      const idx = Number(previewImg.dataset.draftImgPreview);
      const gallery = draftImages.map(item => ({ src: item.previewUrl, name: item.name, downloadUrl: item.previewUrl }));
      window.openImageLightbox?.(gallery, idx);
    }
  });

  // 复用 CodeMirror 代码块面板事件
  codeInsertBtn?.addEventListener("click", ev => {
    ev.stopPropagation();
    if (codeEditorPanel && !codeEditorPanel.hidden) closeCodeEditorPanel();
    else openCodeEditorPanel(Boolean(draftCode));
  });
  codeEditorCancel?.addEventListener("click", closeCodeEditorPanel);
  codeEditorSave?.addEventListener("click", () => { stageCodeToTray(); });
  codeSendNowBtn?.addEventListener("click", () => {
    if (stageCodeToTray()) sendCurrentMessage();
  });

  languageTrigger?.addEventListener("click", ev => {
    ev.stopPropagation();
    if (!languageMenu) return;
    languageMenu.hidden = !languageMenu.hidden;
    languageTrigger.setAttribute("aria-expanded", String(!languageMenu.hidden));
    if (!languageMenu.hidden) {
      languageMenu.style.left = "0px";
      if (languageSearch) languageSearch.value = "";
      filterLanguagePicker("");
      renderRecentLangChips();
      // 若右侧空间不足，自动向左微调防止语言下拉框越出右边界
      requestAnimationFrame(() => {
        const menuRect = languageMenu.getBoundingClientRect();
        const maxRight = (workspace?.getBoundingClientRect().right ?? window.innerWidth) - 12;
        if (menuRect.right > maxRight) {
          const shift = Math.ceil(menuRect.right - maxRight);
          languageMenu.style.left = `${-shift}px`;
        }
      });
      languageSearch?.focus();
    }
  });

  const filterLanguagePicker = rawQuery => {
    const q = (rawQuery || "").trim().toLowerCase();
    if (languageQuick) languageQuick.hidden = q.length > 0;
    let exact = false;
    languageOptions.forEach(opt => {
      const val = (opt.dataset.languageValue || "").toLowerCase();
      const lbl = (opt.textContent || "").trim().toLowerCase();
      const hay = `${lbl} ${val} ${opt.dataset.languageAlias || ""}`.toLowerCase();
      if (q && (val === q || lbl === q)) exact = true;
      opt.hidden = q.length > 0 && !hay.includes(q);
    });
    languageGroups.forEach(grp => {
      grp.hidden = !Array.from(grp.querySelectorAll("[data-language-value]")).some(o => !o.hidden);
    });
    if (languageCustomBtn) {
      const clean = (rawQuery || "").trim().replace(/[^A-Za-z0-9_+#.-]/g, "").slice(0, 24);
      if (q && !exact && /^[A-Za-z]/.test(clean)) {
        languageCustomBtn.dataset.customLanguage = clean;
        languageCustomBtn.textContent = `+ 使用自定义语言「${clean}」`;
        languageCustomBtn.hidden = false;
      } else {
        languageCustomBtn.hidden = true;
      }
    }
  };

  languageSearch?.addEventListener("input", () => filterLanguagePicker(languageSearch.value));
  languageMenu?.addEventListener("click", ev => {
    const opt = ev.target.closest?.("[data-language-value]");
    if (opt && sourceLanguageInput) {
      sourceLanguageInput.value = opt.dataset.languageValue;
      rememberRecentLang(opt.dataset.languageValue);
      languageMenu.hidden = true;
      syncCodeLanguageUI();
      return;
    }
    const chip = ev.target.closest?.("[data-language-pick]");
    if (chip && sourceLanguageInput) {
      sourceLanguageInput.value = chip.dataset.languagePick;
      if (chip.dataset.languagePick !== "auto") rememberRecentLang(chip.dataset.languagePick);
      languageMenu.hidden = true;
      syncCodeLanguageUI();
      return;
    }
    const custom = ev.target.closest?.("[data-language-custom]");
    if (custom?.dataset.customLanguage && sourceLanguageInput) {
      sourceLanguageInput.value = custom.dataset.customLanguage;
      languageMenu.hidden = true;
      syncCodeLanguageUI();
    }
  });

  // 复用分类搜索、跨分类检索与最近使用表情面板事件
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
  const recordRecentEmoji = sym => {
    if (!sym) return;
    const next = [sym, ...loadRecentEmojis().filter(x => x !== sym)].slice(0, MAX_RECENT_EMOJIS);
    try { localStorage.setItem(RECENT_EMOJI_KEY, JSON.stringify(next)); } catch {}
    renderRecentEmojis();
  };
  const renderRecentEmojis = () => {
    if (!emojiRecentEl) return;
    const q = (emojiSearchInput?.value || "").trim();
    const list = loadRecentEmojis();
    if (q || activeEmojiCat !== "all" || list.length === 0) {
      emojiRecentEl.hidden = true;
      return;
    }
    emojiRecentEl.hidden = false;
    emojiRecentEl.innerHTML = "";
    const head = document.createElement("div");
    head.className = "chat-emoji-section-title";
    head.textContent = "最近使用";
    const row = document.createElement("div");
    row.className = "chat-emoji-recent-grid";
    list.forEach(sym => {
      const b = document.createElement("button");
      b.type = "button";
      b.dataset.chatEmoji = sym;
      b.textContent = sym;
      row.append(b);
    });
    emojiRecentEl.append(head, row);
  };

  let activeEmojiCat = "all";
  const filterEmojis = () => {
    const q = (emojiSearchInput?.value || "").trim().toLowerCase();
    let visibleCount = 0;
    emojiGrid?.querySelectorAll("[data-chat-emoji]").forEach(btn => {
      const catOk = q.length > 0 || activeEmojiCat === "all" || btn.dataset.emojiCat === activeEmojiCat;
      const kwOk = !q || (btn.dataset.emojiKw || "").toLowerCase().includes(q) || (btn.dataset.chatEmoji || "").includes(q);
      const show = catOk && kwOk;
      btn.hidden = !show;
      if (show) visibleCount += 1;
    });
    if (emojiEmptyEl) emojiEmptyEl.hidden = visibleCount > 0;
    renderRecentEmojis();
  };

  const insertEmojiToChat = sym => {
    if (!sym || !inputBox) return;
    const pos = inputBox.selectionStart ?? inputBox.value.length;
    inputBox.value = `${inputBox.value.slice(0, pos)}${sym}${inputBox.value.slice(pos)}`;
    const next = pos + sym.length;
    inputBox.setSelectionRange(next, next);
    inputBox.focus();
    recordRecentEmoji(sym);
  };

  emojiToggleBtn?.addEventListener("click", ev => {
    ev.stopPropagation();
    const willOpen = emojiPanel?.hidden;
    closeAllPopovers();
    if (willOpen && emojiPanel) {
      emojiPanel.hidden = false;
      emojiToggleBtn.classList.add("active");
      filterEmojis();
      emojiSearchInput?.focus();
    }
  });
  emojiSearchInput?.addEventListener("input", filterEmojis);
  emojiPanel?.querySelectorAll("[data-chat-emoji-tab]").forEach(tab => {
    tab.addEventListener("click", () => {
      activeEmojiCat = tab.dataset.chatEmojiTab || "all";
      emojiPanel.querySelectorAll("[data-chat-emoji-tab]").forEach(t => {
        const active = t === tab;
        t.classList.toggle("active", active);
        t.setAttribute("aria-selected", active ? "true" : "false");
      });
      if (emojiSearchInput && emojiSearchInput.value) emojiSearchInput.value = "";
      filterEmojis();
      emojiGrid?.scrollTo(0, 0);
    });
  });
  emojiPanel?.addEventListener("click", ev => {
    const btn = ev.target.closest?.("[data-chat-emoji]");
    if (!btn) return;
    insertEmojiToChat(btn.dataset.chatEmoji || "");
  });

  // 输入区高度上下拖拽
  let resizing = false, resizeStartY = 0, resizeStartH = 74;
  resizerEl?.addEventListener("mousedown", ev => {
    if (!inputBox) return;
    resizing = true;
    resizeStartY = ev.clientY;
    resizeStartH = inputBox.offsetHeight;
    document.body.style.cursor = "ns-resize";
    ev.preventDefault();
  });
  window.addEventListener("mousemove", ev => {
    if (!resizing || !inputBox) return;
    const nextH = Math.min(240, Math.max(46, resizeStartH + (resizeStartY - ev.clientY)));
    inputBox.style.height = `${nextH}px`;
  });
  window.addEventListener("mouseup", () => {
    if (resizing) {
      resizing = false;
      document.body.style.cursor = "";
    }
  });

  // 顶部搜索与会话内搜索
  globalSearchInput?.addEventListener("input", () => {
    const val = globalSearchInput.value || "";
    if (globalClearBtn) globalClearBtn.hidden = !val;
    clearTimeout(globalSearchTimer);
    globalSearchTimer = setTimeout(() => runUnifiedGlobalSearch(val), 180);
  });
  globalClearBtn?.addEventListener("click", () => {
    if (globalSearchInput) globalSearchInput.value = "";
    if (globalClearBtn) globalClearBtn.hidden = true;
    if (globalResultsEl) globalResultsEl.hidden = true;
  });
  globalResultsEl?.addEventListener("click", async ev => {
    const convBtn = ev.target.closest?.("[data-search-conv]");
    if (convBtn) {
      globalResultsEl.hidden = true;
      if (globalSearchInput) globalSearchInput.value = "";
      if (globalClearBtn) globalClearBtn.hidden = true;
      await selectConversation(Number(convBtn.dataset.searchConv));
      return;
    }
    const directBtn = ev.target.closest?.("[data-search-direct-user]");
    if (directBtn) {
      globalResultsEl.hidden = true;
      if (globalSearchInput) globalSearchInput.value = "";
      if (globalClearBtn) globalClearBtn.hidden = true;
      await startOrOpenDirectChat(Number(directBtn.dataset.searchDirectUser));
      return;
    }
    const hitBtn = ev.target.closest?.("[data-hit-msg]");
    if (hitBtn) {
      globalResultsEl.hidden = true;
      if (globalSearchInput) globalSearchInput.value = "";
      if (globalClearBtn) globalClearBtn.hidden = true;
      await jumpToMessage(Number(hitBtn.dataset.hitMsg), Number(hitBtn.dataset.hitConv));
    }
  });

  inSearchToggleBtn?.addEventListener("click", () => {
    if (!inSearchBar) return;
    inSearchBar.hidden = !inSearchBar.hidden;
    inSearchToggleBtn.classList.toggle("active", !inSearchBar.hidden);
    if (!inSearchBar.hidden) inSearchInput?.focus();
    else if (inSearchResultsEl) inSearchResultsEl.hidden = true;
  });
  root.querySelector("[data-chat-insearch-close]")?.addEventListener("click", () => {
    if (inSearchBar) inSearchBar.hidden = true;
    inSearchToggleBtn?.classList.remove("active");
    if (inSearchResultsEl) inSearchResultsEl.hidden = true;
  });
  inSearchInput?.addEventListener("input", () => {
    clearTimeout(inSearchTimer);
    inSearchTimer = setTimeout(() => runInConversationSearch(inSearchInput.value), 200);
  });
  inSearchResultsEl?.addEventListener("click", ev => {
    const hit = ev.target.closest?.("[data-hit-msg]");
    if (hit) {
      inSearchResultsEl.hidden = true;
      jumpToMessage(Number(hit.dataset.hitMsg), Number(hit.dataset.hitConv));
    }
  });

  // 抽屉与 + 快捷菜单
  infoToggleBtn?.addEventListener("click", () => {
    if (!infoDrawer) return;
    if (!isInfoDrawerOpen()) { drawerEditingTitle = false; openInfoDrawer("main"); }
    else { closeInfoDrawer(); }
  });
  drawerBackBtn?.addEventListener("click", () => openInfoDrawer("main"));
  drawerScrim?.addEventListener("click", closeInfoDrawer);
  root.querySelector("[data-chat-info-close]")?.addEventListener("click", closeInfoDrawer);

  plusBtn?.addEventListener("click", ev => {
    ev.stopPropagation();
    if (plusMenu) plusMenu.hidden = !plusMenu.hidden;
  });
  root.querySelectorAll("[data-chat-open-new]").forEach(btn => {
    btn.addEventListener("click", () => openNewModal(btn.dataset.chatOpenNew || "direct"));
  });

  // 发起私聊 / 创建群聊弹窗事件
  root.querySelectorAll("[data-chat-new-close]").forEach(el => {
    el.addEventListener("click", () => { if (newModal) newModal.hidden = true; });
  });
  root.querySelectorAll("[data-chat-new-tab]").forEach(tab => {
    tab.addEventListener("click", () => switchNewModalTab(tab.dataset.chatNewTab || "direct"));
  });
  contactSearchInput?.addEventListener("input", renderNewModalLists);
  groupSearchInput?.addEventListener("input", renderNewModalLists);
  contactListEl?.addEventListener("click", async ev => {
    const btn = ev.target.closest?.("[data-pick-direct]");
    if (!btn) return;
    if (newModal) newModal.hidden = true;
    await startOrOpenDirectChat(Number(btn.dataset.pickDirect));
  });
  groupMembersEl?.addEventListener("change", ev => {
    const chk = ev.target.closest?.("[data-pick-group-user]");
    if (!chk) return;
    const uid = Number(chk.dataset.pickGroupUser);
    if (chk.checked) selectedNewGroupIds.add(uid);
    else selectedNewGroupIds.delete(uid);
    renderNewModalLists();
  });
  groupPickedEl?.addEventListener("click", ev => {
    const rm = ev.target.closest?.("[data-unpick-group-user]");
    if (!rm) return;
    selectedNewGroupIds.delete(Number(rm.dataset.unpickGroupUser));
    renderNewModalLists();
  });
  groupClearBtn?.addEventListener("click", () => { selectedNewGroupIds.clear(); renderNewModalLists(); });
  root.querySelector("[data-chat-group-create]")?.addEventListener("click", async () => {
    if (selectedNewGroupIds.size === 0) {
      showToast("请至少选择 1 位成员创建群聊");
      return;
    }
    const resp = await fetch("/api/chat/conversations/group", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      credentials: "same-origin",
      body: JSON.stringify({
        title: groupTitleInput?.value || "",
        memberUserIds: Array.from(selectedNewGroupIds)
      })
    });
    const data = await resp.json().catch(() => ({}));
    if (resp.ok) {
      if (newModal) newModal.hidden = true;
      await refreshConversations();
      await selectConversation(data.id);
      showToast(`已创建群聊「${data.title}」`);
    } else {
      showToast(data?.message || "创建群聊失败");
    }
  });

  // 双栏群成员增删弹窗事件
  root.querySelectorAll("[data-chat-mp-close]").forEach(el => {
    el.addEventListener("click", () => { if (mpModal) mpModal.hidden = true; });
  });
  mpSearchInput?.addEventListener("input", renderMemberPickerModal);
  mpClearBtn?.addEventListener("click", () => { mpSelectedIds.clear(); renderMemberPickerModal(); });
  mpLeftEl?.addEventListener("change", ev => {
    const chk = ev.target.closest?.("[data-mp-pick]");
    if (!chk) return;
    const uid = Number(chk.dataset.mpPick);
    if (chk.checked) mpSelectedIds.add(uid);
    else mpSelectedIds.delete(uid);
    renderMemberPickerModal();
  });
  mpRightEl?.addEventListener("click", ev => {
    const rm = ev.target.closest?.("[data-mp-unpick]");
    if (!rm) return;
    mpSelectedIds.delete(Number(rm.dataset.mpUnpick));
    renderMemberPickerModal();
  });
  mpSubmitBtn?.addEventListener("click", async () => {
    if (!mpTargetConvId || mpSelectedIds.size === 0) return;
    const userIds = Array.from(mpSelectedIds);
    if (mpMode === "add") {
      const resp = await fetch(`/api/chat/conversations/${mpTargetConvId}/members`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        credentials: "same-origin",
        body: JSON.stringify({ userIds })
      });
      if (resp.ok) {
        if (mpModal) mpModal.hidden = true;
        groupMembersCache.delete(mpTargetConvId);
        await refreshConversations();
        if (isInfoDrawerOpen()) await openInfoDrawer(drawerView);
        showToast(`已邀请 ${userIds.length} 位成员加入群聊`);
      } else {
        const err = await resp.json().catch(() => ({}));
        showToast(err?.message || "邀请成员失败");
      }
    } else {
      if (mpModal) mpModal.hidden = true;
      openConfirm(`确认批量移出 ${userIds.length} 位群成员？`, "移出后所选成员将无法再接收该群聊消息，群内将记录系统提示。", async () => {
        const resp = await fetch(`/api/chat/conversations/${mpTargetConvId}/members/remove-batch`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          credentials: "same-origin",
          body: JSON.stringify({ userIds })
        });
        if (resp.ok) {
          groupMembersCache.delete(mpTargetConvId);
          await refreshConversations();
          if (isInfoDrawerOpen()) await openInfoDrawer(drawerView);
          showToast(`已移出 ${userIds.length} 位群成员`);
        } else {
          const err = await resp.json().catch(() => ({}));
          showToast(err?.message || "批量移出失败");
        }
      }, { okLabel: "确认移出" });
    }
  });

  // 主动转让群主弹窗事件
  root.querySelectorAll("[data-chat-transfer-close]").forEach(el => {
    el.addEventListener("click", () => { if (transferModal) transferModal.hidden = true; });
  });
  transferSearchInput?.addEventListener("input", renderTransferOwnerList);
  transferListEl?.addEventListener("change", ev => {
    const radio = ev.target.closest?.('input[name="chatTransferOwnerPick"]');
    if (!radio) return;
    transferSelectedUid = Number(radio.value);
    if (transferSubmitBtn) transferSubmitBtn.disabled = !transferSelectedUid;
  });
  transferSubmitBtn?.addEventListener("click", () => {
    if (!transferTargetConvId || !transferSelectedUid) return;
    const member = drawerMembers.find(m => m.userId === transferSelectedUid);
    executeTransferOwner(transferTargetConvId, transferSelectedUid, member?.displayName || "所选成员");
  });

  // 确认弹窗事件
  root.querySelectorAll("[data-chat-confirm-cancel]").forEach(el => {
    el.addEventListener("click", closeConfirm);
  });
  confirmAltBtn?.addEventListener("click", () => {
    const handler = confirmAltHandler;
    closeConfirm();
    if (typeof handler === "function") handler();
  });
  confirmOkBtn?.addEventListener("click", () => {
    const handler = confirmOkHandler;
    closeConfirm();
    if (typeof handler === "function") handler();
  });

  // 多选操作栏、双栏转发弹窗与居中聊天记录阅读器事件
  selectClearBtn?.addEventListener("click", () => {
    selectedMessageIds.clear();
    msgListEl?.querySelectorAll(".chat-msg-row.is-selected").forEach(r => r.classList.remove("is-selected"));
    syncSelectionBarUI();
  });
  selectCancelBtn?.addEventListener("click", exitSelectionMode);
  actMergeBtn?.addEventListener("click", () => openForwardModal("merged", Array.from(selectedMessageIds)));
  actSeparateBtn?.addEventListener("click", () => openForwardModal("separate", Array.from(selectedMessageIds)));
  actBatchDeleteBtn?.addEventListener("click", batchDeleteSelectedMessages);

  root.querySelectorAll("[data-chat-fwd-close]").forEach(el => {
    el.addEventListener("click", closeForwardModal);
  });
  fwdSearchInput?.addEventListener("input", renderForwardModalLists);
  fwdClearBtn?.addEventListener("click", () => {
    fwdPickedTargets.clear();
    renderForwardModalLists();
  });
  fwdLeftEl?.addEventListener("change", ev => {
    const chk = ev.target.closest?.("[data-fwd-pick-key]");
    if (!chk) return;
    const key = chk.dataset.fwdPickKey;
    if (chk.checked) {
      if (fwdPickedTargets.size >= MAX_FORWARD_TARGETS) {
        chk.checked = false;
        showToast(`单次最多同时转发给 ${MAX_FORWARD_TARGETS} 个目标`);
        return;
      }
      fwdPickedTargets.set(key, {
        key,
        kind: chk.dataset.fwdKind,
        id: Number(chk.dataset.fwdId),
        title: chk.dataset.fwdTitle || "",
        initial: chk.dataset.fwdInitial || "?",
        avatarHue: Number(chk.dataset.fwdHue) || 204,
        convType: chk.dataset.fwdConvtype || "direct"
      });
    } else {
      fwdPickedTargets.delete(key);
    }
    renderForwardModalLists();
  });
  fwdRightEl?.addEventListener("click", ev => {
    const rm = ev.target.closest?.("[data-fwd-unpick]");
    if (!rm) return;
    fwdPickedTargets.delete(rm.dataset.fwdUnpick);
    renderForwardModalLists();
  });
  fwdSubmitBtn?.addEventListener("click", submitForwardMessages);
  fwdCommentInput?.addEventListener("keydown", ev => {
    if (ev.key === "Enter" && !ev.isComposing && fwdPickedTargets.size > 0) {
      ev.preventDefault();
      submitForwardMessages();
    }
  });

  root.querySelectorAll("[data-chat-bundle-close]").forEach(el => {
    el.addEventListener("click", closeBundleModal);
  });
  bundleBackBtn?.addEventListener("click", popForwardBundleLayer);

  // 全局空白点击与 Esc 收起浮层
  document.addEventListener("click", ev => {
    if (ctxMenuEl && !ctxMenuEl.hidden && !ev.target.closest?.("[data-chat-ctx-menu]")) {
      ctxMenuEl.hidden = true;
    }
    if (readersPopEl && !readersPopEl.hidden && !ev.target.closest?.("[data-chat-readers-pop], [data-read-msg-id]")) {
      closeReadersPopover();
    }
    if (userCardPopEl && !userCardPopEl.hidden && !ev.target.closest?.("[data-chat-user-card], [data-user-card-uid]")) {
      closeUserCardPopover();
    }
    if (plusMenu && !plusMenu.hidden && !ev.target.closest?.("[data-chat-plus-btn], [data-chat-plus-menu]")) {
      plusMenu.hidden = true;
    }
    if (globalResultsEl && !globalResultsEl.hidden && !ev.target.closest?.("[data-chat-global-search-wrap]")) {
      globalResultsEl.hidden = true;
    }
    if (emojiPanel && !emojiPanel.hidden && !ev.target.closest?.("[data-chat-emoji-panel], [data-chat-emoji-toggle]")) {
      emojiPanel.hidden = true;
      emojiToggleBtn?.classList.remove("active");
    }
    if (languageMenu && !languageMenu.hidden && !ev.target.closest?.("[data-language-picker]")) {
      languageMenu.hidden = true;
    }
    if (mentionPopEl && !mentionPopEl.hidden && !ev.target.closest?.("[data-chat-mention-pop], [data-chat-mention-toggle], [data-chat-input]")) {
      mentionPopEl.hidden = true;
      mentionPickerOpen = false;
    }
  });

  document.addEventListener("keydown", ev => {
    if (ev.key === "Escape") {
      closeAllPopovers();
      closeCodeEditorPanel();
      if (bundleModal && !bundleModal.hidden) { closeBundleModal(); return; }
      if (fwdModal && !fwdModal.hidden) { closeForwardModal(); return; }
      if (confirmModal && !confirmModal.hidden) { closeConfirm(); return; }
      if (newModal && !newModal.hidden) { newModal.hidden = true; return; }
      if (mpModal && !mpModal.hidden) { mpModal.hidden = true; return; }
      if (transferModal && !transferModal.hidden) { transferModal.hidden = true; return; }
      if (isInfoDrawerOpen()) { closeInfoDrawer(); return; }
      if (selectionMode) { exitSelectionMode(); }
    }
  });

  /* ---------------- 14. 首屏初始化与直达定位 ---------------- */
  renderConversationList();
  renderThreadHeader();
  if (activeConversationId) {
    const activeConv = getActiveConversation();
    if (activeConv?.type === "group") {
      ensureGroupMembersLoaded(activeConversationId);
    }

    if (initialTargetMessageId) {
      renderMessages("none");
      requestAnimationFrame(async () => {
        highlightMessageElement(initialTargetMessageId);
        // 清理通过跨页 @ 浮窗点入的那条 @ 未读状态
        if (activeConv && Array.isArray(activeConv.unreadMentionMessageIds)) {
          activeConv.unreadMentionMessageIds = activeConv.unreadMentionMessageIds.filter(id => id !== initialTargetMessageId);
          activeConv.unreadMentionCount = activeConv.unreadMentionMessageIds.length;
          renderMentionFloatPill();
          renderConversationList();
        }
        try {
          await fetch(`/api/chat/conversations/${activeConversationId}/mentions/read`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            credentials: "same-origin",
            body: JSON.stringify({ messageId: initialTargetMessageId })
          });
          await syncGlobalUnreadBadge();
        } catch {}
      });
    } else {
      renderMessages("bottom");
    }

    const lastId = messages.length > 0 ? messages[messages.length - 1].id : null;
    if (lastId) markActiveRead(lastId, false);
  }
  syncGlobalUnreadBadge();
  startSignalR();
})();
