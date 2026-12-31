/* ==========================================================================
   Aurequo v1.0.3 - Shared Interactive Controller (index.html, releases.html & docs.html)
   Zero dependencies, high-refresh-rate dt-normalized GPU motion, EN/VI i18n,
   Dark-first theme + screenshot auto-sync, accessible ARIA widgets.
   ========================================================================== */
(() => {
  'use strict';

  const THEME_KEY = 'aurequo-theme';
  const LANG_KEY = 'aurequo-lang';
  const prefersReduced = () => window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ------------------------------------------------------------------------
     1. Bilingual Copy Dictionary (EN default + VI, plain ASCII hyphens only)
     ------------------------------------------------------------------------ */
  const I18N = {
    en: {
      'nav.features': 'Features',
      'nav.agents': 'Agents',
      'nav.native': 'Windows 11',
      'nav.releases': 'Releases',
      'nav.docs': 'Docs',
      'nav.cta': 'Get Aurequo',

      'hero.badge': 'Native AOT x64 for Windows 11',
      'hero.title1': 'One Windows 11 hub',
      'hero.title2': 'for every AI agent.',
      'hero.sub': 'Manage MCP servers and SKILL.md Agent Skills across Antigravity, OpenAI Codex, Claude, Copilot, VS Code, Insiders, JetBrains, OpenCode, Zed, Visual Studio, and Grok Build - local-first, zero Electron.',
      'hero.cta.store': 'Get on Microsoft Store',
      'hero.cta.github': 'View on GitHub',
      'hero.meta': 'Windows 11 x64 (build 22000+) - Free & Open Source (MIT) - 34.49 MB MSIX',
      'hero.tab.mcp': 'MCP Servers',
      'hero.tab.skills': 'Agent Skills',
      'hero.tab.settings': 'Settings',
      'hero.hint': 'Arrow keys switch views - Click to zoom',
      'hero.zoom': 'Inspect full capture',
      'hero.trayPill': '5 MCPs active',

      'agents.eyebrow': 'Unified Ecosystem',
      'agents.title': '12 AI IDEs & agents. One source of truth.',
      'agents.lead': 'Aurequo auto-detects installed tools on Windows and keeps JSON, JSONC, Codex TOML, and SKILL.md folders aligned without cloud sync or vendor lock-in.',
      'agents.coreSub': 'Auto-detect + atomic sync - .aurequo.bak backups',
      'agents.inspectPrefix': 'Selected target:',

      'sync.eyebrow': 'Live Format Bridge',
      'sync.title': 'Write once. Sync cleanly to JSON, JSONC, and Codex TOML.',
      'sync.lead': 'Toggle an MCP server below and watch Aurequo translate it across each agent\'s native schema without corrupting comments, trailing commas, or unrelated entries.',
      'sync.b1': 'Preserves comments and trailing commas in Zed & OpenCode JSONC plus Codex inline mcp_servers tables via AOT-safe surgical patching.',
      'sync.b2': 'Checks updates strictly for version-managed npm and PyPI packages while Test connection probes remote Web MCPs and local binaries cleanly.',
      'sync.b3': 'Writes atomically with automatic .aurequo.bak recovery snapshots before every change.',
      'sync.copy': 'Copy',
      'sync.copied': 'Copied',
      'sync.safe': 'Atomic write + backup',

      'tray.eyebrow': 'Always One Click Away',
      'tray.title': 'System Tray Quick Switcher and native Windows 11 menu.',
      'tray.lead': 'Enable or disable MCP servers, inspect skill updates, or rescan configs straight from the taskbar without pulling the main window into focus.',
      'tray.b1': 'Native Windows 11 right-click tray menu with icons for MCP Servers, Agent Skills, Rescan Configs, Settings, and Exit.',
      'tray.b2': 'Acrylic Quick Switcher groups multi-agent servers cleanly and updates active counts live.',
      'tray.b3': 'Try toggling a server or opening the Windows 11 tray menu right inside the interactive preview.',
      'tray.simSub': 'Agent Quick Switcher',
      'tray.tabMcp': 'MCP Servers',
      'tray.tabSkills': 'Agent Skills',
      'tray.activeCount': '{n} of 3 active',
      'tray.rightClick': 'Right-click Tray Icon',
      'tray.menuMcp': 'Open MCP Servers',
      'tray.menuSkills': 'Open Agent Skills',
      'tray.menuRescan': 'Rescan Configs',
      'tray.menuSettings': 'Settings',
      'tray.menuExit': 'Exit',
      'tray.skill1Desc': 'Up to date - dotnet/skills',
      'tray.skill2Desc': 'Update available - v2.1',
      'tray.skill3Desc': 'Up to date - winapp',

      'native.eyebrow': 'Native Engineering',
      'native.title': 'Built for Windows 11. Not ported to it.',
      'native.lead': '100% pure C# with WinUI 3 and Microsoft.UI.Reactor compiled to Native AOT x64 - zero Chromium runtime, zero WebView2, and crisp physical-pixel rendering across display scales.',
      'native.m1.label': 'Store MSIX package',
      'native.m1.note': '-54.0% smaller than v1.0.1 CoreCLR (74.95 MB) - zero coreclr.dll',
      'native.m2.label': 'Snapshot cache reopen',
      'native.m2.note': 'Native AOT disk snapshot renders lists immediately, verified in background',
      'native.m3.label': 'Mean scroll frame time',
      'native.m3.note': 'PowerToys-style unclipped scroll - 0 ETW hotspots > 16.67 ms',
      'native.m4.label': 'Automated tests',
      'native.m4.note': '219 Core unit tests + 144 WinUI 3 UI tests passing on v1.0.3',
      'native.cmpTitle': 'Aurequo Native AOT vs. Electron / WebView apps',
      'native.cmpCol1': 'Capability',
      'native.cmpCol2': 'Aurequo v1.0.3',
      'native.cmpCol3': 'Electron / WebView',
      'native.r1c1': 'Runtime & UI',
      'native.r1c2': 'Native AOT x64 + WinUI 3',
      'native.r1c3': 'Bundled Chromium + Node',
      'native.r2c1': 'Package size',
      'native.r2c2': '34.49 MB signed MSIX',
      'native.r2c3': '120 - 300+ MB installer',
      'native.r3c1': 'Windows 11 materials',
      'native.r3c2': 'True Mica, Mica Alt & Acrylic',
      'native.r3c3': 'CSS blur approximations',
      'native.r4c1': 'Secrets & privacy',
      'native.r4c2': 'Windows Credential Manager',
      'native.r4c3': 'Plain JSON / cloud account',
      'native.r5c1': 'Updates',
      'native.r5c2': 'Managed by Microsoft Store',
      'native.r5c3': 'Background updater daemon',
      'native.craftTitle': 'What makes v1.0.3 feel native',
      'native.p1t': 'PowerToys-style unclipped smooth scrolling',
      'native.p1d': 'Decoupled CornerRadius chrome eliminates full-viewport DWM clip masks, paired with a pinned Settings header and pixel-snapped 125% sharpness.',
      'native.p2t': 'Instant reopen, stacked toasts & full-doc Preview',
      'native.p2d': '<10 ms snapshot hydration, non-shifting bottom-right toasts, brand-icon dropdowns, and continuous SKILL.md Ctrl+A selection with WinUI 11 MenuFlyout.',
      'native.p3t': 'Adaptive Dark/Light icon & zero telemetry',
      'native.p3d': 'Distinct Dark/Light Plug-in Skill Page icons, optional full-window New Year & Vietnamese Tet themes, and zero background tracking.',

      'media.eyebrow': 'Walkthrough & FAQ',
      'media.title': 'See Aurequo in action in 22 seconds.',
      'media.lead': 'Quick look at managing MCP servers, inspecting SKILL.md files, and toggling tools from the System Tray.',
      'media.vidLeft': '22s showcase - 1080p 60fps original',
      'media.vidRight': 'Full v1.0.3 changelog on GitHub',
      'faq.q1': 'How does Aurequo receive updates?',
      'faq.a1': 'Updates are delivered and verified automatically through Microsoft Store. Store builds do not poll GitHub for app updates.',
      'faq.q2': 'What are the system requirements?',
      'faq.a2': 'Windows 11 (x64), build 22000 or later. Aurequo v1.0.3 is compiled with Native AOT and ships self-contained via Microsoft Store with no separate .NET runtime download.',
      'faq.q3': 'Is it safe to edit my Codex TOML and JSON configs?',
      'faq.a3': 'Yes. Every write uses atomic file replacement and saves a .aurequo.bak backup first. Codex config.toml and Zed/OpenCode JSONC edits use syntax-preserving patchers so unrelated settings, comments, trailing commas, and inline tables stay intact.',
      'faq.q4': 'Where are optional GitHub or GitLab tokens stored?',
      'faq.a4': 'Tokens are optional (only needed for private repos or exceeding GitHub\'s 60 req/hr limit) and are stored strictly in Windows Credential Manager - never in plain-text settings files. Aurequo collects zero telemetry and requires no account.',
      'faq.q5': 'Can I manage project-local workspace skills and MCPs?',
      'faq.a5': 'Yes. Add any project folder during Quick Setup or in Settings -> Workspace folders to scan .agents/skills, .github/skills, .grok/skills, .claude/skills, .codex/skills, and workspace MCP files.',

      'releases.eyebrow': 'Release Notes',
      'releases.title': 'What\'s new in every Aurequo release.',
      'releases.lead': 'Full version history synced with CHANGELOG.md and GitHub Releases - switch tabs to inspect every update from v1.0.0 to v1.0.3.',
      'releases.latest': 'Latest',
      'releases.fullChangelog': 'Read full CHANGELOG.md on GitHub',

      'cta.title': 'Ready to unify your AI coding tools on Windows 11?',
      'cta.sub': 'Install the official signed Native AOT package from Microsoft Store in seconds - free and open source under MIT.',
      'cta.docs': 'Read Documentation',
      'footer.note': 'Aurequo v1.0.3 - Built natively for Windows 11 with WinUI 3 & Microsoft.UI.Reactor.',
      'footer.changelog': 'Changelog',
      'footer.privacy': 'Privacy',
      'footer.issues': 'Issues',
      'footer.license': 'MIT License'
    },
    vi: {
      'nav.features': 'Tính năng',
      'nav.agents': 'AI Agents',
      'nav.native': 'Windows 11',
      'nav.releases': 'Phiên bản',
      'nav.docs': 'Tài liệu',
      'nav.cta': 'Tải Aurequo',

      'hero.badge': 'Native AOT x64 cho Windows 11',
      'hero.title1': 'Một trung tâm Windows 11',
      'hero.title2': 'cho mọi AI agent.',
      'hero.sub': 'Quản lý MCP servers và Agent Skills (SKILL.md) xuyên suốt Antigravity, OpenAI Codex, Claude, Copilot, VS Code, Insiders, JetBrains, OpenCode, Zed, Visual Studio và Grok Build - chạy cục bộ, không Electron.',
      'hero.cta.store': 'Tải từ Microsoft Store',
      'hero.cta.github': 'Xem trên GitHub',
      'hero.meta': 'Windows 11 x64 (build 22000+) - Miễn phí & Mã nguồn mở (MIT) - MSIX 34.49 MB',
      'hero.tab.mcp': 'MCP Servers',
      'hero.tab.skills': 'Agent Skills',
      'hero.tab.settings': 'Cài đặt',
      'hero.hint': 'Phím mũi tên chuyển tab - Nhấn ảnh để phóng to',
      'hero.zoom': 'Xem ảnh full độ phân giải',
      'hero.trayPill': '5 MCP đang bật',

      'agents.eyebrow': 'Hệ sinh thái thống nhất',
      'agents.title': '12 IDE & AI coding agent. Một nguồn quản lý duy nhất.',
      'agents.lead': 'Aurequo tự nhận diện công cụ đang cài trên Windows và đồng bộ chuẩn JSON, JSONC, Codex TOML lẫn thư mục SKILL.md hoàn toàn cục bộ, không phụ thuộc cloud.',
      'agents.coreSub': 'Tự nhận diện + ghi nguyên tử - tự sao lưu .aurequo.bak',
      'agents.inspectPrefix': 'Đích đang chọn:',

      'sync.eyebrow': 'Đồng bộ đa định dạng trực tiếp',
      'sync.title': 'Cấu hình một lần. Đồng bộ chuẩn JSON, JSONC và Codex TOML.',
      'sync.lead': 'Bật hoặc tắt thử một MCP server bên dưới để xem Aurequo tự chuyển đổi chính xác sang định dạng gốc của từng công cụ mà không làm hỏng comment, dấu phẩy cuối dòng hay cấu hình khác.',
      'sync.b1': 'Giữ nguyên comment và dấu phẩy cuối dòng trong JSONC của Zed & OpenCode cùng bảng inline mcp_servers của Codex bằng bộ vá thuần AOT.',
      'sync.b2': 'Chỉ kiểm tra cập nhật với gói npm/PyPI có phiên bản, trong khi nút Kiểm tra kết nối kiểm thử riêng Web MCP và lệnh cục bộ không báo lỗi giả.',
      'sync.b3': 'Ghi tệp nguyên tử kèm bản sao lưu .aurequo.bak tự động trước mọi thay đổi.',
      'sync.copy': 'Sao chép',
      'sync.copied': 'Đã chép',
      'sync.safe': 'Ghi nguyên tử + sao lưu',

      'tray.eyebrow': 'Luôn sẵn sàng trong một cú nhấp',
      'tray.title': 'Quick Switcher khay hệ thống và menu chuột phải Windows 11 gốc.',
      'tray.lead': 'Bật tắt MCP server, xem thông báo cập nhật skill hoặc quét lại cấu hình ngay từ thanh tác vụ mà không cần mở cửa sổ chính.',
      'tray.b1': 'Menu chuột phải Windows 11 gốc đầy đủ biểu tượng cho MCP Servers, Agent Skills, Quét lại cấu hình, Cài đặt và Thoát.',
      'tray.b2': 'Quick Switcher nền Acrylic gom gọn các server đa agent và cập nhật số lượng đang hoạt động theo thời gian thực.',
      'tray.b3': 'Thử gạt công tắc server hoặc bấm mở menu chuột phải Windows 11 ngay trong bản xem trước tương tác.',
      'tray.simSub': 'Bộ chuyển nhanh Agent',
      'tray.tabMcp': 'MCP Servers',
      'tray.tabSkills': 'Agent Skills',
      'tray.activeCount': '{n}/3 đang bật',
      'tray.rightClick': 'Chuột phải icon Tray',
      'tray.menuMcp': 'Mở MCP Servers',
      'tray.menuSkills': 'Mở Agent Skills',
      'tray.menuRescan': 'Quét lại cấu hình',
      'tray.menuSettings': 'Cài đặt',
      'tray.menuExit': 'Thoát',
      'tray.skill1Desc': 'Đã mới nhất - dotnet/skills',
      'tray.skill2Desc': 'Có bản cập nhật - v2.1',
      'tray.skill3Desc': 'Đã mới nhất - winapp',

      'native.eyebrow': 'Kỹ thuật thuần Windows',
      'native.title': 'Xây cho Windows 11. Không phải bản port.',
      'native.lead': '100% C# thuần với WinUI 3 và Microsoft.UI.Reactor biên dịch Native AOT x64 - không nhân Chromium, không WebView2, hiển thị sắc nét đúng điểm ảnh vật lý ở mọi mức scale.',
      'native.m1.label': 'Gói Store MSIX',
      'native.m1.note': 'Giảm -54.0% so với v1.0.1 CoreCLR (74.95 MB) - không có coreclr.dll',
      'native.m2.label': 'Mở lại từ snapshot cache',
      'native.m2.note': 'Disk snapshot thuần Native AOT hiện ngay danh sách, đối chiếu ngầm',
      'native.m3.label': 'Thời gian khung hình cuộn',
      'native.m3.note': 'Cuộn mượt không mặt nạ kiểu PowerToys - 0 hotspot ETW > 16.67 ms',
      'native.m4.label': 'Bài kiểm thử tự động',
      'native.m4.note': '219 Core unit tests + 144 WinUI 3 UI tests đều đạt trên v1.0.3',
      'native.cmpTitle': 'Aurequo Native AOT so với ứng dụng Electron / WebView',
      'native.cmpCol1': 'Tiêu chí',
      'native.cmpCol2': 'Aurequo v1.0.3',
      'native.cmpCol3': 'Electron / WebView',
      'native.r1c1': 'Runtime & giao diện',
      'native.r1c2': 'Native AOT x64 + WinUI 3',
      'native.r1c3': 'Kèm cả Chromium + Node',
      'native.r2c1': 'Dung lượng gói cài',
      'native.r2c2': '34.49 MB MSIX đã ký',
      'native.r2c3': 'Bộ cài 120 - 300+ MB',
      'native.r3c1': 'Chất liệu Windows 11',
      'native.r3c2': 'Mica, Mica Alt & Acrylic thật',
      'native.r3c3': 'Giả lập blur bằng CSS',
      'native.r4c1': 'Bảo mật & riêng tư',
      'native.r4c2': 'Windows Credential Manager',
      'native.r4c3': 'JSON văn bản / tài khoản cloud',
      'native.r5c1': 'Cập nhật ứng dụng',
      'native.r5c2': 'Microsoft Store quản lý',
      'native.r5c3': 'Tiến trình nền kiểm tra riêng',
      'native.craftTitle': 'Điểm tạo nên cảm giác mượt thuần Windows ở v1.0.3',
      'native.p1t': 'Cuộn mượt không mặt nạ kiểu PowerToys',
      'native.p1d': 'Tách khung bo góc ra sau ScrollViewer bỏ mặt nạ clip DWM toàn khung, ghim tiêu đề Cài đặt và căn pixel chuẩn ở mức 125%.',
      'native.p2t': 'Mở lại tức thì, Toast xếp chồng & chọn toàn bài Preview',
      'native.p2d': 'Tải snapshot <10 ms, Toast góc dưới phải không nhảy trang, dropdown Agent có icon thương hiệu và SKILL.md Ctrl+A kèm MenuFlyout WinUI 11.',
      'native.p3t': 'Icon Dark/Light riêng biệt & không telemetry',
      'native.p3d': 'Bộ icon Plug-in Skill Page Dark/Light tách biệt, giao diện Tết Dương lịch & Tết Đinh Mùi toàn màn hình tùy chọn và hoàn toàn riêng tư.',

      'media.eyebrow': 'Video giới thiệu & Hỏi đáp',
      'media.title': 'Trải nghiệm nhanh Aurequo trong 22 giây.',
      'media.lead': 'Tổng quan ngắn gọn cách quản lý MCP servers, xem SKILL.md và bật tắt công cụ từ khay hệ thống.',
      'media.vidLeft': 'Video giới thiệu 22s - 1080p 60fps nguyên bản',
      'media.vidRight': 'Xem đầy đủ Changelog v1.0.3 trên GitHub',
      'faq.q1': 'Aurequo cập nhật phiên bản mới bằng cách nào?',
      'faq.a1': 'Các bản cập nhật được Microsoft Store phân phối và xác thực tự động. Bản Store không tự kiểm tra cập nhật ứng dụng qua GitHub.',
      'faq.q2': 'Yêu cầu hệ thống tối thiểu là gì?',
      'faq.a2': 'Windows 11 (x64) từ bản dựng 22000 trở lên. Aurequo v1.0.3 biên dịch Native AOT và đóng gói trọn bộ trên Microsoft Store, không cần cài thêm .NET runtime.',
      'faq.q3': 'Chỉnh sửa file Codex TOML và JSON có an toàn không?',
      'faq.a3': 'Có. Mọi thao tác ghi đều thay tệp nguyên tử và tạo bản sao lưu .aurequo.bak trước khi sửa. Tệp Codex config.toml và JSONC của Zed/OpenCode được vá giữ nguyên comment, dấu phẩy cuối dòng và các bảng khác.',
      'faq.q4': 'Token GitHub / GitLab tùy chọn được lưu ở đâu?',
      'faq.a4': 'Token là tùy chọn (chỉ cần cho repo riêng tư hoặc vượt giới hạn 60 lượt/giờ của GitHub) và được lưu trực tiếp trong Windows Credential Manager, không bao giờ ghi ra file văn bản thuần.',
      'faq.q5': 'Có quản lý được skill và MCP theo từng thư mục dự án không?',
      'faq.a5': 'Có. Bạn có thể thêm thư mục dự án ngay trong Quick Setup hoặc ở Cài đặt -> Workspace folders để tự quét .agents/skills, .github/skills, .grok/skills, .claude/skills, .codex/skills và tệp MCP cục bộ.',

      'releases.eyebrow': 'Nhật ký phiên bản',
      'releases.title': 'Điểm mới qua từng phiên bản Aurequo.',
      'releases.lead': 'Lịch sử phát hành đồng bộ chuẩn với CHANGELOG.md và GitHub Releases - chuyển tab để xem chi tiết từng bản từ v1.0.0 đến v1.0.3.',
      'releases.latest': 'Mới nhất',
      'releases.fullChangelog': 'Xem đầy đủ CHANGELOG.md trên GitHub',

      'cta.title': 'Sẵn sàng gom gọn mọi công cụ AI trên Windows 11?',
      'cta.sub': 'Cài bản Native AOT chính thức đã ký từ Microsoft Store chỉ trong vài giây - hoàn toàn miễn phí và mã nguồn mở theo giấy phép MIT.',
      'cta.docs': 'Đọc tài liệu hướng dẫn',
      'footer.note': 'Aurequo v1.0.3 - Xây dựng thuần Windows 11 bằng WinUI 3 & Microsoft.UI.Reactor.',
      'footer.changelog': 'Nhật ký thay đổi',
      'footer.privacy': 'Quyền riêng tư',
      'footer.issues': 'Báo lỗi',
      'footer.license': 'Giấy phép MIT'
    }
  };

  /* ------------------------------------------------------------------------
     2. Theme & Language State (Dark-first default, EN default)
     ------------------------------------------------------------------------ */
  let currentTheme = 'dark';
  let currentLang = 'en';

  function applyTheme(theme, persist = true) {
    currentTheme = theme === 'light' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-theme', currentTheme);
    const metaTheme = document.querySelector('meta[name="theme-color"]');
    if (metaTheme) {
      metaTheme.setAttribute('content', currentTheme === 'light' ? '#F4F8FF' : '#07090E');
    }

    // Swap Dark/Light v1.0.3 screenshots automatically
    document.querySelectorAll('img[data-shot-dark][data-shot-light]').forEach((img) => {
      const nextSrc = currentTheme === 'light' ? img.dataset.shotLight : img.dataset.shotDark;
      if (nextSrc && img.getAttribute('src') !== nextSrc) {
        img.setAttribute('src', nextSrc);
      }
    });

    // Swap theme-aware brand SVGs if any
    document.querySelectorAll('img[data-svg-dark][data-svg-light]').forEach((img) => {
      const nextSrc = currentTheme === 'light' ? img.dataset.svgLight : img.dataset.svgDark;
      if (nextSrc && img.getAttribute('src') !== nextSrc) {
        img.setAttribute('src', nextSrc);
      }
    });

    if (persist) {
      try { localStorage.setItem(THEME_KEY, currentTheme); } catch (_) {}
    }
  }

  function t(key) {
    return (I18N[currentLang] && I18N[currentLang][key]) || (I18N.en && I18N.en[key]) || '';
  }

  function applyLang(lang, persist = true) {
    currentLang = lang === 'vi' ? 'vi' : 'en';
    document.documentElement.setAttribute('lang', currentLang === 'vi' ? 'vi' : 'en');
    document.querySelectorAll('[data-i18n]').forEach((el) => {
      const key = el.getAttribute('data-i18n');
      const val = t(key);
      if (val) el.textContent = val;
    });
    document.querySelectorAll('[data-lang-label]').forEach((el) => {
      el.textContent = currentLang === 'vi' ? 'VI' : 'EN';
    });
    document.querySelectorAll('[data-lang-en][data-lang-vi]').forEach((el) => {
      el.textContent = currentLang === 'vi' ? el.getAttribute('data-lang-vi') : el.getAttribute('data-lang-en');
    });
    // Refresh dynamic counters/inspectors
    if (typeof updateTrayCounts === 'function') updateTrayCounts();
    if (typeof updateAgentInspector === 'function') updateAgentInspector();

    if (persist) {
      try { localStorage.setItem(LANG_KEY, currentLang); } catch (_) {}
    }
  }

  function initPreferences() {
    let savedTheme = null;
    let savedLang = null;
    try {
      savedTheme = localStorage.getItem(THEME_KEY);
      savedLang = localStorage.getItem(LANG_KEY);
    } catch (_) {}

    applyTheme(savedTheme === 'light' ? 'light' : 'dark', false);
    applyLang(savedLang === 'vi' ? 'vi' : 'en', false);

    document.querySelectorAll('[data-theme-toggle]').forEach((btn) => {
      btn.addEventListener('click', (e) => {
        const nextTheme = currentTheme === 'dark' ? 'light' : 'dark';
        if (prefersReduced() || typeof document.startViewTransition !== 'function') {
          applyTheme(nextTheme, true);
          return;
        }
        const rect = btn.getBoundingClientRect();
        const x = e.clientX || rect.left + rect.width / 2;
        const y = e.clientY || rect.top + rect.height / 2;
        const maxR = Math.hypot(
          Math.max(x, window.innerWidth - x),
          Math.max(y, window.innerHeight - y)
        );
        const transition = document.startViewTransition(() => {
          applyTheme(nextTheme, true);
        });
        transition.ready.then(() => {
          document.documentElement.animate(
            {
              clipPath: [
                `circle(0px at ${x}px ${y}px)`,
                `circle(${maxR.toFixed(1)}px at ${x}px ${y}px)`
              ]
            },
            {
              duration: 460,
              easing: 'cubic-bezier(0.22, 1, 0.36, 1)',
              pseudoElement: '::view-transition-new(root)'
            }
          );
        }).catch(() => {});
      });
    });

    document.querySelectorAll('[data-lang-toggle]').forEach((btn) => {
      btn.addEventListener('click', () => {
        applyLang(currentLang === 'en' ? 'vi' : 'en', true);
      });
    });
  }

  /* ------------------------------------------------------------------------
     3. Mobile Navigation Drawer
     ------------------------------------------------------------------------ */
  function initMobileNav() {
    const btn = document.getElementById('mobile-menu-btn');
    const drawer = document.getElementById('mobile-drawer');
    if (!btn || !drawer) return;

    const close = () => {
      drawer.hidden = true;
      btn.setAttribute('aria-expanded', 'false');
    };

    btn.addEventListener('click', () => {
      const nextOpen = drawer.hidden;
      drawer.hidden = !nextOpen;
      btn.setAttribute('aria-expanded', String(nextOpen));
    });

    drawer.querySelectorAll('a').forEach((a) => a.addEventListener('click', close));
    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && !drawer.hidden) {
        close();
        btn.focus();
      }
    });
  }

  /* ------------------------------------------------------------------------
     4. Accessible ARIA Tablist Helper (ArrowLeft/Right/Home/End)
     ------------------------------------------------------------------------ */
  function bindTablist(container, onSelect) {
    if (!container) return;
    const tabs = Array.from(container.querySelectorAll('[role="tab"]'));
    if (!tabs.length) return;

    function activate(tab, moveFocus) {
      tabs.forEach((item) => {
        const active = item === tab;
        item.setAttribute('aria-selected', String(active));
        item.setAttribute('tabindex', active ? '0' : '-1');
      });
      if (moveFocus) tab.focus();
      onSelect(tab);
    }

    tabs.forEach((tab, idx) => {
      tab.addEventListener('click', () => activate(tab, false));
      tab.addEventListener('keydown', (e) => {
        let nextIdx = -1;
        if (e.key === 'ArrowRight') nextIdx = (idx + 1) % tabs.length;
        else if (e.key === 'ArrowLeft') nextIdx = (idx - 1 + tabs.length) % tabs.length;
        else if (e.key === 'Home') nextIdx = 0;
        else if (e.key === 'End') nextIdx = tabs.length - 1;
        if (nextIdx >= 0) {
          e.preventDefault();
          activate(tabs[nextIdx], true);
        }
      });
    });
  }

  /* ------------------------------------------------------------------------
     5. Hero Win11 Stage View Switcher
     ------------------------------------------------------------------------ */
  const STAGE_VIEWS = {
    mcp: {
      dark: 'assets/screenshots/mcp-dark.png',
      light: 'assets/screenshots/mcp-light.png',
      altEn: 'Aurequo v1.0.3 MCP Servers manager in Windows 11 Mica',
      altVi: 'Màn hình quản lý MCP Servers của Aurequo v1.0.3 trên Windows 11 Mica',
      title: 'Aurequo v1.0.3 - MCP Servers'
    },
    skills: {
      dark: 'assets/screenshots/skills-dark.png',
      light: 'assets/screenshots/skills-light.png',
      altEn: 'Aurequo v1.0.3 Agent Skills browser with continuous SKILL.md preview',
      altVi: 'Màn hình quản lý Agent Skills với trình xem trước SKILL.md của Aurequo v1.0.3',
      title: 'Aurequo v1.0.3 - Agent Skills'
    },
    settings: {
      dark: 'assets/screenshots/settings-dark.png',
      light: 'assets/screenshots/settings-light.png',
      altEn: 'Aurequo v1.0.3 pure-Reactor Settings page with PowerToys-style smooth scrolling',
      altVi: 'Trang Cài đặt thuần Reactor của Aurequo v1.0.3 với cuộn mượt kiểu PowerToys',
      title: 'Aurequo v1.0.3 - Settings'
    }
  };

  function initHeroStage() {
    const tablist = document.getElementById('hero-stage-tabs');
    const img = document.getElementById('hero-stage-img');
    const trigger = document.getElementById('hero-stage-zoom');
    if (!tablist || !img) return;

    bindTablist(tablist, (tab) => {
      const key = tab.getAttribute('data-stage-view');
      const spec = STAGE_VIEWS[key];
      if (!spec) return;
      img.dataset.shotDark = spec.dark;
      img.dataset.shotLight = spec.light;
      img.setAttribute('src', currentTheme === 'light' ? spec.light : spec.dark);
      img.setAttribute('alt', currentLang === 'vi' ? spec.altVi : spec.altEn);
      if (trigger) trigger.setAttribute('data-zoom-title', spec.title);
    });
  }

  /* ------------------------------------------------------------------------
     6. Ecosystem Hub-and-Spoke 12 AI IDEs & Agents + Universal Inspector
     ------------------------------------------------------------------------ */
  const AGENTS = {
    antigravity: { name: 'Antigravity', path: '%USERPROFILE%\\.gemini\\antigravity\\mcp_config.json', tab: 'antigravity' },
    codex: { name: 'OpenAI Codex', path: '%USERPROFILE%\\.codex\\config.toml', tab: 'codex' },
    claudecode: { name: 'Claude Code', path: '%USERPROFILE%\\.claude.json', tab: 'claude' },
    claudedesktop: { name: 'Claude Desktop', path: '%APPDATA%\\Claude\\claude_desktop_config.json', tab: 'claude' },
    copilot: { name: 'GitHub Copilot', path: '%USERPROFILE%\\.copilot\\mcp-config.json', tab: 'antigravity' },
    vscode: { name: 'VS Code', path: '%APPDATA%\\Code\\User\\mcp.json', tab: 'vscode' },
    vscodeinsiders: { name: 'VS Code Insiders', path: '%APPDATA%\\Code - Insiders\\User\\mcp.json', tab: 'vscode' },
    jetbrains: { name: 'JetBrains IDEs', path: '%USERPROFILE%\\.jetbrains\\mcp\\mcp.json', tab: 'antigravity' },
    opencode: { name: 'OpenCode', path: '%USERPROFILE%\\.config\\opencode\\opencode.jsonc', tab: 'zed' },
    zed: { name: 'Zed', path: '%APPDATA%\\Zed\\settings.json (context_servers)', tab: 'zed' },
    visualstudio: { name: 'Visual Studio', path: '%USERPROFILE%\\.mcp.json', tab: 'vscode' },
    grokbuild: { name: 'Grok Build', path: '%USERPROFILE%\\.cursor\\mcp.json', tab: 'antigravity' },
    universal: { name: 'Universal .agents & Workspaces', path: '<workspace>\\.agents\\skills\\<skill>\\SKILL.md', tab: null }
  };

  let activeAgentKey = 'codex';
  function updateAgentInspector() {
    const label = document.getElementById('hub-inspector-name');
    const pathEl = document.getElementById('hub-inspector-path');
    const info = AGENTS[activeAgentKey];
    if (!info || !label || !pathEl) return;
    label.textContent = info.name;
    pathEl.textContent = info.path;
  }

  function initAgentsHub() {
    const cards = document.querySelectorAll('[data-agent-key]');
    const wires = document.querySelectorAll('#hub-circuit-svg .hub-wire-base');
    const burstWire = document.getElementById('hub-burst-wire');
    const inspector = document.querySelector('.hub-inspector');
    if (!cards.length) return;

    cards.forEach((card) => {
      card.addEventListener('click', () => {
        activeAgentKey = card.getAttribute('data-agent-key') || 'codex';
        cards.forEach((c) => c.setAttribute('aria-pressed', String(c === card)));
        updateAgentInspector();

        // Illuminate the matching Bezier wire and fire a live sync energy burst
        let activePathD = '';
        wires.forEach((w) => {
          const match = w.getAttribute('data-wire') === activeAgentKey;
          w.classList.toggle('is-active', match);
          if (match) activePathD = w.getAttribute('d') || '';
        });

        if (burstWire && activePathD && !prefersReduced()) {
          burstWire.setAttribute('d', activePathD);
          burstWire.classList.remove('hub-packet--burst');
          void burstWire.getBoundingClientRect();
          burstWire.classList.add('hub-packet--burst');
        }

        if (inspector && !prefersReduced()) {
          inspector.classList.remove('is-pulse');
          void inspector.offsetWidth;
          inspector.classList.add('is-pulse');
        }
      });
    });
    updateAgentInspector();
  }

  /* ------------------------------------------------------------------------
     7. Interactive Spotlight 1: Live JSON <-> Codex TOML Sync Preview
     ------------------------------------------------------------------------ */
  const SYNC_SERVERS = {
    context7: {
      enabled: true,
      transport: 'stdio',
      command: 'npx',
      args: ['-y', '@upstash/context7-mcp']
    },
    'microsoft-learn': {
      enabled: true,
      transport: 'http',
      url: 'https://learn.microsoft.com/api/mcp'
    },
    playwright: {
      enabled: false,
      transport: 'stdio',
      command: 'npx',
      args: ['-y', '@playwright/mcp@latest']
    }
  };

  const FORMAT_META = {
    antigravity: { file: '%USERPROFILE%\\.gemini\\antigravity\\mcp_config.json' },
    codex: { file: '%USERPROFILE%\\.codex\\config.toml' },
    zed: { file: '%APPDATA%\\Zed\\settings.json' },
    claude: { file: '%USERPROFILE%\\.claude.json' },
    vscode: { file: '%APPDATA%\\Code\\User\\mcp.json' }
  };

  let activeFormat = 'codex';

  function esc(str) {
    return str.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }

  function buildConfigCode(format) {
    const active = Object.entries(SYNC_SERVERS).filter(([, v]) => v.enabled);
    if (format === 'codex') {
      const lines = ['# Preserved comments and unrelated Codex settings remain untouched'];
      if (!active.length) {
        lines.push('# No MCP servers enabled - toggle a server above to preview sync');
      } else {
        active.forEach(([name, cfg]) => {
          lines.push('');
          lines.push(`[mcp_servers.${name}]`);
          if (cfg.transport === 'http') {
            lines.push(`url = "${cfg.url}"`);
          } else {
            lines.push(`command = "${cfg.command}"`);
            lines.push(`args = [${cfg.args.map((a) => `"${a}"`).join(', ')}]`);
          }
          lines.push('enabled = true');
        });
      }
      const raw = lines.join('\n');
      const html = lines.map((line) => {
        if (line.startsWith('#')) return `<span class="tok-com">${esc(line)}</span>`;
        if (line.startsWith('[')) return `<span class="tok-sec">${esc(line)}</span>`;
        const eq = line.indexOf(' = ');
        if (eq > 0) {
          const k = line.slice(0, eq);
          const v = line.slice(eq + 3);
          const vHtml = v === 'true'
            ? `<span class="tok-bool">${esc(v)}</span>`
            : esc(v).replace(/"([^"]*)"/g, '<span class="tok-str">"$1"</span>');
          return `<span class="tok-key">${esc(k)}</span> = ${vHtml}`;
        }
        return esc(line);
      }).join('\n');
      return { raw, html };
    }

    if (format === 'zed') {
      const lines = [
        '{',
        '  // User comments & trailing commas preserved by JsoncSpanPatcher',
        '  "context_servers": {'
      ];
      if (!active.length) {
        lines.push('    // No MCP servers enabled - toggle a server above to preview');
      } else {
        active.forEach(([name, cfg]) => {
          lines.push(`    "${name}": {`);
          lines.push('      "enabled": true,');
          if (cfg.transport === 'http') {
            lines.push(`      "url": "${cfg.url}",`);
          } else {
            lines.push(`      "command": "${cfg.command}",`);
            lines.push(`      "args": [${cfg.args.map((a) => `"${a}"`).join(', ')}],`);
          }
          lines.push('    },');
        });
      }
      lines.push('  },');
      lines.push('}');
      const raw = lines.join('\n');
      const html = lines.map((line) => {
        if (line.trim().startsWith('//')) return `<span class="tok-com">${esc(line)}</span>`;
        return esc(line)
          .replace(/"([^"]+)"(?=\s*:)/g, '<span class="tok-key">"$1"</span>')
          .replace(/:\s*"([^"]*)"/g, ': <span class="tok-str">"$1"</span>')
          .replace(/:\s*(true|false)/g, ': <span class="tok-bool">$1</span>');
      }).join('\n');
      return { raw, html };
    }

    const rootKey = format === 'vscode' ? 'servers' : 'mcpServers';
    const obj = { [rootKey]: {} };
    active.forEach(([name, cfg]) => {
      if (format === 'vscode') {
        obj[rootKey][name] = cfg.transport === 'http'
          ? { type: 'http', url: cfg.url }
          : { type: 'stdio', command: cfg.command, args: cfg.args };
      } else if (format === 'antigravity') {
        obj[rootKey][name] = cfg.transport === 'http'
          ? { serverUrl: cfg.url }
          : { command: cfg.command, args: cfg.args };
      } else {
        obj[rootKey][name] = cfg.transport === 'http'
          ? { type: 'http', url: cfg.url }
          : { command: cfg.command, args: cfg.args };
      }
    });
    const raw = JSON.stringify(obj, null, 2);
    const html = esc(raw)
      .replace(/"([^"]+)"(?=\s*:)/g, '<span class="tok-key">"$1"</span>')
      .replace(/:\s*"([^"]*)"/g, ': <span class="tok-str">"$1"</span>');
    return { raw, html };
  }

  function initSyncPlayground() {
    const tablist = document.getElementById('sync-format-tabs');
    const codeEl = document.getElementById('sync-code-output');
    const pathEl = document.getElementById('sync-filepath');
    const statusBadge = document.getElementById('sync-status-badge');
    const copyBtn = document.getElementById('sync-copy-btn');
    const chips = document.querySelectorAll('[data-sync-server]');
    if (!tablist || !codeEl) return;

    let lastRaw = '';
    let prevLines = [];
    let statusTimers = [];

    function runAtomicStatusPulse() {
      if (!statusBadge) return;
      statusTimers.forEach(clearTimeout);
      statusTimers = [];
      statusBadge.classList.add('is-writing');
      statusBadge.textContent = currentLang === 'vi' ? 'Đang sao lưu .aurequo.bak...' : 'Writing .aurequo.bak...';
      statusTimers.push(setTimeout(() => {
        statusBadge.textContent = currentLang === 'vi' ? 'Ghi nguyên tử...' : 'Atomic swap...';
      }, 170));
      statusTimers.push(setTimeout(() => {
        statusBadge.classList.remove('is-writing');
        statusBadge.textContent = currentLang === 'vi' ? 'Đã đồng bộ ✓' : 'Synced atomically ✓';
      }, 390));
      statusTimers.push(setTimeout(() => {
        statusBadge.textContent = t('sync.safe');
      }, 2100));
    }

    function render(animateDiff) {
      const built = buildConfigCode(activeFormat);
      lastRaw = built.raw;
      const htmlLines = built.html.split('\n');
      const rawLines = built.raw.split('\n');
      const prevSet = new Set(prevLines);
      const wrapped = htmlLines.map((lineHtml, idx) => {
        const changed = animateDiff && !prefersReduced() && rawLines[idx].trim().length > 0 && !prevSet.has(rawLines[idx]);
        return `<span class="code-line${changed ? ' is-flash' : ''}">${lineHtml || ' '}</span>`;
      }).join('');
      codeEl.innerHTML = wrapped;
      prevLines = rawLines;

      if (pathEl && FORMAT_META[activeFormat]) {
        pathEl.textContent = FORMAT_META[activeFormat].file;
      }
      if (animateDiff) {
        runAtomicStatusPulse();
      }
    }

    bindTablist(tablist, (tab) => {
      activeFormat = tab.getAttribute('data-sync-format') || 'codex';
      render(true);
    });

    chips.forEach((chip) => {
      chip.addEventListener('click', () => {
        const id = chip.getAttribute('data-sync-server');
        if (!id || !SYNC_SERVERS[id]) return;
        SYNC_SERVERS[id].enabled = !SYNC_SERVERS[id].enabled;
        chip.setAttribute('aria-pressed', String(SYNC_SERVERS[id].enabled));
        render(true);
      });
    });

    if (copyBtn) {
      copyBtn.addEventListener('click', async () => {
        try {
          await navigator.clipboard.writeText(lastRaw);
          const span = copyBtn.querySelector('span');
          if (span) {
            span.textContent = t('sync.copied');
            setTimeout(() => { span.textContent = t('sync.copy'); }, 1500);
          }
        } catch (_) {}
      });
    }

    render(false);
  }

  /* ------------------------------------------------------------------------
     8. Interactive Spotlight 2: Mini Acrylic Tray & Native Win11 Menu
     ------------------------------------------------------------------------ */
  let updateTrayCounts = () => {};

  function initTrayPlayground() {
    const tablist = document.getElementById('tray-sim-tabs');
    const mcpList = document.getElementById('tray-panel-mcp');
    const skillList = document.getElementById('tray-panel-skills');
    const countEl = document.getElementById('tray-active-count');
    const switches = document.querySelectorAll('[data-tray-switch]');
    const menuBtn = document.getElementById('tray-menu-trigger');
    const menuEl = document.getElementById('win11-context-menu');
    const toastEl = document.getElementById('tray-toast');
    if (!tablist || !mcpList || !skillList) return;

    updateTrayCounts = () => {
      let enabled = 0;
      switches.forEach((sw) => {
        if (sw.getAttribute('aria-checked') === 'true') enabled++;
      });
      if (countEl) {
        countEl.textContent = t('tray.activeCount').replace('{n}', String(enabled));
      }
    };

    bindTablist(tablist, (tab) => {
      const mode = tab.getAttribute('data-tray-tab');
      const isMcp = mode !== 'skills';
      mcpList.hidden = !isMcp;
      skillList.hidden = isMcp;
    });

    let toastTimer = null;
    function showToast(msg) {
      if (!toastEl) return;
      toastEl.textContent = msg;
      toastEl.hidden = false;
      clearTimeout(toastTimer);
      toastTimer = setTimeout(() => { toastEl.hidden = true; }, 2200);
    }

    switches.forEach((sw) => {
      sw.addEventListener('click', () => {
        const next = sw.getAttribute('aria-checked') !== 'true';
        sw.setAttribute('aria-checked', String(next));
        updateTrayCounts();
        const name = sw.getAttribute('data-tray-switch') || 'MCP';
        showToast(currentLang === 'vi'
          ? `${name}: ${next ? 'Đã bật đồng bộ' : 'Đã tắt'}`
          : `${name}: ${next ? 'Enabled across agents' : 'Disabled'}`);
      });
    });

    if (menuBtn && menuEl) {
      const closeMenu = () => {
        menuEl.hidden = true;
        menuBtn.setAttribute('aria-expanded', 'false');
      };

      menuBtn.addEventListener('click', (e) => {
        e.stopPropagation();
        const nextOpen = menuEl.hidden;
        menuEl.hidden = !nextOpen;
        menuBtn.setAttribute('aria-expanded', String(nextOpen));
      });

      menuEl.querySelectorAll('.ctx-item').forEach((item) => {
        item.addEventListener('click', () => {
          const label = item.textContent.trim();
          closeMenu();
          showToast(label);
        });
      });

      document.addEventListener('click', (e) => {
        if (!menuEl.hidden && !menuEl.contains(e.target) && e.target !== menuBtn) {
          closeMenu();
        }
      });

      window.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && !menuEl.hidden) {
          closeMenu();
          menuBtn.focus();
        }
      });
    }

    updateTrayCounts();
  }

  /* ------------------------------------------------------------------------
     9. Accessible Lightbox Modal
     ------------------------------------------------------------------------ */
  function initLightbox() {
    const modal = document.getElementById('lightbox');
    const modalImg = document.getElementById('lightbox-img');
    const modalTitle = document.getElementById('lightbox-title');
    const closeBtn = document.getElementById('lightbox-close');
    if (!modal || !modalImg || !closeBtn) return;

    let lastTrigger = null;

    function openLightbox(trigger) {
      const img = trigger.querySelector('img');
      if (!img) return;
      lastTrigger = trigger;
      modalImg.setAttribute('src', img.getAttribute('src') || '');
      modalImg.setAttribute('alt', img.getAttribute('alt') || '');
      if (modalTitle) {
        modalTitle.textContent = trigger.getAttribute('data-zoom-title') || img.getAttribute('alt') || 'Aurequo';
      }
      modal.hidden = false;
      closeBtn.focus();
    }

    function closeLightbox() {
      if (modal.hidden) return;
      modal.hidden = true;
      modalImg.removeAttribute('src');
      if (lastTrigger && typeof lastTrigger.focus === 'function') {
        lastTrigger.focus();
      }
      lastTrigger = null;
    }

    document.querySelectorAll('[data-zoom-trigger]').forEach((btn) => {
      btn.addEventListener('click', () => openLightbox(btn));
    });

    closeBtn.addEventListener('click', closeLightbox);
    modal.addEventListener('click', (e) => {
      if (e.target === modal) closeLightbox();
    });
    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && !modal.hidden) closeLightbox();
    });
  }

  /* ------------------------------------------------------------------------
     10. High-Refresh-Rate (60Hz-240Hz) Unified GPU Motion Engine:
         - Interactive Antigravity Stipple + Raycast Volumetric Beams Canvas
         - Hero 3D Scroll Unfold + Z-Parallax Tray Quick Switcher
         - WinUI 3 Fluent Reveal Border/Surface Spotlight + Magnetic CTAs
         - Eased Scroll Number Counters
     ------------------------------------------------------------------------ */
  function initFluentRevealAndMagnetics() {
    if (prefersReduced()) return;

    // WinUI 3 Fluent Reveal lighting on cards and panels
    document.querySelectorAll('[data-fluent-reveal]').forEach((el) => {
      el.addEventListener('pointermove', (e) => {
        const r = el.getBoundingClientRect();
        el.style.setProperty('--mx', `${(e.clientX - r.left).toFixed(1)}px`);
        el.style.setProperty('--my', `${(e.clientY - r.top).toFixed(1)}px`);
        el.style.setProperty('--reveal-opacity', '1');
      }, { passive: true });
      el.addEventListener('pointerleave', () => {
        el.style.setProperty('--reveal-opacity', '0');
      }, { passive: true });
    });

    // Subtle magnetic hover pull on primary CTAs (desktop pointer only)
    document.querySelectorAll('[data-magnetic]').forEach((btn) => {
      btn.addEventListener('pointermove', (e) => {
        if (e.pointerType !== 'mouse') return;
        const r = btn.getBoundingClientRect();
        const dx = ((e.clientX - r.left) / r.width - 0.5) * 9;
        const dy = ((e.clientY - r.top) / r.height - 0.5) * 7;
        btn.style.transform = `translate3d(${dx.toFixed(2)}px, ${dy.toFixed(2)}px, 0)`;
      }, { passive: true });
      btn.addEventListener('pointerleave', () => {
        btn.style.transform = 'translate3d(0, 0, 0)';
      }, { passive: true });
    });

    // 3D Glass Card Micro-Tilt (Metric cards, Agent cards, Mini Tray)
    document.querySelectorAll('[data-tilt]').forEach((card) => {
      const maxDeg = parseFloat(card.getAttribute('data-tilt') || '4.2');
      card.addEventListener('pointermove', (e) => {
        if (e.pointerType !== 'mouse') return;
        const r = card.getBoundingClientRect();
        const px = (e.clientX - r.left) / Math.max(r.width, 1) - 0.5;
        const py = (e.clientY - r.top) / Math.max(r.height, 1) - 0.5;
        const rx = (-py * maxDeg * 2).toFixed(2);
        const ry = (px * maxDeg * 2).toFixed(2);
        card.style.transform = `perspective(900px) rotateX(${rx}deg) rotateY(${ry}deg) translate3d(0, -2px, 0)`;
      }, { passive: true });
      card.addEventListener('pointerleave', () => {
        card.style.transform = '';
      }, { passive: true });
    });
  }

  /* ------------------------------------------------------------------------
     10b. Scroll Progress Beam, Capsule Nav Sliding Pill & Back-to-Top
     ------------------------------------------------------------------------ */
  function initScrollChrome() {
    const capsule = document.querySelector('.nav-capsule');
    const progressBar = document.querySelector('.scroll-progress-bar');
    const navLinksWrap = document.querySelector('.nav-links');
    const navSlider = document.querySelector('.nav-pill-slider');
    const backBtn = document.getElementById('back-to-top');

    // Collect homepage hash-section nav links for live sliding pill
    const sectionLinks = navLinksWrap
      ? Array.from(navLinksWrap.querySelectorAll('a.nav-link[href^="#"]'))
          .map((link) => {
            const id = link.getAttribute('href').slice(1);
            const target = document.getElementById(id);
            return target ? { link, target } : null;
          })
          .filter(Boolean)
      : [];

    const staticCurrent = navLinksWrap ? navLinksWrap.querySelector('a.nav-link[aria-current="page"]') : null;

    function moveSliderTo(link) {
      if (!navSlider || !navLinksWrap || !link) {
        if (navSlider) navSlider.style.opacity = '0';
        return;
      }
      const wrapRect = navLinksWrap.getBoundingClientRect();
      const linkRect = link.getBoundingClientRect();
      if (linkRect.width <= 0) return;
      navSlider.style.width = `${linkRect.width.toFixed(1)}px`;
      navSlider.style.transform = `translate3d(${(linkRect.left - wrapRect.left).toFixed(1)}px, 0, 0)`;
      navSlider.style.opacity = '1';
    }

    function updateScrollChrome() {
      const y = window.scrollY || 0;
      const maxScroll = Math.max(1, document.documentElement.scrollHeight - window.innerHeight);
      const ratio = Math.max(0, Math.min(1, y / maxScroll));

      if (progressBar) {
        progressBar.style.transform = `scaleX(${ratio.toFixed(4)})`;
      }
      if (capsule) {
        capsule.classList.toggle('is-scrolled', y > 24);
      }
      if (backBtn) {
        backBtn.classList.toggle('is-visible', y > 480);
      }

      if (sectionLinks.length) {
        const probeY = y + window.innerHeight * 0.34;
        let activeLink = null;
        for (let i = 0; i < sectionLinks.length; i++) {
          const item = sectionLinks[i];
          if (item.target.offsetTop <= probeY) {
            activeLink = item.link;
          }
        }
        sectionLinks.forEach((item) => {
          item.link.classList.toggle('is-active', item.link === activeLink);
        });
        moveSliderTo(activeLink);
      } else if (staticCurrent) {
        moveSliderTo(staticCurrent);
      }
    }

    if (backBtn) {
      backBtn.addEventListener('click', () => {
        window.scrollTo({ top: 0, behavior: prefersReduced() ? 'auto' : 'smooth' });
      });
    }

    window.addEventListener('scroll', updateScrollChrome, { passive: true });
    window.addEventListener('resize', updateScrollChrome, { passive: true });
    // Re-position slider when language changes text widths
    document.querySelectorAll('[data-lang-toggle]').forEach((b) => {
      b.addEventListener('click', () => requestAnimationFrame(updateScrollChrome));
    });
    requestAnimationFrame(updateScrollChrome);
  }

  function initCounters() {
    const counters = document.querySelectorAll('[data-count-to]');
    if (!counters.length || prefersReduced() || !('IntersectionObserver' in window)) return;

    const animateCounter = (el) => {
      const target = parseFloat(el.getAttribute('data-count-to') || '0');
      const decimals = parseInt(el.getAttribute('data-count-decimals') || '0', 10);
      const suffix = el.getAttribute('data-count-suffix') || '';
      const duration = 950;
      const start = performance.now();

      function step(now) {
        const p = Math.min(1, (now - start) / duration);
        // Cubic ease-out
        const eased = 1 - Math.pow(1 - p, 3);
        const val = target * eased;
        el.textContent = `${val.toFixed(decimals)}${suffix}`;
        if (p < 1) requestAnimationFrame(step);
        else el.textContent = `${target.toFixed(decimals)}${suffix}`;
      }
      requestAnimationFrame(step);
    };

    const obs = new IntersectionObserver((entries) => {
      entries.forEach((entry) => {
        if (entry.isIntersecting) {
          animateCounter(entry.target);
          obs.unobserve(entry.target);
        }
      });
    }, { threshold: 0.35 });

    counters.forEach((el) => obs.observe(el));
  }

  function initHighRefreshMotion() {
    if (prefersReduced()) return;
    const stage = document.getElementById('win11-stage');
    const tray = document.getElementById('hero-stage-tray');
    const orbA = document.querySelector('.ambient-orb--indigo');
    const orbB = document.querySelector('.ambient-orb--cyan');
    const canvas = document.getElementById('ambient-canvas');
    const ctx = canvas ? canvas.getContext('2d') : null;

    let vw = window.innerWidth;
    let vh = window.innerHeight;
    let dpr = Math.min(window.devicePixelRatio || 1, 2);
    let particles = [];

    function resizeCanvas() {
      vw = window.innerWidth;
      vh = window.innerHeight;
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      if (!canvas || !ctx) return;
      canvas.width = Math.round(vw * dpr);
      canvas.height = Math.round(vh * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

      const count = vw < 768 ? 34 : 74;
      particles = Array.from({ length: count }, (_, i) => ({
        x: Math.random() * vw,
        y: Math.random() * vh,
        vx: (Math.random() - 0.5) * 14,
        vy: (Math.random() - 0.5) * 11 - 4,
        r: 1.1 + (i % 3) * 0.65,
        hue: i % 3 === 0 ? 196 : (i % 3 === 1 ? 218 : 238),
        phase: Math.random() * Math.PI * 2
      }));
    }

    resizeCanvas();
    window.addEventListener('resize', resizeCanvas, { passive: true });

    let ptrX = -9999, ptrY = -9999;
    let targetNx = 0, targetNy = 0;
    let curNx = 0, curNy = 0;
    let curUnfold = 0;
    let lastTs = performance.now();
    let rafId = 0;

    window.addEventListener('pointermove', (e) => {
      ptrX = e.clientX;
      ptrY = e.clientY;
      targetNx = Math.max(-1, Math.min(1, (e.clientX / Math.max(vw, 1) - 0.5) * 2));
      targetNy = Math.max(-1, Math.min(1, (e.clientY / Math.max(vh, 1) - 0.5) * 2));
    }, { passive: true });

    window.addEventListener('pointerleave', () => {
      ptrX = -9999;
      ptrY = -9999;
      targetNx = 0;
      targetNy = 0;
    }, { passive: true });

    function drawCanvas(dt, elapsedSec) {
      if (!ctx || !canvas) return;
      ctx.clearRect(0, 0, vw, vh);
      const isLight = currentTheme === 'light';

      // Subtle diagonal Raycast volumetric light shafts
      ctx.save();
      const beamAlpha = isLight ? 0.055 : 0.085;
      const sway = Math.sin(elapsedSec * 0.42) * 32 + curNx * 26;
      const g1 = ctx.createLinearGradient(vw * 0.12 + sway, 0, vw * 0.52 + sway, vh * 0.78);
      g1.addColorStop(0, `rgba(67, 56, 202, ${beamAlpha})`);
      g1.addColorStop(0.5, `rgba(56, 189, 248, ${beamAlpha * 0.85})`);
      g1.addColorStop(1, 'rgba(6, 182, 212, 0)');
      ctx.fillStyle = g1;
      ctx.beginPath();
      ctx.moveTo(vw * 0.02 + sway, 0);
      ctx.lineTo(vw * 0.34 + sway, 0);
      ctx.lineTo(vw * 0.64 + sway, vh * 0.82);
      ctx.lineTo(vw * 0.24 + sway, vh * 0.82);
      ctx.closePath();
      ctx.fill();

      const g2 = ctx.createLinearGradient(vw * 0.88 - sway, 0, vw * 0.48 - sway, vh * 0.72);
      g2.addColorStop(0, `rgba(6, 182, 212, ${beamAlpha * 0.9})`);
      g2.addColorStop(0.55, `rgba(37, 99, 235, ${beamAlpha * 0.65})`);
      g2.addColorStop(1, 'rgba(37, 99, 235, 0)');
      ctx.fillStyle = g2;
      ctx.beginPath();
      ctx.moveTo(vw * 0.68 - sway, 0);
      ctx.lineTo(vw * 0.98 - sway, 0);
      ctx.lineTo(vw * 0.68 - sway, vh * 0.76);
      ctx.lineTo(vw * 0.42 - sway, vh * 0.76);
      ctx.closePath();
      ctx.fill();
      ctx.restore();

      // Antigravity interactive stipple/constellation particles
      const repelRadius = 155;
      for (let i = 0; i < particles.length; i++) {
        const p = particles[i];
        p.x += p.vx * dt;
        p.y += p.vy * dt;
        if (p.x < -10) p.x = vw + 10;
        if (p.x > vw + 10) p.x = -10;
        if (p.y < -10) p.y = vh + 10;
        if (p.y > vh + 10) p.y = -10;

        const dx = p.x - ptrX;
        const dy = p.y - ptrY;
        const dist = Math.hypot(dx, dy);
        let boost = 0;
        if (dist > 1 && dist < repelRadius) {
          const force = (1 - dist / repelRadius);
          p.x += (dx / dist) * force * 36 * dt;
          p.y += (dy / dist) * force * 36 * dt;
          boost = force;

          // Subtle filament link near pointer
          ctx.strokeStyle = isLight
            ? `rgba(37, 99, 235, ${(force * 0.22).toFixed(3)})`
            : `rgba(56, 189, 248, ${(force * 0.28).toFixed(3)})`;
          ctx.lineWidth = 1;
          ctx.beginPath();
          ctx.moveTo(p.x, p.y);
          ctx.lineTo(ptrX, ptrY);
          ctx.stroke();
        }

        const twinkle = 0.55 + 0.45 * Math.sin(elapsedSec * 1.4 + p.phase);
        const alpha = (isLight ? 0.22 : 0.36) * twinkle + boost * 0.48;
        ctx.fillStyle = isLight
          ? `hsla(${p.hue}, 82%, 44%, ${alpha.toFixed(3)})`
          : `hsla(${p.hue}, 92%, 72%, ${alpha.toFixed(3)})`;
        ctx.beginPath();
        ctx.arc(p.x, p.y, p.r + boost * 1.1, 0, Math.PI * 2);
        ctx.fill();
      }
    }

    function tick(now) {
      const dt = Math.min(0.05, Math.max(0.001, (now - lastTs) / 1000));
      lastTs = now;
      const elapsedSec = now / 1000;
      const smooth = 1 - Math.exp(-8 * dt);

      curNx += (targetNx - curNx) * smooth;
      curNy += (targetNy - curNy) * smooth;

      // Hero 3D Scroll Unfold (flattens from 7deg -> 0deg as user scrolls first 280px)
      const scrollProgress = Math.max(0, Math.min(1, (window.scrollY || 0) / 280));
      curUnfold += (scrollProgress - curUnfold) * smooth;

      if (orbA) orbA.style.transform = `translate3d(${(curNx * 22).toFixed(2)}px, ${(curNy * 16).toFixed(2)}px, 0)`;
      if (orbB) orbB.style.transform = `translate3d(${(-curNx * 20).toFixed(2)}px, ${(curNy * 14).toFixed(2)}px, 0)`;

      if (stage && vw >= 900) {
        const rx = (1 - curUnfold) * 6.5 - curNy * 1.4;
        const ry = curNx * 1.6;
        const sc = 0.97 + curUnfold * 0.03;
        stage.style.transform = `rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg) scale3d(${sc.toFixed(4)}, ${sc.toFixed(4)}, 1)`;
      } else if (stage) {
        stage.style.transform = '';
      }

      if (tray && vw >= 960) {
        const zLift = (1 - curUnfold) * 14;
        tray.style.transform = `translate3d(${(-curNx * 9).toFixed(2)}px, ${(zLift - curNy * 7).toFixed(2)}px, 0)`;
      }

      // Bidirectional scroll-scrubbed depth parallax on spotlight stages & shells
      if (vw >= 900) {
        const depthNodes = document.querySelectorAll('[data-scroll-depth]');
        for (let i = 0; i < depthNodes.length; i++) {
          const el = depthNodes[i];
          const r = el.getBoundingClientRect();
          if (r.bottom < -120 || r.top > vh + 120) continue;
          const speed = parseFloat(el.getAttribute('data-scroll-depth') || '20');
          const centered = ((r.top + r.height * 0.5) / vh - 0.5) * 2; // -1..1
          const ty = centered * speed;
          const ry = centered * (speed > 0 ? -1.4 : 1.4);
          el.style.transform = `perspective(1200px) translate3d(0, ${ty.toFixed(2)}px, 0) rotateY(${ry.toFixed(2)}deg)`;
        }
      }

      drawCanvas(dt, elapsedSec);

      if (!document.hidden) {
        rafId = requestAnimationFrame(tick);
      } else {
        rafId = 0;
      }
    }

    rafId = requestAnimationFrame(tick);
    document.addEventListener('visibilitychange', () => {
      if (document.hidden && rafId) {
        cancelAnimationFrame(rafId);
        rafId = 0;
      } else if (!document.hidden && !rafId) {
        lastTs = performance.now();
        rafId = requestAnimationFrame(tick);
      }
    });
  }

  /* ------------------------------------------------------------------------
     11. Choreographed Staggered Scroll Reveal (safe on static captures & print)
     ------------------------------------------------------------------------ */
  function initReveal() {
    const nodes = document.querySelectorAll('[data-reveal]');
    if (!nodes.length || prefersReduced() || !('IntersectionObserver' in window)) {
      nodes.forEach((n) => n.classList.add('is-visible'));
      return;
    }

    // Apply automatic stagger delays for child groups marked [data-stagger]
    document.querySelectorAll('[data-stagger]').forEach((group) => {
      const stepMs = parseInt(group.getAttribute('data-stagger') || '65', 10);
      const children = group.querySelectorAll(':scope > [data-reveal]');
      children.forEach((child, idx) => {
        if (!child.style.getPropertyValue('--reveal-delay')) {
          child.style.setProperty('--reveal-delay', `${Math.min(idx * stepMs, 420)}ms`);
        }
      });
    });

    document.documentElement.classList.add('js-ready');

    const revealInViewport = () => {
      const vh = window.innerHeight || 900;
      nodes.forEach((n) => {
        if (n.classList.contains('is-visible')) return;
        const r = n.getBoundingClientRect();
        if (r.top < vh * 0.98 && r.bottom > -40) {
          n.classList.add('is-visible');
        }
      });
    };

    revealInViewport();

    const observer = new IntersectionObserver((entries) => {
      entries.forEach((entry) => {
        if (entry.isIntersecting) {
          entry.target.classList.add('is-visible');
          observer.unobserve(entry.target);
        }
      });
    }, { rootMargin: '0px 0px -2% 0px', threshold: 0.01 });

    nodes.forEach((n) => {
      if (!n.classList.contains('is-visible')) observer.observe(n);
    });

    // Safety sweep on scroll/resize so fast 120-240Hz flicks never leave any element hidden
    window.addEventListener('scroll', revealInViewport, { passive: true });
    window.addEventListener('resize', revealInViewport, { passive: true });
  }

  /* ------------------------------------------------------------------------
     11b. Dedicated Releases Page Filter Pills & Ctrl+K Search (releases.html)
     ------------------------------------------------------------------------ */
  function initReleasesPage() {
    const entries = Array.from(document.querySelectorAll('[data-timeline-entry]'));
    if (!entries.length) return;

    const pills = Array.from(document.querySelectorAll('[data-release-filter]'));
    const search = document.getElementById('releases-search');
    const empty = document.getElementById('releases-empty');
    let activeCat = 'all';

    function applyFilter() {
      const q = search ? search.value.trim().toLowerCase() : '';
      let visibleEntries = 0;

      entries.forEach((entry) => {
        const items = Array.from(entry.querySelectorAll('[data-rel-cat]'));
        let visibleItems = 0;
        items.forEach((li) => {
          const cat = (li.getAttribute('data-rel-cat') || '').toLowerCase();
          const catMatch = activeCat === 'all' || cat === activeCat;
          const textMatch = !q || li.textContent.toLowerCase().includes(q) || entry.textContent.toLowerCase().includes(q);
          const show = catMatch && textMatch;
          li.hidden = !show;
          if (show) visibleItems++;
        });
        entry.hidden = visibleItems === 0;
        if (visibleItems > 0) visibleEntries++;
      });

      if (empty) empty.hidden = visibleEntries > 0;
    }

    pills.forEach((pill) => {
      pill.addEventListener('click', () => {
        activeCat = (pill.getAttribute('data-release-filter') || 'all').toLowerCase();
        pills.forEach((p) => p.setAttribute('aria-pressed', String(p === pill)));
        applyFilter();
      });
    });

    if (search) {
      search.addEventListener('input', applyFilter);
      window.addEventListener('keydown', (e) => {
        const tag = document.activeElement && document.activeElement.tagName;
        const editing = tag === 'INPUT' || tag === 'TEXTAREA';
        if (((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') || (!editing && e.key === '/')) {
          e.preventDefault();
          search.focus();
          search.select();
        } else if (e.key === 'Escape' && document.activeElement === search && search.value) {
          search.value = '';
          applyFilter();
        }
      });
    }
  }

  /* ------------------------------------------------------------------------
     12. Docs ScrollSpy, Ctrl+K Search, Match Count & Interactive CLI Builder
     ------------------------------------------------------------------------ */
  function initDocsEnhancements() {
    const search = document.getElementById('docs-search');
    const meta = document.getElementById('docs-search-meta');
    const emptyState = document.getElementById('docs-empty');
    const cards = Array.from(document.querySelectorAll('[data-doc-section]'));
    const tocLinks = Array.from(document.querySelectorAll('.docs-nav a[href^="#"]'));

    if (search && cards.length) {
      const applyFilter = () => {
        const q = search.value.trim().toLowerCase();
        let shown = 0;
        cards.forEach((card) => {
          const match = q.length === 0 || card.textContent.toLowerCase().includes(q);
          card.hidden = !match;
          if (match) shown++;
        });
        if (emptyState) emptyState.hidden = shown > 0;
        if (meta) {
          meta.textContent = q.length === 0
            ? ''
            : (currentLang === 'vi'
                ? `Tìm thấy ${shown}/${cards.length} mục`
                : `Showing ${shown} of ${cards.length} sections`);
        }
      };

      search.addEventListener('input', applyFilter);

      // Ctrl+K or '/' focuses search immediately
      window.addEventListener('keydown', (e) => {
        const tag = document.activeElement && document.activeElement.tagName;
        const editing = tag === 'INPUT' || tag === 'TEXTAREA';
        if (((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') || (!editing && e.key === '/')) {
          e.preventDefault();
          search.focus();
          search.select();
        } else if (e.key === 'Escape' && document.activeElement === search && search.value) {
          search.value = '';
          applyFilter();
        }
      });
    }

    // Live ScrollSpy for Docs sticky sidebar
    if (tocLinks.length && cards.length) {
      const pairs = tocLinks.map((a) => {
        const target = document.getElementById(a.getAttribute('href').slice(1));
        return target ? { a, target } : null;
      }).filter(Boolean);

      const updateSpy = () => {
        const y = (window.scrollY || 0) + 140;
        let current = pairs[0];
        for (let i = 0; i < pairs.length; i++) {
          if (!pairs[i].target.hidden && pairs[i].target.offsetTop <= y) {
            current = pairs[i];
          }
        }
        pairs.forEach((p) => p.a.classList.toggle('is-active', p === current));
      };
      window.addEventListener('scroll', updateSpy, { passive: true });
      updateSpy();
    }

    // Interactive CLI Command Builder in Docs Section 5
    const cliOut = document.getElementById('cli-builder-output');
    const cliButtons = document.querySelectorAll('[data-cli-flag]');
    if (cliOut && cliButtons.length) {
      let routeVal = '--route settings';
      const extras = new Set(['--rescan']);

      const renderCli = () => {
        const parts = ['Aurequo.App.exe'];
        if (routeVal) parts.push(routeVal);
        extras.forEach((f) => parts.push(f));
        cliOut.textContent = parts.join(' ');
      };

      cliButtons.forEach((btn) => {
        btn.addEventListener('click', () => {
          const flag = btn.getAttribute('data-cli-flag') || '';
          const group = btn.getAttribute('data-cli-group');
          if (group === 'route') {
            const wasActive = btn.getAttribute('aria-pressed') === 'true';
            document.querySelectorAll('[data-cli-group="route"]').forEach((b) => b.setAttribute('aria-pressed', 'false'));
            if (wasActive) {
              routeVal = '';
            } else {
              btn.setAttribute('aria-pressed', 'true');
              routeVal = flag;
            }
          } else {
            const next = btn.getAttribute('aria-pressed') !== 'true';
            btn.setAttribute('aria-pressed', String(next));
            if (next) extras.add(flag);
            else extras.delete(flag);
          }
          renderCli();
        });
      });
      renderCli();
    }

    // 404 live path display if present
    const errPath = document.getElementById('diag-path');
    if (errPath) {
      errPath.textContent = window.location.pathname || '/unknown';
    }

    document.querySelectorAll('[data-copy-code]').forEach((btn) => {
      btn.addEventListener('click', async () => {
        const pre = btn.parentElement && btn.parentElement.querySelector('pre');
        if (!pre) return;
        try {
          await navigator.clipboard.writeText(pre.textContent || '');
          const orig = btn.textContent;
          btn.textContent = currentLang === 'vi' ? 'Đã chép' : 'Copied';
          setTimeout(() => { btn.textContent = orig; }, 1400);
        } catch (_) {}
      });
    });
  }

  function initReleaseTabs() {
    const tablist = document.getElementById('release-tabs');
    const panels = document.querySelectorAll('[data-release-panel]');
    if (!tablist || !panels.length) return;

    bindTablist(tablist, (tab) => {
      const ver = tab.getAttribute('data-release-ver');
      panels.forEach((p) => {
        p.hidden = p.getAttribute('data-release-panel') !== ver;
      });
    });
  }

  /* ------------------------------------------------------------------------
     Boot
     ------------------------------------------------------------------------ */
  initPreferences();
  initMobileNav();
  initHeroStage();
  initAgentsHub();
  initSyncPlayground();
  initTrayPlayground();
  initReleaseTabs();
  initReleasesPage();
  initLightbox();
  initFluentRevealAndMagnetics();
  initScrollChrome();
  initCounters();
  initHighRefreshMotion();
  initReveal();
  initDocsEnhancements();
})();
