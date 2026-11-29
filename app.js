/* PLATFORM-SHOCK AI – frontend (vanilla JS, hash router).
   Mọi dữ liệu và tính toán lấy từ backend .NET (/api/...). Trình duyệt chỉ lưu token đăng nhập. */
'use strict';

// ---------- Helpers ----------
const $ = (s, r = document) => r.querySelector(s);
const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const js = v => esc(JSON.stringify(v));             // tham số an toàn cho onclick="A.x(${js(v)})"
const fmt = n => (n == null || !isFinite(n)) ? '—' : Math.round(n).toLocaleString('vi-VN') + 'đ';
const fmtN = n => (n == null || !isFinite(n)) ? '—' : Math.round(n).toLocaleString('vi-VN');
const fmtM = n => (n == null || !isFinite(n)) ? '—' : (n / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + ' tr';
const pct = (x, d = 1) => (x == null || !isFinite(x)) ? '—' : (x * 100).toFixed(d).replace('.', ',') + '%';
const fdate = iso => iso ? iso.slice(0, 10).split('-').reverse().join('/') : '—';
const ic = (n, cls = '') => `<i data-lucide="${n}" class="${cls}"></i>`;
const plat = p => PLATFORMS[p] ? `<span class="plat ${p}"><span class="dot"></span>${PLATFORMS[p].name}</span>` : esc(p);
const pname = p => PLATFORMS[p] ? PLATFORMS[p].name : p;
const pad = n => String(n).padStart(3, '0');
const sum = a => a.reduce((x, y) => x + y, 0);

function toast(msg) {
  const t = $('#toast'); t.textContent = msg; t.classList.add('show');
  clearTimeout(toast._t); toast._t = setTimeout(() => t.classList.remove('show'), 3200);
}

// ---------- API client ----------
// Mở bằng file:// thì gọi máy chủ local; còn lại dùng cùng origin (backend phục vụ luôn frontend).
const API = location.protocol === 'file:' ? 'http://localhost:8080' : '';
const store = {
  get: k => { try { return localStorage.getItem(k); } catch (e) { return null; } },
  set: (k, v) => { try { v == null ? localStorage.removeItem(k) : localStorage.setItem(k, v); } catch (e) { /* storage bị chặn */ } },
};
let TOKEN = store.get('psai_token');

async function api(path, opt = {}) {
  const o = { method: opt.method || (opt.body !== undefined || opt.form ? 'POST' : 'GET'), headers: {} };
  if (TOKEN) o.headers.Authorization = 'Bearer ' + TOKEN;
  if (opt.form) o.body = opt.form;
  else if (opt.body !== undefined) { o.headers['Content-Type'] = 'application/json'; o.body = JSON.stringify(opt.body); }
  let r;
  try { r = await fetch(API + path, o); } catch (e) { throw new Error('Không kết nối được máy chủ. Hãy kiểm tra backend đang chạy.'); }
  if (r.status === 401 && TOKEN) { signOut(); throw new Error('Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.'); }
  if (!r.ok) {
    let m = 'Lỗi ' + r.status;
    try {
      const j = await r.json();
      m = j.detail || j.message || (j.errors ? Object.values(j.errors).flat().join(' · ') : j.title) || m;
      if (j.missingRequired && j.missingRequired.length) m += ' Thiếu cột: ' + j.missingRequired.join(', ') + '.';
      if (j.warnings && j.warnings.length) m += ' ' + j.warnings.slice(0, 2).join(' ');
    } catch (e) { /* không phải JSON */ }
    if (r.status === 429) m = 'Thao tác quá nhanh, vui lòng thử lại sau ít phút.';
    throw new Error(m);
  }
  if (opt.blob) return r.blob();
  const t = await r.text();
  return t ? JSON.parse(t) : null;
}
const post = (p, body) => api(p, { method: 'POST', body: body === undefined ? {} : body });
const put = (p, body) => api(p, { method: 'PUT', body });
const del = p => api(p, { method: 'DELETE' });

// ---------- Phiên làm việc ----------
// SES: thông tin dùng chung mọi trang (người dùng, doanh nghiệp, danh sách SKU, số thông báo chưa đọc)
let SES = null;
async function loadSession() {
  const [me, co] = await Promise.all([api('/api/auth/me'), api('/api/company')]);
  SES = { me, co, skus: null, unread: 0 };
}
async function refreshCompany() { SES.co = await api('/api/company'); }
async function ensureSkus(force) { if (force || !SES.skus) SES.skus = await api('/api/skus'); return SES.skus; }
const INDS = () => Object.fromEntries((SES ? SES.co.industries : []).map(i => [i.code, i.name]));
const indName = c => INDS()[c] || c;
function signIn(res) {
  TOKEN = res.token; store.set("psai_token", TOKEN); SES = null; ui.coEdit = null; ui.upload = null; ui.obShops = null;
  nav(res.role === 'admin' ? '#/admin' : res.onboarded ? '#/dashboard' : '#/onboarding/1');
}
function signOut() { TOKEN = null; store.set("psai_token", null); SES = null; ui.authTab = "login"; ui.obShops = null; ui.coEdit = null; }

// UI state (không cần lưu) + dữ liệu trang đang xem (D)
const ui = {
  authTab: 'login', authBusy: false, cfg: null,
  impactPlat: 'ALL', impactInd: 'ALL', impactSort: 'delta',
  cmpSku: null, cmpWhich: 'next',
  polPlats: ['SHO', 'TTK', 'LAZ'], polGroups: POLICY_GROUPS.slice(0, 3), polInd: null, polPrice: 200000, polTab: 'overview', catQ: '', catPlat: 'ALL', catType: '', catLevel: '', catMine: false, polDoc: null,
  simSku: null, simPlat: 'SHO', simPick: null, elastic: -1.3, wi: { price: 0, voucher: 0, ads: 0, fee: 0 },
  adsBudget: 60000000, promoBudget: 30000000, capacity: 400,
  dPeriod: '30d', dFrom: '', dTo: '', dPlat: 'ALL', dShops: [], dInd: 'ALL', dChart: 'revenue', dSkuAll: false,
  reportTab: 'recs', histTab: 'policy', skuQ: '', skuInd: 'ALL', skuPlat: 'ALL', skuShop: 'ALL', skuMode: 'catalog', profitTab: 'impact', upload: null, coEdit: null,
};
let D = {};
let charts = [];

// ---------- Router ----------
const NAV = [
  ['dashboard', 'layout-dashboard', 'Tổng quan'],
  ['business', 'building-2', 'Quản lý doanh nghiệp'],
  ['sku', 'package', 'Quản lý SKU'],
  ['policy', 'library', 'Thư viện chính sách'],
  ['pricing', 'calculator', 'Tính giá'],
  ['feesim', 'flask-round', 'Mô phỏng'],
  ['profit', 'trending-up', 'Phân tích lợi nhuận'],
  ['simulate', 'flask-conical', 'Mô phỏng chiến lược'],
  ['allocate', 'git-fork', 'Phân bổ đa sàn'],
  ['alerts', 'bell', 'Cảnh báo & thông báo'],
  ['report', 'clipboard-check', 'Đề xuất & theo dõi'],
  ['assistant', 'sparkles', 'Trợ lý AI'],
  ['history', 'history', 'Lịch sử hoạt động'],
];
const TITLES = {
  dashboard: ['Tổng quan kinh doanh', 'Baseline doanh thu & lợi nhuận đa sàn tháng gần nhất'],
  business: ['Quản lý doanh nghiệp', 'Thông tin công ty, ngành hàng và gian hàng trên các sàn'],
  sku: ['Quản lý SKU', 'Dữ liệu sản phẩm, chi phí, kho và chất lượng đơn đã chuẩn hóa'],
  policy: ['Thư viện chính sách (Policy Hub)', 'Chính sách hiện tại, thay đổi sắp diễn ra và so sánh phí Shopee · TikTok Shop · Lazada'],
  profit: ['Phân tích lợi nhuận', 'Tác động chính sách tới từng SKU và so sánh lợi nhuận giữa các sàn'],
  simulate: ['Mô phỏng chiến lược', 'AI thử các phương án và chọn chiến lược có lợi nhuận kỳ vọng cao nhất'],
  allocate: ['Phân bổ đa sàn', 'Đề xuất phân bổ tồn kho và ngân sách để tối đa lợi nhuận toàn gian hàng'],
  alerts: ['Cảnh báo & thông báo', 'Thay đổi chính sách và rủi ro lợi nhuận cần xử lý'],
  report: ['Đề xuất & theo dõi', 'Báo cáo AI, quyết định của bạn và hiệu quả thực tế'],
  assistant: ['Trợ lý AI', 'Hỏi về chính sách, chi phí, lợi nhuận và đề xuất của hệ thống'],
  history: ['Lịch sử hoạt động', 'Lịch sử thay đổi chính sách và thao tác trong hệ thống'],
  pricing: ['Công cụ tính giá', 'Phí theo từng sàn cho SKU của gian hàng – chính sách hiện tại và sắp diễn ra'],
  feesim: ['Mô phỏng lợi nhuận mỗi đơn', 'Tính phí sàn, thuế và lợi nhuận trên mỗi đơn – so sánh Shopee · TikTok Shop · Lazada'],
};
const VIEWS = {}, LOAD = {}, AFTER = {};
const isAdmin = () => !!(SES && SES.me && SES.me.role === 'admin');
const ADMIN_NAV = []; // admin.js điền 4 trang quản trị

let routeSeq = 0;
async function route(keepScroll) {
  const seq = ++routeSeq;
  const h = (location.hash || '#/').slice(2).split('/');
  let page = h[0] || 'dashboard';
  const y = window.scrollY;
  let err = null;
  // Điều hướng mới (không phải vẽ lại): đóng modal, khóa lại form thông tin doanh nghiệp
  if (!keepScroll) { ui.modal = null; ui.bizUnlocked = false; ui.bizPwd = null; }
  try {
    if (!TOKEN) page = 'login';
    else {
      if (!SES) await loadSession();
      if (isAdmin()) {
        // System Admin chỉ dùng 4 trang quản trị, không vào trang kinh doanh của doanh nghiệp
        if (!page.startsWith('admin') || !VIEWS[page]) { if (location.hash !== '#/admin') { location.hash = '#/admin'; return; } page = 'admin'; }
      } else {
        if (page.startsWith('admin')) page = 'dashboard';
        if (!SES.co.onboarded && page !== 'onboarding') { location.hash = '#/onboarding/1'; return; }
        if (page === 'login') page = 'dashboard';
        if (page !== 'onboarding' && !VIEWS[page]) page = 'dashboard';
      }
    }
    D = {};
    await (LOAD[page] || (() => {}))(+(h[1] || 1));
    if (TOKEN && page !== 'login' && page !== 'onboarding' && !isAdmin()) SES.unread = (await api('/api/alerts/unread-count')).unread;
  } catch (e) {
    err = e.message;
    if (/tạm khóa/.test(err)) { signOut(); page = 'login'; }   // doanh nghiệp bị Admin khóa
    if (!TOKEN) page = 'login';
  }
  if (seq !== routeSeq) return; // đã có lần điều hướng mới hơn
  charts.forEach(c => c.destroy()); charts = [];
  const app = $('#app');
  if (page === 'login') app.innerHTML = viewLogin();
  else if (!SES) app.innerHTML = `<div class="content" style="margin:40px auto">${errorBox(err)}</div>`; // chưa tải được phiên
  else if (page === 'onboarding') app.innerHTML = err ? errorBox(err) : viewOnboarding(+(h[1] || 1));
  else app.innerHTML = shell(page, err ? errorBox(err) : VIEWS[page]()) + modalView();
  if (window.lucide) lucide.createIcons();
  const af = document.querySelector('.modal [autofocus]'); if (af) af.focus();
  if (!err) (AFTER[page] || (() => {}))();
  else if (page === 'login') toast(err);
  window.scrollTo(0, keepScroll ? y : 0);
}
const rerender = () => route(true);
window.addEventListener('hashchange', () => route());
const go = h => { location.hash = h; };
// Điều hướng và luôn vẽ lại đúng 1 lần (hashchange không bắn nếu hash không đổi)
const nav = h => { if (location.hash === h) route(); else go(h); };
const errorBox = m => `<section class="card"><div class="hint bad">${ic('alert-octagon')}<span>${esc(m)}</span></div>
  <div class="row" style="margin-top:12px"><button class="btn btn-primary btn-sm" onclick="rerender()">${ic('rotate-ccw')} Thử lại</button></div></section>`;
const emptyData = () => `<section class="card empty"><div class="stack" style="align-items:center">${ic('database')}<b>Chưa có dữ liệu sản phẩm</b>
  <p class="small muted">Tải lên file Excel/CSV hoặc dùng dữ liệu mẫu để bắt đầu phân tích.</p><a class="btn btn-primary btn-sm" href="#/sku">Nhập dữ liệu</a></div></section>`;

function shell(page, body) {
  const [t, sub] = TITLES[page];
  const n = SES.unread || 0;
  const name = SES.me.name || SES.me.email;
  const ini = (name || 'U').trim().split(/\s+/).pop()[0].toUpperCase();
  return `<div class="shell">
  <aside class="side" id="side">
    <a class="brand" href="#/${isAdmin() ? "admin" : "dashboard"}"><span class="logo">${ic('bar-chart-3')}</span><span>PLATFORM-<br>SHOCK <small>AI</small></span></a>
    <nav class="nav">
      ${(isAdmin() ? ADMIN_NAV : NAV).filter(([k]) => VIEWS[k]).map(([k, i, l]) => `${k === 'policy' ? '<div class="nav-sep">Chính sách & giá</div>' : ''}${k === 'profit' ? '<div class="nav-sep">Phân tích & tối ưu</div>' : ''}${k === 'assistant' ? '<div class="nav-sep">Hỗ trợ</div>' : ''}
      <a href="#/${k}" class="${k === page ? 'active' : ''}">${ic(i)}${l}${k === 'alerts' && n ? `<span class="cnt">${n}</span>` : ''}</a>`).join('')}
    </nav>
    ${isAdmin() ? `<div class="upgrade"><span class="badge">${ic("shield-check")} System Admin</span><p class="small muted" style="margin-top:8px">Quản trị nền tảng: chính sách, doanh nghiệp, hỗ trợ, nhật ký. Không truy cập dữ liệu kinh doanh của doanh nghiệp.</p></div>` : `<div class="upgrade">${ic('crown')}<b>Nâng cấp gói Pro</b><p class="small muted">Kết nối API sàn, tự động cập nhật chính sách và dữ liệu theo lịch.</p>
      <button class="btn btn-primary btn-sm" style="margin-top:12px" onclick="toast('Gói Pro sẽ mở ở Giai đoạn 2')">Nâng cấp ngay ${ic("arrow-right")}</button></div>`}
    <div class="user"><span class="avatar">${esc(ini)}</span><div style="flex:1;min-width:0"><div class="bold small">${esc(name)}</div><div class="xs muted">${esc(SES.co.name)}</div></div>
      <button class="icon-btn" title="Đăng xuất" aria-label="Đăng xuất" onclick="A.logout()">${ic('log-out')}</button></div>
  </aside>
  <div class="main">
    <header class="topbar">
      <button class="icon-btn menu-btn" aria-label="Mở menu" onclick="A.menu()">${ic('menu')}</button>
      <div class="t-title"><h1>${t}</h1><p>${sub}</p></div>
      ${isAdmin() ? "" : `<a class="icon-btn bell" href="#/alerts" aria-label="Thông báo">${ic('bell')}${n ? `<span class="n">${n}</span>` : ''}</a>`}
      ${isAdmin() ? "" : `<a class="icon-btn" href="#/assistant" aria-label="Trợ lý AI">${ic('message-circle')}</a>`}
      <span class="avatar" title="${esc(name)}">${esc(ini)}</span>
    </header>
    <main class="content">${body}</main>
  </div></div>`;
}

// ---------- Actions ----------
// Bọc thao tác async: báo lỗi bằng toast, vẽ lại trang sau khi xong.
const run = (fn, redraw = true) => async (...a) => {
  try { const msg = await fn(...a); if (redraw) await rerender(); if (typeof msg === 'string') toast(msg); }
  catch (e) { toast(e.message); }
};
const A = {
  menu() { const s = $('#side'); s.classList.toggle('open'); if (s.classList.contains('open')) { const d = document.createElement('div'); d.className = 'scrim'; d.onclick = () => { s.classList.remove('open'); d.remove(); }; document.body.appendChild(d); } },

  // --- Đăng nhập (M1) ---
  authTab(t) { ui.authTab = t; route(); },
  async login(e) {
    e.preventDefault();
    const f = e.target, email = f.email.value.trim(), password = f.password.value;
    if (!/^\S+@\S+\.\S+$/.test(email)) return toast('Email không hợp lệ');
    if (password.length < 6) return toast('Mật khẩu tối thiểu 6 ký tự');
    try {
      if (ui.authTab === 'register') {
        if (!f.biz.value.trim()) return toast('Vui lòng nhập tên doanh nghiệp');
        signIn(await post('/api/auth/register', { email, password, companyName: f.biz.value.trim(), name: f.uname.value.trim() || null }));
      } else signIn(await post('/api/auth/login', { email, password }));
    } catch (err) { toast(err.message); }
  },
  async demo() { try { signIn(await post('/api/auth/demo')); } catch (e) { toast(e.message); } },
  async google() {
    const id = ui.cfg && ui.cfg.googleClientId;
    if (!id) return toast('Đăng nhập Google chưa được cấu hình trên máy chủ (GOOGLE_CLIENT_ID).');
    if (!window.google || !google.accounts) {
      await new Promise((ok, fail) => { const s = document.createElement('script'); s.src = 'https://accounts.google.com/gsi/client'; s.onload = ok; s.onerror = fail; document.head.appendChild(s); })
        .catch(() => toast('Không tải được Google Sign-In'));
    }
    if (!window.google) return;
    google.accounts.id.initialize({
      client_id: id,
      callback: async r => { try { signIn(await post('/api/auth/google', { idToken: r.credential })); } catch (e) { toast(e.message); } },
    });
    google.accounts.id.prompt();
  },
  logout() { if (TOKEN) api('/api/auth/logout', { method: 'POST' }).catch(() => {}); signOut(); nav('#/login'); },

  // --- Doanh nghiệp: thông tin công ty ---
  co(k, v) { ui.coEdit[k] = v; },
  coLive(el) {
    ui.coEdit.code = el.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 6); el.value = ui.coEdit.code;
    document.querySelectorAll('[data-code]').forEach(x => { x.textContent = ui.coEdit.code || 'ABC'; });
  },
  async saveCompanyData(password) {
    const c = ui.coEdit;
    if (!c.name.trim()) throw new Error('Vui lòng nhập tên công ty / đơn vị kinh doanh');
    if (!c.code) throw new Error('Vui lòng nhập mã công ty (tên viết tắt)');
    if (!c.businessType) throw new Error('Vui lòng chọn loại hình kinh doanh');
    if (c.contactEmail.trim() && !/^\S+@\S+\.\S+$/.test(c.contactEmail.trim())) throw new Error('Email liên hệ không hợp lệ');
    SES.co = await put('/api/company', {
      name: c.name.trim(), code: c.code, businessType: c.businessType, taxCode: c.taxCode.trim(),
      representative: c.representative.trim(), phone: c.phone.trim(), contactEmail: c.contactEmail.trim() || null,
      password: password || null,
    });
  },

  // --- Onboarding bước 2: sàn, số shop, loại shop, tên shop, ngành hàng ---
  obPlat(p) {
    if (ui.obPlats.includes(p)) {
      const hasData = ui.obShops.some(s => s.platform === p && s.dataSkus);
      if (hasData && !confirm('Bỏ chọn ' + pname(p) + ' sẽ xóa các shop và dữ liệu đã tải của sàn này khi lưu. Tiếp tục?')) return rerender();
      ui.obPlats = ui.obPlats.filter(x => x !== p); ui.obShops = ui.obShops.filter(s => s.platform !== p);
    } else { ui.obPlats.push(p); ui.obShops.push(newShop(p)); }
    rerender();
  },
  obAddPlat() { const p = PKEYS.find(x => !ui.obPlats.includes(x)); if (p) A.obPlat(p); },
  obCount(p, n) {
    const mine = ui.obShops.filter(s => s.platform === p);
    if (n > mine.length) for (let i = mine.length; i < n; i++) ui.obShops.push(newShop(p));
    else mine.slice(n).forEach(s => { ui.obShops.splice(ui.obShops.indexOf(s), 1); });
    rerender();
  },
  obShop(i, k, v) { ui.obShops[i][k] = v; },
  obInd(i, name, on) {
    const a = ui.obShops[i].industries, k = a.indexOf(name);
    if (on && k < 0) a.push(name); if (!on && k >= 0) a.splice(k, 1);
    const el = $('#ms-' + i); if (el) el.innerHTML = a.length ? esc(a.join(', ')) : '<span class="muted">Chọn ngành hàng</span>';
  },
  obIndNew(i, v) { v = (v || '').trim(); if (!v) return; if (!ui.obShops[i].industries.includes(v)) ui.obShops[i].industries.push(v); rerender(); },
  obDel(i) {
    const p = ui.obShops[i].platform; ui.obShops.splice(i, 1);
    if (!ui.obShops.some(s => s.platform === p)) ui.obPlats = ui.obPlats.filter(x => x !== p);
    rerender();
  },
  async saveShops() {
    if (!ui.obShops.length) throw new Error('Chọn ít nhất một sàn thương mại điện tử');
    const bad = ui.obShops.findIndex(s => !s.industries.length);
    if (bad >= 0) throw new Error(`Shop ${ui.obShops[bad].name || pname(ui.obShops[bad].platform)} chưa chọn ngành hàng`);
    await put('/api/company/shops', { shops: ui.obShops.map(s => ({ id: s.id || null, platform: s.platform, name: s.name.trim() || null, type: s.type, isNew: !!s.isNew, industries: s.industries })) });
    await refreshCompany(); initObShops();
  },
  async next(step) {
    try {
      if (step === 1) await A.saveCompanyData();
      if (step === 2) await A.saveShops();
      if (step === 3 && !SES.co.shops.some(s => s.dataSkus > 0) && !SES.co.dataFile) return toast('Hãy tải lên dữ liệu gian hàng hoặc dùng dữ liệu mẫu');
      go('#/onboarding/' + (step + 1));
    } catch (e) { toast(e.message); }
  },
  finish: run(async () => { SES.co = await put('/api/company/onboarding', { onboarded: true }); go('#/dashboard'); }, false),

  // --- Dữ liệu: file chung và file từng shop ---
  pickFile() { $('#file').click(); },
  onFile: run(async input => {
    const f = input.files[0]; if (!f) return;
    checkDataFile(f);
    const form = new FormData(); form.append('file', f);
    ui.upload = await api('/api/data/upload', { method: 'POST', form });
    await refreshCompany(); await ensureSkus(true);
    return `Đã tải lên và chuẩn hóa ${f.name}: ${ui.upload.skus} SKU`;
  }),
  shopFile: run(async (id, input) => {
    const f = input.files[0]; if (!f) return;
    checkDataFile(f);
    const form = new FormData(); form.append('file', f);
    ui.upload = await api(`/api/company/shops/${id}/file`, { method: 'POST', form });
    await refreshCompany(); await ensureSkus(true);
    return `Đã tải dữ liệu ${ui.upload.shop.code}: ${ui.upload.skus} SKU`;
  }),
  sampleData: run(async () => {
    const r = await post('/api/data/sample');
    ui.upload = { fileName: r.fileName, rowsRead: r.skus * 3, skus: r.skus, sample: true, mapping: [], warnings: [] };
    await refreshCompany(); await ensureSkus(true);
    return 'Đã nạp dữ liệu mẫu (có gắn nhãn mô phỏng)';
  }),
  async template(shopId, format) {
    try {
      const fmtx = format === 'xlsx' ? 'xlsx' : 'csv';
      const b = await api(`/api/data/template?format=${fmtx}${shopId ? '&shopId=' + shopId : ''}`, { blob: true });
      const shop = shopId && SES.co.shops.find(s => s.id === shopId);
      download(b, `mau-du-lieu-${shop ? shop.code : 'platform-shock'}.${fmtx}`);
    } catch (e) { toast(e.message); }
  },

  // --- Modal dùng chung ---
  openModal(kind, title, sub, data) { ui.modal = { kind, title, sub, data: data || {} }; rerender(); },
  closeModal() { ui.modal = null; rerender(); },
  mSet(k, v, redraw) { ui.modal.data[k] = v; if (redraw) rerender(); },
  mInd(_, name, on) {
    const a = ui.modal.data.industries, k = a.indexOf(name);
    if (on && k < 0) a.push(name); if (!on && k >= 0) a.splice(k, 1);
    const el = $('#ms-99'); if (el) el.innerHTML = a.length ? esc(a.join(', ')) : '<span class="muted">Chọn ngành hàng</span>';
  },
  mIndNew(_, v) { v = (v || '').trim(); if (v && !ui.modal.data.industries.includes(v)) { ui.modal.data.industries.push(v); rerender(); } },
  mFile(input) {
    const f = input.files ? input.files[0] : input; if (!f) return;
    try { checkDataFile(f); } catch (e) { return toast(e.message); }
    ui.modal.file = f; ui.modal.data.fileName = f.name; const el = $('#m-file'); if (el) el.textContent = f.name;
  },

  // --- Quản lý doanh nghiệp: khóa / mở khóa bằng mật khẩu ---
  bizUnlock() {
    if (!SES.me.hasPassword) { ui.bizUnlocked = true; ui.bizPwd = null; toast('Tài khoản đăng nhập bằng Google – đã mở khóa chỉnh sửa'); return rerender(); }
    A.openModal('pwd', 'Xác thực để chỉnh sửa', 'Thông tin doanh nghiệp đang được khóa để tránh thay đổi ngoài ý muốn.');
  },
  bizVerify: run(async () => {
    const pwd = $('#re-pwd').value;
    if (!pwd) throw new Error('Vui lòng nhập mật khẩu');
    await post('/api/auth/verify-password', { password: pwd });
    ui.bizUnlocked = true; ui.bizPwd = pwd; ui.modal = null; initCoEdit();
    return 'Đã xác thực – bạn có thể chỉnh sửa thông tin';
  }),
  bizSave: run(async () => {
    await A.saveCompanyData(ui.bizPwd);
    ui.bizUnlocked = false; ui.bizPwd = null;
    return 'Đã lưu thông tin doanh nghiệp';
  }),
  bizCancel() { ui.bizUnlocked = false; ui.bizPwd = null; initCoEdit(); rerender(); },

  // --- Gian hàng: thêm / sửa / xóa, file dữ liệu từng shop ---
  shopModal(id) {
    const s = id && SES.co.shops.find(x => x.id === id);
    A.openModal('shop', s ? 'Sửa gian hàng ' + s.code : 'Thêm gian hàng mới', s ? 'Cập nhật thông tin hoặc tải file dữ liệu mới cho gian hàng.' : 'Điền thông tin để thêm gian hàng vào hệ thống.',
      s ? { id: s.id, platform: s.platform, name: s.name, type: s.type, isNew: s.isNew, industries: s.industryNames.slice() }
        : { platform: 'SHO', name: '', type: 'normal', isNew: true, industries: [] });
  },
  shopSave: run(async () => {
    const m = ui.modal, d = m.data;
    if (!d.name.trim()) throw new Error('Vui lòng nhập tên gian hàng');
    if (!d.industries.length) throw new Error('Vui lòng chọn ít nhất một ngành hàng kinh doanh');
    const body = { platform: d.platform, name: d.name.trim(), type: d.type, isNew: !!d.isNew, industries: d.industries };
    const shop = d.id ? await put('/api/company/shops/' + d.id, body) : await api('/api/company/shops', { method: 'POST', body });
    let msg = (d.id ? 'Đã cập nhật gian hàng ' : 'Đã thêm gian hàng ') + shop.code;
    if (m.file) {
      const form = new FormData(); form.append('file', m.file);
      const r = await api(`/api/company/shops/${shop.id}/file`, { method: 'POST', form });
      msg += ` · đã tải ${r.skus} SKU`;
    }
    ui.modal = null; await refreshCompany(); await ensureSkus(true);
    return msg;
  }),
  shopDelete: run(async id => {
    const s = SES.co.shops.find(x => x.id === id);
    if (!confirm(`Xóa gian hàng ${s.code}? Dữ liệu SKU của shop này cũng bị xóa.`)) return;
    await del('/api/company/shops/' + id); ui.modal = null; await refreshCompany(); await ensureSkus(true);
    return 'Đã xóa gian hàng ' + s.code;
  }),
  shopView: run(async id => {
    const s = SES.co.shops.find(x => x.id === id);
    const d = await api(`/api/company/shops/${id}/data`);
    ui.modal = { kind: 'shopdata', title: 'Dữ liệu gian hàng ' + s.code, sub: d.fileName ? `File: ${d.fileName}` : 'Dữ liệu phân bổ từ file chung / dữ liệu mẫu', data: d };
  }),
  async shopDownload(id) {
    try { const s = SES.co.shops.find(x => x.id === id); download(await api(`/api/company/shops/${id}/file`, { blob: true }), s.dataFile); } catch (e) { toast(e.message); }
  },
  shopFileDel: run(async id => {
    const s = SES.co.shops.find(x => x.id === id);
    if (!confirm(`Xóa file dữ liệu của ${s.code}? SKU chỉ bán ở shop này sẽ bị xóa khỏi danh mục.`)) return;
    await del(`/api/company/shops/${id}/file`); await refreshCompany(); await ensureSkus(true);
    return 'Đã xóa file dữ liệu ' + s.code;
  }),

  // --- Quản lý SKU ---
  skuPlat(v) { ui.skuPlat = v; ui.skuShop = 'ALL'; rerender(); },
  skuQuery(extra) {
    const p = new URLSearchParams({ mode: ui.skuMode, q: ui.skuQ, industry: ui.skuInd });
    if (ui.skuPlat !== 'ALL') p.set('platform', ui.skuPlat);
    if (ui.skuShop !== 'ALL') p.set('shopId', ui.skuShop);
    Object.entries(extra || {}).forEach(([k, v]) => p.set(k, v));
    return p.toString();
  },
  async skuExport(format) {
    try { download(await api('/api/skus/export?' + A.skuQuery({ format }), { blob: true }), `danh-muc-sku${ui.skuMode === 'shop' ? '-theo-gian-hang' : ''}.${format}`); } catch (e) { toast(e.message); }
  },
  skuEdit: run(async code => {
    const s = await api('/api/skus/' + encodeURIComponent(code));
    const row = D.skus.find(x => x.code === code);
    const hasShops = ui.skuMode === 'shop' || !!(row && row.shops && row.shops.length);
    ui.modal = { kind: 'sku', title: 'Cập nhật dữ liệu SKU ' + s.code, sub: 'Thông tin chi phí là của sản phẩm nội bộ, áp dụng cho mọi gian hàng.', data: Object.assign({ hasShops }, s) };
  }),
  skuSave: run(async () => {
    const d = ui.modal.data, f = $('#sku-form');
    const n = k => +f[k].value || 0;
    if (!f.name.value.trim()) throw new Error('Tên sản phẩm không được trống');
    if (!(n('price') > 0)) throw new Error('Giá bán phải lớn hơn 0');
    await put('/api/skus/' + encodeURIComponent(d.code), {
      code: d.code, name: f.name.value.trim(), industry: f.industry.value, price: n('price'), cost: n('cost'), pack: n('pack'), ship: n('ship'),
      ads: n('ads'), voucher: n('voucher'), stock: d.hasShops ? d.stock : n('stock'), inbound: d.inbound, returnRate: n('returnRate') / 100, cancelRate: n('cancelRate') / 100,
      sold: d.hasShops ? null : d.sold,
    });
    ui.modal = null; await ensureSkus(true);
    return 'Đã cập nhật SKU ' + d.code;
  }),
  skuLinks: run(async code => {
    const r = await api(`/api/skus/${encodeURIComponent(code)}/links`);
    ui.modal = { kind: 'links', title: 'Liên kết SKU ' + r.sku, sub: r.name + ' – đối chiếu sản phẩm giữa các gian hàng', data: r };
  }),
  linkSave: run(async () => {
    const d = ui.modal.data, f = $('#link-form');
    if (!f.shop.value) throw new Error('Chọn gian hàng cần liên kết');
    await put(`/api/skus/${encodeURIComponent(d.sku)}/links`, {
      shopId: +f.shop.value, platformSku: f.psku.value.trim(), price: f.lprice.value === '' ? null : +f.lprice.value,
      stock: f.lstock.value === '' ? null : +f.lstock.value, sold: f.lsold.value === '' ? null : +f.lsold.value,
    });
    ui.modal.data = await api(`/api/skus/${encodeURIComponent(d.sku)}/links`); await ensureSkus(true);
    return 'Đã liên kết SKU với gian hàng';
  }),
  linkDel: run(async shopId => {
    const d = ui.modal.data;
    await del(`/api/skus/${encodeURIComponent(d.sku)}/links/${shopId}`);
    ui.modal.data = await api(`/api/skus/${encodeURIComponent(d.sku)}/links`); await ensureSkus(true);
    return 'Đã bỏ liên kết';
  }),

  // --- Dashboard: bộ lọc ---
  dPeriod(v) {
    ui.dPeriod = v;
    if (v === 'custom' && !ui.dFrom) { const t = new Date(); ui.dTo = t.toISOString().slice(0, 10); t.setDate(t.getDate() - 29); ui.dFrom = t.toISOString().slice(0, 10); }
    rerender();
  },
  dPlat(v) { ui.dPlat = v; ui.dShops = ui.dShops.filter(id => v === 'ALL' || (SES.co.shops.find(s => s.id === id) || {}).platform === v); rerender(); },
  dShop(id, on) { ui.dShops = ui.dShops.filter(x => x !== id); if (on) ui.dShops.push(id); },
  dShopsClear() { ui.dShops = []; rerender(); },

  // --- Bộ lọc / trạng thái giao diện ---
  set(k, v) { ui[k] = v; rerender(); },
  setNum(k, v) { ui[k] = +v || 0; rerender(); },
  toggleArr(k, v) { const a = ui[k], i = a.indexOf(v); if (i >= 0) a.splice(i, 1); else a.push(v); rerender(); },
  wi(k, v) { ui.wi[k] = +v; rerender(); },
  resetWi() { ui.wi = { price: 0, voucher: 0, ads: 0, fee: 0 }; rerender(); },
  pick(k) { ui.simPick = k; rerender(); },
  simFor(sku, p) { ui.simSku = sku; if (p) ui.simPlat = p; ui.simPick = null; go('#/simulate'); },

  // --- Chính sách (B6) ---
  uploadPolicy: run(async input => {
    const f = input.files[0]; if (!f) return;
    ui.polDoc = { name: f.name, busy: true }; rerender();
    const form = new FormData(); form.append('file', f);
    try { const r = await api('/api/policies/extract-file', { method: 'POST', form }); ui.polDoc = { name: f.name, res: r.extraction }; }
    catch (e) { ui.polDoc = null; throw e; }
  }),
  extractText: run(async () => {
    const text = ($('#pol-text').value || '').trim();
    if (text.length < 10) throw new Error('Hãy dán nội dung thông báo chính sách (tối thiểu 10 ký tự)');
    ui.polDoc = { name: 'Văn bản dán vào', res: await post('/api/policies/extract', { text }), text };
  }),
  confirmPolicy: run(async e => {
    e.preventDefault();
    const f = e.target, type = f.feeType.value;
    const val = x => x === '' ? null : (type === 'fixed' ? +x : +x / 100);
    if (f.newValue.value === '') throw new Error('Nhập mức phí mới');
    if (!f.effective.value) throw new Error('Chọn ngày hiệu lực');
    const doc = await post('/api/policies', {
      platform: f.platform.value, feeType: type, industry: f.industry.value || null,
      oldValue: val(f.oldValue.value), newValue: val(f.newValue.value), effective: f.effective.value,
      title: f.title.value || null, sourceText: ui.polDoc && ui.polDoc.text || null,
    });
    ui.polDoc = null; ui.polTab = 'lib';
    return `Đã áp dụng ${doc.code}: ${doc.change}. Phân tích tác động đã được cập nhật.`;
  }),
  cancelPolicy() { ui.polDoc = null; rerender(); },

  // --- Mô phỏng & đề xuất (B11, B13) ---
  addRec: run(async () => {
    await post('/api/report/custom', { sku: ui.simSku, platform: ui.simPlat, scenarioKey: ui.simPick, elasticity: ui.elastic, whatIf: ui.wi });
    go('#/report'); return 'Đã thêm vào danh sách đề xuất';
  }, false),
  rec: run(async (id, st) => { await put(`/api/report/recommendations/${encodeURIComponent(id)}/decision`, { status: st }); return 'Đã ghi nhận: ' + (st === 'ok' ? 'Chấp nhận' : 'Từ chối'); }),
  undoRec: run(id => del(`/api/report/recommendations/${encodeURIComponent(id)}/decision`)),
  delCustom: run(id => del('/api/report/custom/' + id)),
  setActual: run(async (week, forecast, v) => {
    await put('/api/report/tracking/' + week, { actual: v === '' ? null : +v, forecast }); return 'Đã cập nhật tuần ' + week;
  }),
  addWeek: run(async () => {
    const v = $('#new-fc').value; if (v === '') throw new Error('Nhập lợi nhuận dự báo cho tuần mới');
    const next = (D.track.points.length ? D.track.points[D.track.points.length - 1].week : 0) + 1;
    await put('/api/report/tracking/' + next, { forecast: +v, actual: null }); return 'Đã thêm tuần ' + next;
  }),

  // --- Cảnh báo (B8) ---
  readAll: run(() => post('/api/alerts/read-all')),
  async openNotif(id, sku, p) {
    try { await post(`/api/alerts/${encodeURIComponent(id)}/read`); } catch (e) { /* không chặn điều hướng */ }
    if (sku) A.simFor(sku, p); else { ui.profitTab = 'impact'; go('#/profit'); }
  },

  // --- Trợ lý ---
  ask: run(async q => {
    q = (q || $('#q').value).trim(); if (!q) return;
    ui.asking = q; rerender();
    try { await post('/api/assistant/ask', { question: q }); } finally { ui.asking = null; }
  }),
  clearChat: run(() => del('/api/assistant/messages')),
};
window.A = A;

// ---------- Login (M1) ----------
LOAD.login = async () => { if (!ui.cfg) ui.cfg = await api('/api/auth/config').catch(() => ({})); };
function viewLogin() {
  const reg = ui.authTab === 'register';
  return `<div class="auth">
  <section class="auth-hero">
    <a class="brand" style="color:#fff;padding:0"><span class="logo" style="background:rgba(255,255,255,.18)">${ic('bar-chart-3')}</span><span>PLATFORM-SHOCK <small style="color:#ddd6fe">AI</small></span></a>
    <div class="stack" style="gap:20px">
      <h1>Biết trước chính sách sàn ảnh hưởng thế nào tới lợi nhuận của bạn</h1>
      <p>Theo dõi và so sánh chính sách đa sàn, phân tích tác động tới từng SKU, mô phỏng chiến lược và nhận đề xuất tối ưu lợi nhuận.</p>
      <div class="plats"><span>Shopee</span><span>TikTok Shop</span><span>Lazada</span></div>
    </div>
    <div class="stack-sm">
      <div class="feat">${ic('scale')}<div><b>So sánh chính sách đa sàn</b><div class="small" style="opacity:.8">Biểu phí, điều kiện, ngày hiệu lực trong một bảng.</div></div></div>
      <div class="feat">${ic('target')}<div><b>Tác động tới từng SKU</b><div class="small" style="opacity:.8">Biên lợi nhuận mới và giá cần điều chỉnh.</div></div></div>
      <div class="feat">${ic('sparkles')}<div><b>AI mô phỏng & đề xuất</b><div class="small" style="opacity:.8">Bạn là người quyết định cuối cùng.</div></div></div>
    </div>
  </section>
  <section class="auth-form"><form class="box" onsubmit="A.login(event)" novalidate>
    <div><h1 style="font-size:28px">${reg ? 'Tạo tài khoản' : 'Chào mừng trở lại'}</h1><p class="muted" style="margin-top:6px">${reg ? 'Bắt đầu phân tích lợi nhuận đa sàn trong vài phút.' : 'Đăng nhập để tiếp tục phân tích gian hàng.'}</p></div>
    <div class="tabs" style="align-self:flex-start"><button type="button" class="${reg ? '' : 'on'}" onclick="A.authTab('login')">Đăng nhập</button><button type="button" class="${reg ? 'on' : ''}" onclick="A.authTab('register')">Đăng ký</button></div>
    <button type="button" class="btn gbtn btn-lg btn-block" onclick="A.google()">
      <svg width="18" height="18" viewBox="0 0 48 48" aria-hidden="true"><path fill="#FFC107" d="M43.6 20.5H42V20H24v8h11.3C33.7 32.7 29.2 36 24 36c-6.6 0-12-5.4-12-12s5.4-12 12-12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 12.9 4 4 12.9 4 24s8.9 20 20 20 20-8.9 20-20c0-1.3-.1-2.4-.4-3.5z"/><path fill="#FF3D00" d="M6.3 14.7l6.6 4.8C14.7 15.1 19 12 24 12c3.1 0 5.8 1.2 7.9 3.1l5.7-5.7C34 6.1 29.3 4 24 4 16.3 4 9.7 8.3 6.3 14.7z"/><path fill="#4CAF50" d="M24 44c5.2 0 9.9-2 13.4-5.2l-6.2-5.2C29.2 35.1 26.7 36 24 36c-5.2 0-9.6-3.3-11.3-7.9l-6.5 5C9.5 39.6 16.2 44 24 44z"/><path fill="#1976D2" d="M43.6 20.5H42V20H24v8h11.3c-.8 2.2-2.2 4.2-4.1 5.6l6.2 5.2C37 39.2 44 34 44 24c0-1.3-.1-2.4-.4-3.5z"/></svg>
      Tiếp tục với Google</button>
    <div class="or">hoặc dùng email</div>
    ${reg ? `<div class="field"><label for="biz">Tên doanh nghiệp</label><input class="input" id="biz" name="biz" placeholder="VD: Công ty TNHH ABC Việt Nam" autocomplete="organization"></div>
    <div class="field"><label for="uname">Họ tên (không bắt buộc)</label><input class="input" id="uname" name="uname" placeholder="VD: Nguyễn Văn A" autocomplete="name"></div>` : ''}
    <div class="field"><label for="email">Email</label><input class="input" id="email" name="email" type="email" placeholder="ban@doanhnghiep.vn" autocomplete="email" required></div>
    <div class="field"><label for="password">Mật khẩu</label><input class="input" id="password" name="password" type="password" placeholder="Tối thiểu 6 ký tự" autocomplete="${reg ? 'new-password' : 'current-password'}" required></div>
    <button class="btn btn-primary btn-lg btn-block" type="submit">${reg ? 'Tạo tài khoản' : 'Đăng nhập'} ${ic('arrow-right')}</button>
    <button type="button" class="btn btn-soft btn-block" onclick="A.demo()">${ic('play')} Xem demo với dữ liệu mẫu</button>
    <p class="xs muted">Tài khoản demo: demo@platformshock.ai / demo123 · Dữ liệu lưu trên máy chủ (PostgreSQL).</p>
  </form></section></div>`;
}

// ---------- Onboarding: Thông tin công ty → Thông tin kinh doanh → Nhập dữ liệu gian hàng → Hoàn tất ----------
const STEPS = ['Thông tin công ty', 'Thông tin kinh doanh', 'Nhập dữ liệu gian hàng', 'Hoàn tất'];
function stepper(cur) {
  return `<div class="stepper">${STEPS.map((s, i) => {
    const n = i + 1, st = n < cur ? 'done' : n === cur ? 'on' : '';
    return `${i ? `<span class="ln ${n <= cur ? 'done' : ''}"></span>` : ''}<span class="s ${st}"><span class="c">${n < cur ? ic('check') : n}</span>${s}</span>`;
  }).join('')}</div>`;
}
const coCode = () => (ui.coEdit && ui.coEdit.code) || SES.co.code || 'ABC';
const OPTS = () => ui.opts || { businessTypes: [], categories: [] };
async function ensureOpts() { if (!ui.opts) ui.opts = await api('/api/company/options'); }
function initCoEdit() {
  const c = SES.co;
  ui.coEdit = { name: c.name || '', code: c.code || '', businessType: c.businessType || '', taxCode: c.taxCode || '', representative: c.representative || '', phone: c.phone || '', contactEmail: c.contactEmail || '' };
}
function download(blob, name) { const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = name; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 1000); }
function checkDataFile(f) {
  if (!/\.(csv|xlsx)$/i.test(f.name)) throw new Error('Chỉ hỗ trợ file .csv hoặc .xlsx');
  if (f.size > 20 * 1024 * 1024) throw new Error('File vượt quá 20MB');
}
const SHOP_TYPE = { normal: 'Shop thường', mall: 'Mall' };
const PLAT_MARK = p => `<span class="pmark ${p}" aria-hidden="true">${{ SHO: 'S', TTK: 'T', LAZ: 'L' }[p]}</span>`;

/** Form thông tin công ty. locked = chỉ xem (trang Quản lý doanh nghiệp trước khi xác thực). */
function companyForm(locked, headRight = '') {
  const c = ui.coEdit, dis = locked ? 'disabled' : '';
  const f = (id, label, key, ph, req, type = 'text') => `<div class="field"><label for="${id}">${label}${req ? ' *' : ''}</label>
    <input class="input" id="${id}" type="${type}" value="${esc(c[key])}" placeholder="${ph}" ${dis} oninput="A.co('${key}',this.value)"></div>`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('building-2')}<div><h2>Thông tin công ty</h2><p class="small muted">Thông tin cơ bản để thiết lập không gian quản lý doanh nghiệp.</p></div></div>${headRight}</div>
    <div class="stack">
      ${f('co-name', 'Tên công ty / đơn vị kinh doanh', 'name', 'Nhập tên công ty hoặc hộ kinh doanh', 1)}
      <div class="grid g2c">
        <div class="field"><label for="co-code">Mã công ty (tên viết tắt) *</label><input class="input" id="co-code" value="${esc(c.code)}" maxlength="6" placeholder="Ví dụ: ADB" ${dis} oninput="A.coLive(this)"></div>
        ${f('co-tax', 'Mã số thuế', 'taxCode', 'Nhập mã số thuế (không bắt buộc)')}
      </div>
      <div class="field"><label for="co-type">Loại hình kinh doanh *</label><select class="input" id="co-type" ${dis} onchange="A.co('businessType',this.value)">
        <option value="">Chọn loại hình</option>${OPTS().businessTypes.map(x => `<option ${x === c.businessType ? 'selected' : ''}>${esc(x)}</option>`).join('')}</select></div>
      <div class="grid g2c">${f('co-rep', 'Người đại diện / phụ trách', 'representative', 'Họ và tên')}${f('co-phone', 'Số điện thoại liên hệ', 'phone', 'Nhập số điện thoại', 0, 'tel')}</div>
      ${f('co-email', 'Email liên hệ', 'contactEmail', 'Email doanh nghiệp', 0, 'email')}
      <p class="xs muted">* Trường bắt buộc. Các trường thông tin liên hệ và mã số thuế có thể để trống.</p>
    </div></section>`;
}

// Bước 2 – trạng thái đang soạn (lưu khi bấm Tiếp tục)
function newShop(p) { return { id: null, seq: null, platform: p, name: '', type: 'normal', isNew: true, industries: [], dataSkus: 0 }; }
function initObShops() {
  ui.obShops = SES.co.shops.map(s => ({ id: s.id, seq: s.seq, platform: s.platform, name: s.name, type: s.type, isNew: s.isNew, industries: s.industryNames.slice(), dataSkus: s.dataSkus }));
  ui.obPlats = PKEYS.filter(p => ui.obShops.some(s => s.platform === p));
}
/** Lựa chọn ngành: ngành đã có của doanh nghiệp + danh mục chuẩn chưa dùng. */
function industryOptions(extra) {
  const own = SES.co.industries, used = new Set(own.map(i => i.category));
  const opts = own.map(i => i.name).concat(OPTS().categories.filter(c => !used.has(c)));
  (extra || []).forEach(x => { if (!opts.includes(x)) opts.push(x); });
  return opts;
}
/** Thanh xổ xuống chọn nhiều ngành hàng (không vẽ lại trang khi tích chọn). */
function multiSelect(idx, chosen, onChange = 'A.obInd', onNew = 'A.obIndNew') {
  return `<details class="ms"><summary><span id="ms-${idx}">${chosen.length ? esc(chosen.join(', ')) : '<span class="muted">Chọn ngành hàng</span>'}</span>${ic('chevron-down')}</summary>
    <div class="ms-pop">${industryOptions(chosen).map(o => `<label><input type="checkbox" ${chosen.includes(o) ? 'checked' : ''} onchange="${onChange}(${idx},${js(o)},this.checked)">${esc(o)}</label>`).join('')}
      <input class="input input-sm" style="margin:6px;width:calc(100% - 12px)" placeholder="Ngành khác… (Enter)" aria-label="Thêm ngành khác" onkeydown="if(event.key==='Enter'){event.preventDefault();${onNew}(${idx},this.value)}"></div></details>`;
}
/** Mã shop xem trước: shop đã lưu giữ STT, shop mới lấy STT tiếp theo của sàn. */
function previewCodes() {
  const map = {};
  PKEYS.forEach(p => {
    let max = Math.max(0, ...ui.obShops.filter(s => s.platform === p && s.seq).map(s => s.seq));
    ui.obShops.forEach((s, i) => { if (s.platform === p) map[i] = `${coCode()}-${p}-${pad(s.seq || ++max)}`; });
  });
  return map;
}
function businessEditor() {
  const plats = ui.obPlats, codes = previewCodes();
  const body = plats.map(p => {
    const list = ui.obShops.map((s, i) => [s, i]).filter(([s]) => s.platform === p);
    return list.map(([s, i], k) => `<tr>
      ${k === 0 ? `<td rowspan="${list.length}"><span class="row" style="gap:8px">${PLAT_MARK(p)}<b>${pname(p)}</b></span></td>
        <td rowspan="${list.length}"><select class="input input-sm" aria-label="Số lượng shop ${pname(p)}" onchange="A.obCount('${p}',+this.value)">${Array.from({ length: 20 }, (_, n) => `<option value="${n + 1}" ${n + 1 === list.length ? 'selected' : ''}>${n + 1} shop</option>`).join('')}</select></td>` : ''}
      <td style="min-width:240px"><div class="row" style="gap:8px"><span class="xs bold nowrap">Shop ${k + 1}</span>
          <select class="input input-sm" aria-label="Loại shop" onchange="A.obShop(${i},'type',this.value)">${Object.entries(SHOP_TYPE).map(([v, l]) => `<option value="${v}" ${s.type === v ? 'selected' : ''}>${l}</option>`).join('')}</select>
          <span class="badge ${s.id ? 'grey' : 'ok'}">${s.id ? 'Đã lưu' : 'Mới'}</span></div>
        <input class="input input-sm" style="width:100%;margin-top:6px" placeholder="Tên shop" value="${esc(s.name)}" aria-label="Tên shop" oninput="A.obShop(${i},'name',this.value)">
        <div class="xs muted" style="margin-top:4px">Mã shop: <b>${esc(codes[i])}</b></div></td>
      <td style="min-width:240px">${multiSelect(i, s.industries)}</td>
      <td><button class="icon-btn" aria-label="Xóa shop" onclick="A.obDel(${i})">${ic('trash-2')}</button></td></tr>`).join('');
  }).join('');
  return `<section class="card"><div class="card-h"><div class="title">${ic('store')}<div><h2>Chọn sàn thương mại điện tử</h2><p class="small muted">Bạn có thể chọn một hoặc nhiều sàn để quản lý.</p></div></div></div>
    <div class="grid g3">${PKEYS.map(p => `<label class="pcard ${p} ${plats.includes(p) ? 'on' : ''}"><span class="row" style="gap:10px">${PLAT_MARK(p)}<b>${pname(p)}</b></span>
      <input type="checkbox" ${plats.includes(p) ? 'checked' : ''} onchange="A.obPlat('${p}')" aria-label="Chọn sàn ${pname(p)}"></label>`).join('')}</div></section>
  <section class="card"><div class="card-h"><div class="title">${ic('list-plus')}<div><h2>Khai báo số lượng shop và ngành hàng kinh doanh</h2><p class="small muted">Chọn số lượng shop trên từng sàn và điền thông tin chi tiết cho từng shop.</p></div></div></div>
    ${plats.length ? `<div class="table-wrap"><table class="t"><tr><th>Sàn</th><th>Số lượng shop</th><th>Thông tin shop</th><th>Ngành hàng kinh doanh</th><th></th></tr>${body}</table></div>` : '<div class="empty">Chọn ít nhất một sàn ở trên để khai báo shop.</div>'}
    ${plats.length < PKEYS.length ? `<button class="addrow" onclick="A.obAddPlat()">${ic('plus')} Thêm sàn khác</button>` : ''}
    <div class="grid g2" style="margin-top:16px">
      <div class="hint">${ic('info')}<div><b>Lưu ý</b><br>• Bạn có thể chọn nhiều sàn và khai báo nhiều shop trên cùng một sàn.<br>• Mỗi shop có thể kinh doanh nhiều ngành hàng.</div></div>
      <div class="card flat" style="background:var(--p-50);border:none"><div class="row" style="margin-bottom:8px">${ic('key-round')}<b>Quy tắc đặt mã shop (tự động)</b></div>
        <div class="code-rule"><span data-code>${esc(coCode())}</span>-<span>SHO</span>-<span>001</span></div>
        <p class="xs muted" style="margin-top:8px">Mã công ty – mã sàn (SHO/TTK/LAZ) – số thứ tự shop trên sàn.</p></div>
    </div></section>`;
}

/** Bảng nhập dữ liệu theo từng shop: Mã shop | Sàn | Tải file | Trạng thái. */
function shopDataTable() {
  const shops = SES.co.shops, u = ui.upload;
  return `<section class="card"><div class="card-h"><div class="title">${ic('file-spreadsheet')}<h2>Nhập dữ liệu gian hàng</h2></div>
      <div class="row wrap"><button class="btn btn-ghost btn-sm" onclick="A.template(null,'xlsx')">${ic('download')} File Excel mẫu</button><button class="btn btn-soft btn-sm" onclick="A.sampleData()">${ic('database')} Dùng dữ liệu mẫu</button></div></div>
    <div class="hint" style="margin-bottom:16px">${ic('info')}<span>Tải file dữ liệu <b>riêng cho từng shop</b> (Excel .xlsx hoặc .csv, tối đa 20MB). File mẫu của mỗi shop đã điền sẵn sàn và mã shop; cột bắt buộc: <code>sku</code>, <code>gia_ban</code>, <code>gia_von</code>. Kết nối API trực tiếp với sàn sẽ có ở Giai đoạn 2.</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Mã shop</th><th>Sàn</th><th>Tên shop</th><th>Tải file</th><th>Trạng thái</th></tr>
    ${shops.map(s => `<tr><td class="bold">${esc(s.code)}</td><td>${plat(s.platform)}</td><td class="small">${esc(s.name)} <span class="badge grey">${SHOP_TYPE[s.type]}</span></td>
      <td><div class="row wrap" style="gap:6px"><label class="btn btn-primary btn-sm">${ic('upload')} ${s.dataFile ? 'Cập nhật file' : 'Tải file'}<input type="file" hidden accept=".csv,.xlsx" aria-label="Tải file ${esc(s.code)}" onchange="A.shopFile(${s.id},this)"></label>
        <button class="btn btn-ghost btn-sm" onclick="A.template(${s.id},'xlsx')">${ic('file-down')} File mẫu</button></div></td>
      <td>${s.dataFile ? `<span class="badge ok">Đã tải lên</span><div class="xs muted">${esc(s.dataFile)} · ${s.dataSkus} SKU</div>`
        : s.dataSkus ? `<span class="badge ok">Có dữ liệu</span><div class="xs muted">${s.dataSkus} SKU (dữ liệu chung)</div>` : '<span class="badge grey">Chưa có dữ liệu</span>'}</td></tr>`).join('')
      || '<tr><td colspan="5" class="empty">Chưa có gian hàng – quay lại bước Thông tin kinh doanh.</td></tr>'}
    </table></div>
    ${u && u.warnings && u.warnings.length ? `<div class="hint warn" style="margin-top:12px">${ic('alert-triangle')}<div class="small">${u.warnings.map(esc).join('<br>')}</div></div>` : ''}
  </section>`;
}

const DATA_GROUPS = [
  ['tag', 'Thông tin sản phẩm', 'SKU, tên sản phẩm, ngành, giá bán'],
  ['wallet', 'Chi phí', 'Giá vốn, vận chuyển, đóng gói'],
  ['megaphone', 'Marketing', 'Quảng cáo, voucher'],
  ['warehouse', 'Kho hàng', 'Tồn kho, số lượng nhập, số lượng bán'],
  ['badge-check', 'Chất lượng đơn', 'Tỷ lệ hoàn, hủy'],
];
function uploadBlock() {
  const u = ui.upload, has = u || SES.co.dataFile;
  return `<div class="grid g2" style="align-items:start">
    <div class="stack">
      <div class="drop" onclick="A.pickFile()" ondragover="event.preventDefault();this.classList.add('over')" ondragleave="this.classList.remove('over')" ondrop="event.preventDefault();this.classList.remove('over');$('#file').files=event.dataTransfer.files;A.onFile($('#file'))" role="button" tabindex="0" onkeydown="if(event.key==='Enter')A.pickFile()">
        ${ic('upload-cloud')}<h3 style="margin-top:12px">Kéo thả hoặc chọn file Excel/CSV</h3><p class="small muted" style="margin-top:4px">Hỗ trợ .xlsx, .csv · tối đa 20MB · nhiều dòng cùng SKU (mỗi sàn một dòng) sẽ được gộp</p>
        <input type="file" id="file" accept=".csv,.xlsx" hidden onchange="A.onFile(this)">
      </div>
      <div class="row wrap"><button class="btn btn-ghost btn-sm" onclick="A.template()">${ic('download')} Tải file mẫu</button><button class="btn btn-soft btn-sm" onclick="A.sampleData()">${ic('database')} Dùng dữ liệu mẫu</button></div>
      ${u ? `<div class="hint ok">${ic('check-circle-2')}<div><b>${esc(u.fileName)}</b> đã được tải lên · ${fmtN(u.rowsRead)} dòng → ${fmtN(u.skus)} SKU. Dữ liệu đã chuẩn hóa về một cấu trúc chung.</div></div>`
        : SES.co.dataFile ? `<div class="hint ok">${ic('check-circle-2')}<div>Dữ liệu hiện tại: <b>${esc(SES.co.dataFile)}</b>${SES.co.dataUpdatedAt ? ` · cập nhật ${new Date(SES.co.dataUpdatedAt).toLocaleString('vi-VN')}` : ''}</div></div>` : ''}
      ${u && u.warnings && u.warnings.length ? `<div class="hint warn">${ic('alert-triangle')}<div class="small">${u.warnings.map(esc).join('<br>')}</div></div>` : ''}
    </div>
    <div class="stack">
      <div class="card flat"><h3 style="margin-bottom:12px">Nhóm dữ liệu cần có</h3><div class="stack-sm">${DATA_GROUPS.map(([i, t, d]) => `<div class="row" style="align-items:flex-start">${has ? `<span class="pos">${ic('check-circle-2')}</span>` : `<span class="muted">${ic(i)}</span>`}<div><div class="bold small">${t}</div><div class="xs muted">${d}</div></div></div>`).join('')}</div></div>
    </div>
  </div>
  ${u && u.mapping && u.mapping.length ? `<div class="card flat" style="margin-top:16px"><div class="card-h"><div class="title">${ic('git-merge')}<h3>Chuẩn hóa dữ liệu giữa các sàn</h3></div><span class="badge ok">${esc(u.mappedColumns)}</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Tên cột trong file</th><th>Trường chuẩn</th></tr>${u.mapping.map(m => `<tr><td>${esc(m.sourceColumn)}</td><td><code>${esc(m.field)}</code></td></tr>`).join('')}</table></div></div>` : ''}`;
}

LOAD.onboarding = async () => { await Promise.all([refreshCompany(), ensureOpts()]); if (!ui.coEdit) initCoEdit(); if (!ui.obShops) initObShops(); };
function viewOnboarding(step) {
  step = Math.min(STEPS.length, Math.max(1, step || 1));
  if (!ui.coEdit) initCoEdit();
  if (!ui.obShops) initObShops();
  let body = '';
  if (step === 1) body = companyForm(false);
  if (step === 2) body = businessEditor();
  if (step === 3) body = shopDataTable();
  if (step === 4) body = `<section class="card" style="text-align:center;padding:48px 24px"><div id="fin" class="stack" style="max-width:520px;margin:0 auto;align-items:center">
      <div class="kpi"><span class="k-ico" style="width:64px;height:64px;border-radius:20px;margin:0 auto">${ic('sparkles')}</span></div>
      <h2 style="font-size:22px">AI đang phân tích tình hình kinh doanh…</h2>
      <p class="muted">Doanh thu, lợi nhuận từng SKU trên từng shop và sàn, hiệu quả quảng cáo – khuyến mãi và tồn kho. Kết quả tạo Baseline để so sánh khi chính sách thay đổi.</p>
      <div class="progress" style="width:100%"><i id="bar"></i></div>
      <div id="fin-steps" class="stack-sm small" style="text-align:left;width:100%"></div>
      <button class="btn btn-primary btn-lg" id="fin-btn" onclick="A.finish()" hidden>Vào Dashboard ${ic('arrow-right')}</button>
    </div></section>`;
  const last = STEPS.length;
  return `<div style="min-height:100vh;display:flex;flex-direction:column">
    <header class="topbar" style="flex-wrap:wrap"><a class="brand" href="#/onboarding/1" style="padding:0"><span class="logo">${ic('bar-chart-3')}</span></a>
      <div class="t-title"><h1>${STEPS[step - 1]}</h1><p>Cấu hình doanh nghiệp, các sàn, gian hàng và ngành hàng để bắt đầu phân tích đa sàn.</p></div>
      <button class="btn btn-ghost btn-sm" onclick="A.logout()">${ic('log-out')} Thoát</button></header>
    <main class="content" style="margin:0 auto">
      ${stepper(step)}
      ${body}
      ${step < last ? `<div class="footer-bar">${step > 1 ? `<a class="btn btn-ghost btn-lg" href="#/onboarding/${step - 1}">${ic('arrow-left')} Quay lại</a>` : '<span></span>'}
        <button class="btn btn-primary btn-lg" onclick="A.next(${step})">Tiếp tục ${ic('arrow-right')}</button></div>` : ''}
    </main></div>`;
}
AFTER.onboarding = () => {
  if (!$('#fin')) return;
  const steps = ['Đọc dữ liệu từng gian hàng & chuẩn hóa giữa các sàn', 'Tính doanh thu, chi phí, lợi nhuận từng SKU', 'Đánh giá hiệu quả quảng cáo & khuyến mãi', 'Phân tích tốc độ tiêu thụ & tồn kho', 'Tạo Baseline để so sánh khi chính sách thay đổi'];
  let i = 0;
  const tick = () => {
    if (!$('#fin-steps')) return;
    $('#fin-steps').innerHTML = steps.map((s, k) => `<div class="row">${k < i ? '<span class="pos">✓</span>' : k === i ? '<span class="muted">…</span>' : '<span class="muted">○</span>'}<span class="${k < i ? '' : 'muted'}">${s}</span></div>`).join('');
    $('#bar').style.width = (i / steps.length * 100) + '%';
    if (i++ < steps.length) setTimeout(tick, 450); else $('#fin-btn').hidden = false;
  };
  tick();
};


// ---------- Dashboard (M4) ----------
function kpi(icon, label, val, sub, tone) {
  return `<div class="card kpi"><div class="k-label"><span class="k-ico" ${tone ? `style="background:var(--${tone}-bg);color:var(--${tone})"` : ''}>${ic(icon)}</span>${label}</div><div class="k-val">${val}</div><div class="k-sub">${sub}</div></div>`;
}
if (window.Chart) { Chart.defaults.font.family = 'Inter'; Chart.defaults.color = '#64748b'; }
// Chart.js ghi giá trị mặc định (VD offset trục x) vào object options → sao chép để các biểu đồ không ảnh hưởng nhau
function mkChart(id, cfg) {
  const el = document.getElementById(id);
  if (el && window.Chart) charts.push(new Chart(el, Object.assign({}, cfg, { options: JSON.parse(JSON.stringify(cfg.options || {})) })));
}
const colors = PKEYS.map(p => PLATFORMS[p].color);
const baseOpts = { responsive: true, maintainAspectRatio: false, plugins: { legend: { position: 'bottom', labels: { usePointStyle: true, boxWidth: 8 } } }, scales: { x: { grid: { display: false } }, y: { grid: { color: '#f1f0f7' }, beginAtZero: true } } };
const groupBadge = g => `<span class="badge ${g === 'Lãi cao' ? 'ok' : g === 'Lãi thấp' ? 'warn' : 'bad'}">${esc(g)}</span>`;

// Dashboard tổng quan: bộ lọc → KPI → biểu đồ → cơ cấu chi phí → tác động chính sách → bảng SKU → chính sách mới nhất
const PERIODS = { '7d': '7 ngày', '30d': '30 ngày', '3m': '3 tháng', '6m': '6 tháng', custom: 'Tùy chỉnh' };
function dashQuery() {
  const p = new URLSearchParams({ period: ui.dPeriod });
  if (ui.dPeriod === 'custom') { p.set('from', ui.dFrom); p.set('to', ui.dTo); }
  if (ui.dPlat !== 'ALL') p.set('platform', ui.dPlat);
  if (ui.dShops.length) p.set('shops', ui.dShops.join(','));
  if (ui.dInd !== 'ALL') p.set('industry', ui.dInd);
  return p.toString();
}
LOAD.dashboard = async () => {
  const shopIds = SES.co.shops.map(s => s.id);
  ui.dShops = ui.dShops.filter(id => shopIds.includes(id));
  const [o, d] = await Promise.all([api('/api/analysis/overview?' + dashQuery()), api('/api/analysis/dashboard')]);
  D.ov = o; D.dash = d;
};
/** Badge thay đổi so với kỳ trước. goodUp = tăng là tốt (doanh thu, LN); false với chi phí. */
function chg(v, goodUp = true, label = 'so với kỳ trước', pp = false) {
  if (v == null || !isFinite(v)) return '<span class="muted">chưa có dữ liệu kỳ trước</span>';
  const good = v === 0 ? null : (v > 0) === goodUp;
  const txt = pp ? (Math.abs(v) * 100).toFixed(1).replace('.', ',') + ' điểm %' : pct(Math.abs(v));
  return `<span class="${good == null ? 'muted' : good ? 'pos' : 'neg'}">${v > 0 ? '▲' : v < 0 ? '▼' : '='} ${txt}</span> <span class="muted">${label}</span>`;
}
function dashFilters() {
  const shops = SES.co.shops.filter(s => ui.dPlat === 'ALL' || s.platform === ui.dPlat);
  const chosen = SES.co.shops.filter(s => ui.dShops.includes(s.id));
  return `<section class="card filters"><div class="grid g5">
    <div class="field"><label for="d-period">${ic('calendar')} Thời gian</label><select class="input" id="d-period" onchange="A.dPeriod(this.value)">${Object.entries(PERIODS).map(([k, v]) => `<option value="${k}" ${ui.dPeriod === k ? 'selected' : ''}>${v}</option>`).join('')}</select>
      ${ui.dPeriod === 'custom' ? `<div class="row" style="gap:6px;margin-top:6px"><input class="input input-sm" type="date" aria-label="Từ ngày" value="${ui.dFrom}" onchange="A.set('dFrom',this.value)"><span class="muted">→</span><input class="input input-sm" type="date" aria-label="Đến ngày" value="${ui.dTo}" onchange="A.set('dTo',this.value)"></div>` : ''}</div>
    <div class="field"><label for="d-plat">${ic('store')} Sàn thương mại điện tử</label><select class="input" id="d-plat" onchange="A.dPlat(this.value)"><option value="ALL">Tất cả sàn</option>${PKEYS.map(p => `<option value="${p}" ${ui.dPlat === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select></div>
    <div class="field"><label>${ic('shopping-bag')} Gian hàng</label><details class="ms" id="d-shops"><summary><span>${chosen.length ? esc(chosen.map(s => s.code).join(', ')) : 'Tất cả shop'}</span>${ic('chevron-down')}</summary>
      <div class="ms-pop">${shops.map(s => `<label><input type="checkbox" ${ui.dShops.includes(s.id) ? 'checked' : ''} onchange="A.dShop(${s.id},this.checked)">${esc(s.code)} · ${esc(s.name)}</label>`).join('') || '<div class="xs muted" style="padding:8px">Không có shop</div>'}
        <div class="row" style="padding:6px;justify-content:space-between"><button class="btn btn-ghost btn-sm" onclick="A.dShopsClear()">Bỏ chọn</button><button class="btn btn-primary btn-sm" onclick="rerender()">Áp dụng</button></div></div></details></div>
    <div class="field"><label for="d-ind">${ic('tags')} Ngành hàng</label><select class="input" id="d-ind" onchange="A.set('dInd',this.value)"><option value="ALL">Tất cả ngành hàng</option>${Object.entries(INDS()).map(([k, v]) => `<option value="${esc(k)}" ${ui.dInd === k ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select></div>
    <div class="small muted" style="align-self:end">${ic('database')} ${esc(D.dash.dataFile || '—')}${D.dash.simulatedData ? ' · <span class="badge">Dữ liệu mô phỏng</span>' : ''}<div class="xs">${esc(D.ov.overview.basis)}</div></div>
  </div></section>`;
}
VIEWS.dashboard = () => {
  const o = D.ov.overview, k = o.kpi;
  if (!D.dash.kpi.totalSkus) return emptyData();
  const cs = o.costStructure, maxShare = cs.items.length ? cs.items[0].share : 0;
  const rows = ui.dSkuAll ? o.skuPerformance : o.skuPerformance.slice(0, 8);
  const shopsOf = r => r.shops.length ? r.shops.map(s => esc(s.name)).join(', ') : '<span class="muted">chưa phân bổ shop</span>';
  return `${dashFilters()}
  <div class="grid g6">
    ${kpi('banknote', 'Tổng doanh thu', fmtM(k.revenue), chg(k.revenueChange))}
    ${kpi('wallet', 'Tổng chi phí', fmtM(k.totalCost), chg(k.totalCostChange, false))}
    ${kpi('piggy-bank', 'Lợi nhuận ròng', fmtM(k.profit), chg(k.profitChange))}
    ${kpi('percent', 'Biên lợi nhuận', pct(k.margin), chg(k.marginChange, true, 'so với kỳ trước', true))}
    ${kpi('receipt', 'Tổng phí sàn', fmtM(k.platformFees), chg(k.platformFeesChange, false, 'khi áp dụng phí mới'), 'warn')}
    ${kpi('trending-down', 'LN sau chính sách mới', fmtM(k.profitAfterPolicy), chg(k.profitAfterPolicyChange, true, 'so với hiện tại'), 'bad')}
  </div>
  <div class="grid g2">
    <section class="card"><div class="card-h"><div class="title">${ic('line-chart')}<h2>Doanh thu & lợi nhuận theo thời gian</h2></div>
      <div class="tabs"><button class="${ui.dChart === 'revenue' ? 'on' : ''}" onclick="A.set('dChart','revenue')">Doanh thu</button><button class="${ui.dChart === 'profit' ? 'on' : ''}" onclick="A.set('dChart','profit')">Lợi nhuận</button></div></div>
      <div class="chart-box">${o.timeline.months.length ? '<canvas id="c-line"></canvas>' : '<div class="empty">Chưa có dữ liệu lịch sử</div>'}</div>
      <p class="xs muted">Theo dõi xu hướng; doanh thu tăng nhưng lợi nhuận giảm là dấu hiệu chi phí (quảng cáo, phí sàn…) tăng nhanh.</p></section>
    <section class="card"><div class="card-h"><div class="title">${ic('bar-chart-3')}<h2>Doanh thu & lợi nhuận theo sàn</h2></div><span class="small muted">triệu đồng · ${PERIODS[ui.dPeriod].toLowerCase()}</span></div>
      <div class="chart-box"><canvas id="c-bar"></canvas></div>
      <p class="xs muted">${o.byPlatform.filter(x => x.revenue > 0).map(x => `${pname(x.platform)}: biên ${pct(x.margin)}`).join(' · ')}</p></section>
  </div>
  <div class="grid g2">
    <section class="card"><div class="card-h"><div class="title">${ic('pie-chart')}<h2>Cơ cấu chi phí kinh doanh</h2></div><span class="small muted">Tổng ${fmtM(cs.total)}</span></div>
      ${cs.largest ? `<div class="hint bad" style="margin-bottom:12px">${ic('alert-triangle')}<span>Khoản chiếm tỷ trọng lớn nhất: <b>${esc(cs.largest)}</b> (${pct(maxShare)} tổng chi phí).</span></div>` : ''}
      <div class="grid" style="grid-template-columns:minmax(160px,220px) 1fr;align-items:center"><div class="chart-box sm"><canvas id="c-cost"></canvas></div>
        <div class="stack-sm small">${cs.items.map((x, i) => `<div class="row between ${i === 0 ? 'cost-top' : ''}"><span class="row" style="gap:8px"><i class="dot" style="background:${COST_COLORS[i % COST_COLORS.length]}"></i>${esc(x.label)}</span><span><b>${pct(x.share)}</b> <span class="muted">${fmtM(x.value)}</span></span></div>`).join('')}</div></div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('shield-alert')}<h2>Tác động từ chính sách mới</h2></div><a class="btn btn-ghost btn-sm" href="#/policy">Xem chi tiết ${ic('arrow-right')}</a></div>
      <div class="stack">${o.policyImpact.map(x => { const d = x.profitAfter - x.profitBefore; return `<div class="impact">
        <div class="row between wrap">${plat(x.platform)}<span class="badge warn">Hiệu lực ${fdate(x.effective)}</span></div>
        <ul class="small" style="margin:6px 0;padding-left:18px">${x.policies.map(p => `<li><b>${esc(p.title)}</b> <span class="muted">(${esc(p.change)})</span></li>`).join('')}</ul>
        <div class="xs muted">Gian hàng bị ảnh hưởng: ${x.affectedShops.length ? x.affectedShops.map(c => `<span class="chip-code">${esc(c)}</span>`).join(' ') : '—'} · <b>${x.affectedSkus}</b> SKU</div>
        <div class="grid g3" style="margin-top:8px">
          <div><div class="xs muted">Phí sàn</div><b>${fmtM(x.feesBefore)}</b> → <b class="neg">${fmtM(x.feesAfter)}</b></div>
          <div><div class="xs muted">Lợi nhuận dự kiến</div><b>${fmtM(x.profitBefore)}</b> → <b>${fmtM(x.profitAfter)}</b></div>
          <div><div class="xs muted">Chênh lệch</div><b class="${d < 0 ? 'neg' : 'pos'}">${d < 0 ? '▼' : '▲'} ${fmtM(Math.abs(d))}</b></div></div></div>`; }).join('') || '<div class="empty">Không có thay đổi chính sách sắp hiệu lực với bộ lọc hiện tại</div>'}</div></section>
  </div>
  <section class="card"><div class="card-h"><div class="title">${ic('alert-triangle')}<div><h2>Top SKU cần chú ý</h2><p class="small muted">Sắp xếp theo mức ưu tiên: Nguy cơ thua lỗ → Giảm mạnh → Cần theo dõi → Lưu ý, sau đó theo mức giảm lợi nhuận.</p></div></div>
      <details class="small"><summary class="muted" style="cursor:pointer">Tiêu chí trạng thái</summary><div class="xs" style="max-width:420px;margin-top:6px">Giảm mạnh: LN dự kiến giảm ≥10% · Cần theo dõi: giảm 5–&lt;10% · Lưu ý: giảm &lt;5% · Nguy cơ thua lỗ: LN dự kiến ≤ 0 (ưu tiên cao nhất) · Cải thiện: LN tăng.<br>Mức thay đổi LN = (LN sau chính sách − LN trước) / LN trước × 100%.</div></details></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn / Shop</th><th class="num">Doanh thu</th><th class="num">Tổng chi phí</th><th class="num">Lợi nhuận</th><th class="num">Biên LN</th><th class="num">Thay đổi LN</th><th>Trạng thái</th></tr>
    ${rows.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)}</div></td><td>${plat(r.platform)}<div class="xs muted">${shopsOf(r)}</div></td>
      <td class="num">${fmtM(r.revenue)}</td><td class="num">${fmtM(r.totalCost)}</td><td class="num ${r.profit < 0 ? 'neg' : ''}">${fmtM(r.profit)}</td><td class="num">${pct(r.margin)}</td>
      <td class="num ${r.change < 0 ? 'neg' : r.change > 0 ? 'pos' : ''}">${r.change > 0 ? '+' : ''}${pct(r.change)}</td>
      <td><span class="badge ${r.tone}">${esc(r.status)}</span>${r.reasons.length ? `<div class="xs muted" style="margin-top:2px">${esc(r.reasons.join(' · '))}</div>` : ''}</td></tr>`).join('') || '<tr><td colspan="8" class="empty">Không có SKU theo bộ lọc</td></tr>'}
    </table></div>
    ${o.skuPerformance.length > 8 ? `<div class="row" style="justify-content:center;margin-top:12px"><button class="btn btn-ghost btn-sm" onclick="A.set('dSkuAll',${!ui.dSkuAll})">${ui.dSkuAll ? 'Thu gọn' : `Xem tất cả (${o.skuPerformance.length})`}</button></div>` : ''}
    <p class="xs muted" style="margin-top:8px">Tổng chi phí = giá vốn + phí sàn + quảng cáo + khuyến mãi + đóng gói/vận chuyển · Lợi nhuận = doanh thu − tổng chi phí · Biên LN = LN / doanh thu.</p></section>
  <div class="grid" style="grid-template-columns:minmax(0,2fr) minmax(280px,1fr);align-items:start" id="dash-bottom">
    <section class="card"><div class="card-h"><div class="title">${ic('megaphone')}<h2>Danh sách chính sách mới nhất</h2></div><a class="btn btn-ghost btn-sm" href="#/policy">Policy Hub ${ic('arrow-right')}</a></div>
      <div class="table-wrap"><table class="t"><tr><th>Chính sách</th><th>Sàn</th><th>Cập nhật</th><th>Hiệu lực</th><th>Trạng thái</th><th>Nguồn</th></tr>
      ${o.latestPolicies.map(p => { const st = POL_ST[p.status] || POL_ST.active; return `<tr><td><div class="small bold">${esc(p.title)}</div><div class="xs muted">${esc(p.change)}</div></td><td>${plat(p.platform)}</td><td class="small nowrap">${fdate(p.updated)}</td><td class="small nowrap">${fdate(p.effective)}</td><td><span class="badge ${st[0]}">${st[1]}</span></td>
        <td>${p.sourceUrl ? `<a class="icon-btn" href="${esc(p.sourceUrl)}" target="_blank" rel="noopener noreferrer" aria-label="Nguồn chính thức ${esc(p.code)}">${ic('external-link')}</a>` : '—'}</td></tr>`; }).join('')}</table></div></section>
    <section class="ai-box"><div class="ai-h">${ic('sparkles')} AI tóm tắt</div><ul class="small">${D.dash.summary.map(s => `<li>${esc(s)}</li>`).join('')}</ul>
      <div class="row wrap" style="margin-top:14px"><a class="btn btn-primary btn-sm" href="#/profit">Xem tác động SKU</a><a class="btn btn-ghost btn-sm" href="#/simulate">Mô phỏng chiến lược</a></div></section>
  </div>`;
};
const COST_COLORS = ['#6d28d9', '#a78bfa', '#f59e0b', '#fb7185', '#10b981', '#38bdf8', '#94a3b8', '#c4b5fd'];
AFTER.dashboard = () => {
  if (!D.ov || !D.dash.kpi.totalSkus) return;
  const o = D.ov.overview, t = o.timeline, rev = ui.dChart === 'revenue';
  mkChart('c-line', { type: 'line', data: { labels: t.months, datasets: [
    { label: 'Doanh thu (tr)', data: t.revenue.map(v => v / 1e6), borderColor: '#6d28d9', backgroundColor: 'rgba(109,40,217,.08)', fill: rev, tension: .35, borderWidth: rev ? 3 : 1.5, pointRadius: 3 },
    { label: 'Lợi nhuận (tr)', data: t.profit.map(v => v / 1e6), borderColor: '#10b981', backgroundColor: 'rgba(16,185,129,.08)', fill: !rev, tension: .35, borderWidth: rev ? 1.5 : 3, pointRadius: 3 },
  ] }, options: baseOpts });
  mkChart('c-bar', { type: 'bar', data: { labels: PKEYS.map(pname), datasets: [
    { label: 'Doanh thu (tr)', data: PKEYS.map(p => o.byPlatform.find(x => x.platform === p).revenue / 1e6), backgroundColor: '#c4b5fd', borderRadius: 8 },
    { label: 'Lợi nhuận (tr)', data: PKEYS.map(p => o.byPlatform.find(x => x.platform === p).profit / 1e6), backgroundColor: '#6d28d9', borderRadius: 8 },
  ] }, options: baseOpts });
  const cs = o.costStructure;
  mkChart('c-cost', { type: 'doughnut', data: { labels: cs.items.map(x => x.label), datasets: [{ data: cs.items.map(x => x.value), backgroundColor: cs.items.map((_, i) => COST_COLORS[i % COST_COLORS.length]), borderWidth: cs.items.map((_, i) => i === 0 ? 4 : 0), borderColor: '#dc2626', offset: cs.items.map((_, i) => i === 0 ? 10 : 0) }] },
    options: { responsive: true, maintainAspectRatio: false, cutout: '62%', plugins: { legend: { display: false } } } });
};

// ---------- Modal ----------
const MODALS = {};
function modalView() {
  const m = ui.modal; if (!m || !MODALS[m.kind]) return '';
  return `<div class="modal-scrim" onclick="if(event.target===this)A.closeModal()"><div class="modal" role="dialog" aria-modal="true" aria-labelledby="m-title">
    <div class="modal-h"><div><h2 id="m-title">${esc(m.title)}</h2>${m.sub ? `<p class="small muted">${esc(m.sub)}</p>` : ''}</div><button class="icon-btn" aria-label="Đóng" onclick="A.closeModal()">${ic('x')}</button></div>
    <div class="modal-b">${MODALS[m.kind](m)}</div></div></div>`;
}
document.addEventListener('keydown', e => { if (e.key === 'Escape' && ui.modal) A.closeModal(); });

MODALS.pwd = () => `<form class="stack" onsubmit="event.preventDefault();A.bizVerify()">
  <p class="small">Vui lòng nhập lại mật khẩu đăng nhập để mở khóa chỉnh sửa thông tin doanh nghiệp.</p>
  <div class="field"><label for="re-pwd">Mật khẩu</label><input class="input" id="re-pwd" type="password" autocomplete="current-password" autofocus></div>
  <div class="row" style="justify-content:flex-end"><button type="button" class="btn btn-ghost" onclick="A.closeModal()">Hủy</button><button class="btn btn-primary">${ic('shield-check')} Xác thực</button></div></form>`;

MODALS.shop = m => {
  const d = m.data, edit = !!d.id;
  const radio = (name, val, cur, label, key) => `<label class="check"><input type="radio" name="${name}" ${cur === val ? 'checked' : ''} onchange="A.mSet('${key}',${js(val)},true)"> ${label}</label>`;
  return `<form class="stack" onsubmit="event.preventDefault();A.shopSave()">
    <div class="field"><label>1. Chọn sàn thương mại điện tử</label><div class="grid g3">${PKEYS.map(p => `<label class="pcard sm ${p} ${d.platform === p ? 'on' : ''}"><span class="row" style="gap:8px">${PLAT_MARK(p)}<b>${pname(p)}</b></span>
      <input type="radio" name="m-plat" ${d.platform === p ? 'checked' : ''} ${edit ? 'disabled' : ''} aria-label="Sàn ${pname(p)}" onchange="A.mSet('platform','${p}',true)"></label>`).join('')}</div></div>
    <div class="field"><label>2. Thông tin gian hàng</label>
      <div class="grid g2c" style="align-items:end"><div class="field"><label for="m-name">Tên gian hàng *</label><input class="input" id="m-name" value="${esc(d.name)}" placeholder="Nhập tên gian hàng" oninput="A.mSet('name',this.value)" autofocus></div>
        <div class="field"><label>Loại gian hàng</label><div class="row wrap" style="min-height:44px">${radio('m-type', 'normal', d.type, 'Shop thường', 'type')}${radio('m-type', 'mall', d.type, 'Mall', 'type')}
          <span class="muted">·</span>${radio('m-new', true, !!d.isNew, 'Shop mới', 'isNew')}${radio('m-new', false, !!d.isNew, 'Shop cũ', 'isNew')}</div></div></div>
      <div class="field" style="margin-top:8px"><label>Ngành hàng kinh doanh * <span class="xs muted">(có thể chọn nhiều)</span></label>${multiSelect(99, d.industries, 'A.mInd', 'A.mIndNew')}</div></div>
    <div class="field"><label>3. Tải file dữ liệu <span class="muted">(tùy chọn)</span></label>
      <label class="drop sm" ondragover="event.preventDefault();this.classList.add('over')" ondragleave="this.classList.remove('over')" ondrop="event.preventDefault();this.classList.remove('over');A.mFile(event.dataTransfer.files[0])">
        ${ic('upload-cloud')}<div>Kéo thả file vào đây hoặc <b>chọn file tải lên</b></div><div class="xs muted">Định dạng hỗ trợ: .xlsx, .csv · tối đa 20MB</div>
        <div id="m-file" class="small bold">${esc(d.fileName || '')}</div><input type="file" hidden accept=".csv,.xlsx" aria-label="File dữ liệu gian hàng" onchange="A.mFile(this)"></label>
      <div class="row wrap"><button type="button" class="btn btn-ghost btn-sm" onclick="A.template(${edit ? d.id : 'null'},'xlsx')">${ic('file-down')} Tải file mẫu</button></div>
      <div class="hint">${ic('info')}<span>Bạn có thể bỏ qua bước tải file và bổ sung sau.</span></div></div>
    <div class="row between wrap">${edit ? `<button type="button" class="btn btn-danger" onclick="A.shopDelete(${d.id})">${ic('trash-2')} Xóa gian hàng</button>` : '<span></span>'}
      <div class="row"><button type="button" class="btn btn-ghost" onclick="A.closeModal()">Hủy</button><button class="btn btn-primary">${edit ? 'Lưu thay đổi' : 'Thêm gian hàng'}</button></div></div>
  </form>`;
};

MODALS.shopdata = m => `<div class="table-wrap" style="max-height:60vh"><table class="t"><tr><th>SKU</th><th>Mã trên sàn</th><th class="num">Giá bán</th><th class="num">Tồn kho</th><th class="num">Đã bán</th></tr>
  ${m.data.rows.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)}</div></td><td class="small">${esc(r.platformSku || '—')}</td><td class="num">${fmt(r.price)}</td><td class="num">${fmtN(r.stock)}</td><td class="num">${fmtN(r.sold)}</td></tr>`).join('') || '<tr><td colspan="5" class="empty">Chưa có dữ liệu</td></tr>'}
  </table></div>`;

// ---------- Business: thông tin doanh nghiệp (khóa mặc định) + danh sách gian hàng ----------
LOAD.business = async () => { await Promise.all([refreshCompany(), ensureOpts()]); if (!ui.bizUnlocked) initCoEdit(); };
VIEWS.business = () => {
  const locked = !ui.bizUnlocked;
  const head = locked
    ? `<div class="row wrap"><span class="badge grey">${ic('lock')} Đang khóa chỉnh sửa</span><button class="btn btn-primary btn-sm" onclick="A.bizUnlock()">${ic('pencil')} Chỉnh sửa thông tin</button></div>`
    : `<span class="badge ok">${ic('lock-open')} Đã xác thực – đang chỉnh sửa</span>`;
  return `${companyForm(locked, head)}
    ${locked ? '' : `<div class="row" style="justify-content:flex-end;margin-top:-8px"><button class="btn btn-ghost" onclick="A.bizCancel()">Hủy</button><button class="btn btn-primary" onclick="A.bizSave()">${ic('save')} Lưu thông tin</button></div>`}
    ${shopListCard()}`;
};
function shopListCard() {
  const shops = SES.co.shops;
  return `<section class="card"><div class="card-h"><div class="title">${ic('store')}<div><h2>Danh sách gian hàng (${shops.length})</h2><p class="small muted">File dữ liệu từng shop có thể tải lên, xem, tải xuống, cập nhật và xóa.</p></div></div>
      <button class="btn btn-primary btn-sm" onclick="A.shopModal()">${ic('plus')} Thêm shop mới</button></div>
    <div class="table-wrap"><table class="t"><tr><th>STT</th><th>Mã shop</th><th>Sàn</th><th>Tên shop · ngành hàng</th><th>File dữ liệu</th><th>Ngày tải lên gần nhất</th><th>Thao tác</th></tr>
    ${shops.map((s, i) => `<tr><td class="muted">${String(i + 1).padStart(2, "0")}</td><td class="bold nowrap">${esc(s.code)}</td><td>${plat(s.platform)}</td>
      <td><div class="small bold">${esc(s.name)} <span class="badge grey">${SHOP_TYPE[s.type]}</span>${s.isNew ? ' <span class="badge">Shop mới</span>' : ''}</div><div class="xs muted">${esc(s.industryNames.join(', '))}</div></td>
      <td class="small">${s.dataFile ? `<span class="row" style="gap:6px">${ic('file-spreadsheet')}<span>${esc(s.dataFile)} <span class="muted">(${s.dataSkus} SKU)</span></span></span>` : s.dataSkus ? `<span class="muted">Dữ liệu chung · ${s.dataSkus} SKU</span>` : '<span class="badge grey">Chưa có file</span>'}</td>
      <td class="small muted nowrap">${s.dataUpdatedAt ? new Date(s.dataUpdatedAt).toLocaleString('vi-VN') : '—'}</td>
      <td class="nowrap">
        <button class="icon-btn" title="Xem dữ liệu" aria-label="Xem dữ liệu ${esc(s.code)}" onclick="A.shopView(${s.id})" ${s.dataSkus ? '' : 'disabled'}>${ic('eye')}</button>
        <button class="icon-btn" title="Tải xuống file gốc" aria-label="Tải xuống file ${esc(s.code)}" onclick="A.shopDownload(${s.id})" ${s.dataFile ? '' : 'disabled'}>${ic('download')}</button>
        <label class="icon-btn" title="${s.dataFile ? 'Cập nhật file' : 'Tải lên file'}">${ic('upload')}<input type="file" hidden accept=".csv,.xlsx" aria-label="Tải file ${esc(s.code)}" onchange="A.shopFile(${s.id},this)"></label>
        <button class="icon-btn" title="Sửa gian hàng" aria-label="Sửa gian hàng ${esc(s.code)}" onclick="A.shopModal(${s.id})">${ic('pencil')}</button>
        <button class="icon-btn" title="Xóa file dữ liệu" aria-label="Xóa file ${esc(s.code)}" onclick="A.shopFileDel(${s.id})" ${s.dataFile || s.dataSkus ? '' : 'disabled'}>${ic('trash-2')}</button>
      </td></tr>`).join('') || '<tr><td colspan="7" class="empty">Chưa có gian hàng nào</td></tr>'}
    </table></div></section>`;
}

// ---------- SKU: danh mục tổng hợp / theo gian hàng, lọc sàn & shop, liên kết, xuất file ----------
LOAD.sku = async () => {
  await refreshCompany();
  if (ui.skuShop !== 'ALL' && !SES.co.shops.some(s => String(s.id) === String(ui.skuShop))) ui.skuShop = 'ALL';
  D.skus = await api('/api/skus?' + A.skuQuery());
};
VIEWS.sku = () => {
  const list = D.skus, byShop = ui.skuMode === 'shop';
  const shops = SES.co.shops.filter(s => ui.skuPlat === 'ALL' || s.platform === ui.skuPlat);
  const shopSel = ui.skuShop !== 'ALL' ? SES.co.shops.find(s => String(s.id) === String(ui.skuShop)) : null;
  const scope = shopSel ? `${shopSel.code} · ${shopSel.name}` : ui.skuPlat === 'ALL' ? 'Tất cả sàn' : pname(ui.skuPlat);
  const act = (code, links) => `<td class="nowrap"><button class="icon-btn" title="Cập nhật dữ liệu" aria-label="Cập nhật ${esc(code)}" onclick="A.skuEdit(${js(code)})">${ic('pencil')}</button>
    <button class="icon-btn" title="Liên kết SKU giữa các gian hàng" aria-label="Liên kết ${esc(code)}" onclick="A.skuLinks(${js(code)})">${ic('link-2')}${links ? ` <span class="xs">${links}</span>` : ''}</button></td>`;
  const catalog = () => `<tr><th>Mã SKU</th><th>Tên sản phẩm</th><th>Ngành</th><th class="num">Giá bán</th><th class="num">Giá vốn</th><th class="num">Tồn kho</th><th class="num">Đã bán (S/T/L)</th><th>Gian hàng đang bán</th><th>Thao tác</th></tr>
    ${list.map(s => `<tr><td class="bold small nowrap">${esc(s.code)}</td><td class="small">${esc(s.name)}</td><td><span class="badge grey">${esc(indName(s.industry))}</span></td>
      <td class="num">${fmt(s.price)}</td><td class="num">${fmt(s.cost)}</td><td class="num">${fmtN(s.stock)}${s.lowStock ? ' <span class="badge warn">Thấp</span>' : ''}</td>
      <td class="num">${PKEYS.map(p => s.sold[p] || 0).join(' / ')}</td>
      <td class="xs">${s.shops.length ? s.shops.map(c => `<span class="chip-code">${esc(c)}</span>`).join(' ') : '<span class="muted">Chưa phân bổ</span>'}</td>${act(s.code, s.shops.length)}</tr>`).join('')
      || '<tr><td colspan="9" class="empty">Không tìm thấy SKU phù hợp</td></tr>'}`;
  const perShop = () => `<tr><th>Mã SKU</th><th>Tên sản phẩm</th><th>Gian hàng</th><th>Mã trên sàn</th><th class="num">Giá bán (shop)</th><th class="num">Giá vốn</th><th class="num">Tồn kho (shop)</th><th class="num">Đã bán</th><th>Thao tác</th></tr>
    ${list.map(r => `<tr><td class="bold small nowrap">${esc(r.code)}</td><td class="small">${esc(r.name)}</td><td><div class="small bold nowrap">${esc(r.shopCode)}</div>${plat(r.platform)}</td>
      <td class="small">${esc(r.platformSku || '—')}</td><td class="num">${fmt(r.price)}</td><td class="num">${fmt(r.cost)}</td><td class="num">${fmtN(r.stock)}</td><td class="num">${fmtN(r.sold)}</td>${act(r.code)}</tr>`).join('')
      || '<tr><td colspan="9" class="empty">Không có SKU nào ở gian hàng theo bộ lọc</td></tr>'}`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('package')}<div><h2>Quản lý SKU</h2><p class="small muted">Quản lý danh mục sản phẩm và dữ liệu SKU trên các gian hàng.</p></div></div>
      <div class="row wrap">
        ${shopSel ? `<label class="btn btn-primary btn-sm">${ic('upload')} Tải file SKU cho ${esc(shopSel.code)}<input type="file" hidden accept=".csv,.xlsx" aria-label="Tải file ${esc(shopSel.code)}" onchange="A.shopFile(${shopSel.id},this)"></label>
          <button class="btn btn-ghost btn-sm" onclick="A.template(${shopSel.id},'xlsx')">${ic('file-down')} File mẫu shop</button>`
        : `<button class="btn btn-primary btn-sm" onclick="A.pickFile()">${ic('upload')} Tải file SKU</button>`}
        <button class="btn btn-ghost btn-sm" onclick="A.skuExport('csv')">${ic('download')} Tải xuống CSV</button>
        <button class="btn btn-ghost btn-sm" onclick="A.skuExport('xlsx')">${ic('file-spreadsheet')} Excel</button></div></div>
    <div class="grid g4">
      <div class="field"><label for="sku-plat">Sàn thương mại điện tử</label><select class="input" id="sku-plat" onchange="A.skuPlat(this.value)"><option value="ALL">Tất cả sàn</option>${PKEYS.map(p => `<option value="${p}" ${ui.skuPlat === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select></div>
      <div class="field"><label for="sku-shop">Gian hàng</label><select class="input" id="sku-shop" onchange="A.set('skuShop',this.value)"><option value="ALL">Tất cả shop</option>${shops.map(s => `<option value="${s.id}" ${String(ui.skuShop) === String(s.id) ? 'selected' : ''}>${esc(s.code)} · ${esc(s.name)}</option>`).join('')}</select></div>
      <div class="field"><label for="sku-ind">Ngành hàng</label><select class="input" id="sku-ind" onchange="A.set('skuInd',this.value)"><option value="ALL">Tất cả ngành</option>${Object.entries(INDS()).map(([k, v]) => `<option value="${esc(k)}" ${ui.skuInd === k ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select></div>
      <div class="field"><label for="sku-q">Tìm kiếm</label><input class="input" id="sku-q" placeholder="Tìm theo mã SKU hoặc tên sản phẩm" value="${esc(ui.skuQ)}" onchange="A.set('skuQ',this.value)"></div>
    </div></section>
  <section class="card"><div class="card-h"><div class="title">${ic('list')}<h2>Danh mục sản phẩm (${list.length})</h2><span class="badge">${esc(scope)}</span></div>
      <div class="tabs"><button class="${byShop ? '' : 'on'}" onclick="A.set('skuMode','catalog')">Danh mục SKU tổng hợp</button><button class="${byShop ? 'on' : ''}" onclick="A.set('skuMode','shop')">SKU theo gian hàng</button></div></div>
    <p class="small muted" style="margin:-6px 0 12px">${byShop ? 'Mỗi dòng là một sản phẩm trên một gian hàng – giá bán, tồn kho và mã sản phẩm trên sàn có thể khác nhau giữa các shop.' : 'Mỗi sản phẩm nội bộ chỉ xuất hiện một lần, kể cả khi được bán trên nhiều sàn / nhiều shop.'}</p>
    <div class="table-wrap"><table class="t">${byShop ? perShop() : catalog()}</table></div></section>
  <section class="card"><div class="card-h"><div class="title">${ic('file-spreadsheet')}<h2>Tải file SKU nhiều sàn</h2></div><span class="small muted">File có cột sàn / mã shop – hệ thống tự phân bổ vào gian hàng</span></div>${uploadBlock()}</section>`;
};

MODALS.sku = m => {
  const s = m.data, num = (k, l, v, step = 1000) => `<div class="field"><label for="f-${k}">${l}</label><input class="input" id="f-${k}" name="${k}" type="number" min="0" step="${step}" value="${v}"></div>`;
  return `<form id="sku-form" class="stack" onsubmit="event.preventDefault();A.skuSave()">
    <div class="grid g2c"><div class="field"><label for="f-name">Tên sản phẩm</label><input class="input" id="f-name" name="name" value="${esc(s.name)}" autofocus></div>
      <div class="field"><label for="f-industry">Ngành hàng</label><select class="input" id="f-industry" name="industry">${Object.entries(INDS()).map(([k, v]) => `<option value="${esc(k)}" ${s.industry === k ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select></div></div>
    <div class="grid g3">${num('price', 'Giá bán', s.price)}${num('cost', 'Giá vốn', s.cost)}${num('pack', 'Đóng gói / đơn', s.pack, 500)}${num('ship', 'Vận chuyển người bán chịu', s.ship, 500)}${num('ads', 'Quảng cáo / đơn', s.ads, 500)}${num('voucher', 'Voucher / đơn', s.voucher, 500)}
      ${s.hasShops ? `<div class="field"><label>Tồn kho</label><div class="input" style="background:#f8f7fc">${fmtN(s.stock)} <span class="xs muted">(tổng các shop)</span></div></div>` : num('stock', 'Tồn kho', s.stock, 1)}
      ${num('returnRate', 'Tỷ lệ hoàn (%)', +(s.returnRate * 100).toFixed(2), 0.1)}${num('cancelRate', 'Tỷ lệ hủy (%)', +(s.cancelRate * 100).toFixed(2), 0.1)}</div>
    <div class="row" style="justify-content:flex-end"><button type="button" class="btn btn-ghost" onclick="A.closeModal()">Hủy</button><button class="btn btn-primary">${ic('save')} Lưu</button></div></form>`;
};

MODALS.links = m => {
  const d = m.data, linked = new Set(d.links.map(l => l.shopId));
  return `<div class="stack"><div class="table-wrap"><table class="t"><tr><th>Gian hàng</th><th>Mã trên sàn</th><th class="num">Giá bán</th><th class="num">Tồn kho</th><th class="num">Đã bán</th><th></th></tr>
    ${d.links.map(l => `<tr><td><div class="small bold">${esc(l.shopCode)}</div><div class="xs muted">${esc(l.shopName)}</div></td><td class="small">${esc(l.platformSku || '—')}</td><td class="num">${fmt(l.price)}</td><td class="num">${fmtN(l.stock)}</td><td class="num">${fmtN(l.sold)}</td>
      <td><button class="icon-btn" aria-label="Bỏ liên kết ${esc(l.shopCode)}" onclick="A.linkDel(${l.shopId})">${ic('unlink')}</button></td></tr>`).join('') || '<tr><td colspan="6" class="empty">SKU chưa được liên kết với gian hàng nào</td></tr>'}</table></div>
    <form id="link-form" class="card flat stack-sm" onsubmit="event.preventDefault();A.linkSave()"><b class="small">Liên kết / cập nhật listing trên gian hàng</b>
      <div class="grid g2c"><div class="field"><label for="l-shop">Gian hàng</label><select class="input" id="l-shop" name="shop"><option value="">Chọn gian hàng</option>${SES.co.shops.map(s => `<option value="${s.id}">${esc(s.code)} · ${esc(s.name)}${linked.has(s.id) ? ' (đã liên kết)' : ''}</option>`).join('')}</select></div>
        <div class="field"><label for="l-psku">Mã sản phẩm trên sàn</label><input class="input" id="l-psku" name="psku" placeholder="VD: 2398712345"></div>
        <div class="field"><label for="l-price">Giá bán tại shop</label><input class="input" id="l-price" name="lprice" type="number" min="0" step="1000" placeholder="Để trống = giữ nguyên"></div>
        <div class="field"><label for="l-stock">Tồn kho tại shop</label><input class="input" id="l-stock" name="lstock" type="number" min="0" step="1"></div>
        <div class="field"><label for="l-sold">Đã bán tại shop</label><input class="input" id="l-sold" name="lsold" type="number" min="0" step="1"></div></div>
      <div class="row" style="justify-content:flex-end"><button class="btn btn-primary btn-sm">${ic('link-2')} Lưu liên kết</button></div></form></div>`;
};

// ---------- Policy (B6, B7 – TN1) ----------
const POL_ST = { upcoming: ['warn', 'Sắp hiệu lực'], active: ['ok', 'Đang hiệu lực'], expired: ['grey', 'Đã thay thế'] };
const loadPolicyOld = async () => {
  if (ui.polTab === 'lib') { D.docs = await api('/api/policies/docs'); return; }
  const inds = Object.keys(INDS());
  if (!ui.polInd || inds.indexOf(ui.polInd) < 0) ui.polInd = inds[0] || '*';
  if (ui.polPlats.length) D.cmp = await api(`/api/policies/compare?platforms=${ui.polPlats.join(',')}&groups=${encodeURIComponent(ui.polGroups.join('|'))}&industry=${encodeURIComponent(ui.polInd)}&price=${ui.polPrice}`);
};
function cellView(c) {
  if (c.text != null) return `<td class="small">${esc(c.text)}</td>`;
  const f = c.unit === '%' ? (v => pct(v)) : fmt;
  return `<td class="nowrap">${f(c.current)}${c.changed ? ` → <b class="${c.next > c.current ? 'neg' : 'pos'}">${f(c.next)}</b> <span class="badge ${c.next > c.current ? 'bad' : 'ok'}">${c.next > c.current ? 'Tăng' : 'Giảm'}</span>` : ' <span class="badge grey">Giữ nguyên</span>'}</td>`;
}
function extractionCard() {
  const d = ui.polDoc;
  if (!d) return '';
  if (d.busy) return `<div class="ai-box" style="margin-bottom:16px"><div class="ai-h">${ic('loader-2', 'spin')} AI đang đọc hiểu: ${esc(d.name)}</div><p class="small muted">Đang phân loại và trích xuất nội dung…</p></div>`;
  const x = d.res.extraction, rq = d.res.confirmRequest, isFixed = rq.feeType === 'fixed';
  const v = n => n == null ? '' : (isFixed ? n : +(n * 100).toFixed(4));
  const conf = x.confidence >= 0.8 ? 'ok' : x.confidence >= 0.5 ? 'warn' : 'bad';
  return `<form class="ai-box" style="margin-bottom:16px" onsubmit="A.confirmPolicy(event)">
    <div class="ai-h">${ic('sparkles')} Kết quả trích xuất: ${esc(d.name)} <span class="badge ${conf}">Độ tin cậy ${pct(x.confidence, 0)}</span></div>
    <div class="hint ${x.missing.length ? 'warn' : ''}" style="margin-bottom:12px">${ic(x.missing.length ? 'alert-triangle' : 'info')}<span>${esc(d.res.warning)}</span></div>
    <div class="grid g3">
      <div class="field"><label>Sàn</label><select class="input" name="platform">${PKEYS.map(p => `<option value="${p}" ${rq.platform === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select></div>
      <div class="field"><label>Loại phí</label><select class="input" name="feeType">${Object.entries(FEE_TYPES).map(([k, l]) => `<option value="${k}" ${rq.feeType === k ? 'selected' : ''}>${l}</option>`).join('')}</select></div>
      <div class="field"><label>Ngành áp dụng</label><select class="input" name="industry"><option value="">Tất cả ngành</option>${Object.entries(INDS()).map(([k, n]) => `<option value="${esc(k)}" ${rq.industry === k ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select></div>
      <div class="field"><label>Mức cũ (${isFixed ? 'đ/đơn' : '%'})</label><input class="input" name="oldValue" type="number" step="any" min="0" value="${v(rq.oldValue)}"></div>
      <div class="field"><label>Mức mới (% hoặc đ/đơn với phí cố định)</label><input class="input" name="newValue" type="number" step="any" min="0" value="${v(rq.newValue)}" required></div>
      <div class="field"><label>Ngày hiệu lực</label><input class="input" name="effective" type="date" value="${esc(rq.effective || '')}" required></div>
    </div>
    <div class="field" style="margin-top:8px"><label>Tiêu đề</label><input class="input" name="title" value="${esc(rq.title || '')}"></div>
    <div class="row wrap" style="margin-top:14px"><button class="btn btn-primary">${ic('check')} Xác nhận & áp dụng vào tính toán</button><button type="button" class="btn btn-ghost" onclick="A.cancelPolicy()">Hủy</button></div>
    <p class="xs muted" style="margin-top:8px">Hãy đối chiếu với văn bản gốc. Sau khi xác nhận, biểu phí "sau thay đổi" của sàn được cập nhật và mọi phân tích tác động tính lại ngay.</p>
  </form>`;
}
const viewPolicyOld = () => {
  const tabs = policyTabs();
  if (ui.polTab === 'lib') {
    return `${tabs}<section class="card"><div class="card-h"><div class="title">${ic('library')}<h2>Thư viện chính sách</h2></div>
      <label class="btn btn-primary btn-sm">${ic('upload')} Tải lên văn bản chính sách<input type="file" hidden accept=".txt,.md,.docx" onchange="A.uploadPolicy(this)"></label></div>
      <div class="hint" style="margin-bottom:16px">${ic('info')}<span>Hệ thống lưu <b>chính sách cũ gần nhất và chính sách mới</b> để phân tích. AI trích xuất: sàn, loại phí, mức phí cũ → mới, ngành hàng, ngày hiệu lực – bạn xác nhận trước khi áp dụng. Hỗ trợ .docx, .txt hoặc dán nội dung.</span></div>
      ${extractionCard()}
      ${ui.polDoc ? '' : `<div class="stack-sm" style="margin-bottom:16px"><textarea class="input" id="pol-text" rows="3" placeholder="Dán nội dung thông báo, VD: Shopee điều chỉnh phí cố định ngành Mỹ phẩm từ 10% lên 13%, áp dụng từ ngày 01/12/2026."></textarea>
        <div><button class="btn btn-soft btn-sm" onclick="A.extractText()">${ic('sparkles')} AI đọc văn bản</button></div></div>`}
      <div class="table-wrap"><table class="t"><tr><th>Mã</th><th>Sàn</th><th>Chính sách</th><th>Nhóm</th><th>Ngành</th><th>Thay đổi</th><th>Hiệu lực</th><th>Trạng thái</th></tr>
      ${D.docs.map(d => `<tr><td class="xs muted">${esc(d.code)}</td><td>${plat(d.platform)}</td><td class="bold small">${esc(d.title)}</td><td class="small">${esc(d.group)}</td><td class="small">${esc(d.industries)}</td><td class="small">${esc(d.change)}</td><td class="small nowrap">${fdate(d.effective)}</td><td><span class="badge ${(POL_ST[d.status] || POL_ST.active)[0]}">${(POL_ST[d.status] || POL_ST.active)[1]}</span></td></tr>`).join('')}</table></div></section>`;
  }
  const c = D.cmp, price = ui.polPrice;
  const maxC = c ? Math.max.apply(null, c.costs.map(x => x.next).concat([1])) : 1;
  return `${tabs}
  <div class="grid" style="grid-template-columns:minmax(240px,300px) 1fr;align-items:start" id="pol-grid">
    <section class="card stack">
      <h3>${ic('sliders-horizontal')} Bộ lọc so sánh</h3>
      <div class="field"><label>Sàn</label><div class="listbox">${PKEYS.map(p => `<label><input type="checkbox" ${ui.polPlats.indexOf(p) >= 0 ? 'checked' : ''} onchange="A.toggleArr('polPlats','${p}')">${plat(p)}</label>`).join('')}</div></div>
      <div class="field"><label>Nhóm chính sách</label><div class="listbox">${POLICY_GROUPS.map(g => `<label><input type="checkbox" ${ui.polGroups.indexOf(g) >= 0 ? 'checked' : ''} onchange="A.toggleArr('polGroups',${js(g)})">${g}</label>`).join('')}</div></div>
      <div class="field"><label for="pind">Ngành hàng</label><select class="input" id="pind" onchange="A.set('polInd',this.value)">${Object.entries(INDS()).map(([k, v]) => `<option value="${esc(k)}" ${ui.polInd === k ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select></div>
      <div class="field"><label for="pprice">Giá bán mẫu để tính tổng phí</label><input class="input" id="pprice" type="number" min="1000" step="1000" value="${price}" onchange="A.setNum('polPrice',this.value)"></div>
    </section>
    <div class="stack">
      ${c ? `<section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Bảng so sánh theo tiêu chí</h2></div><span class="small muted">Hiện tại → Sau thay đổi</span></div>
        <div class="table-wrap"><table class="t"><tr><th>Tiêu chí</th>${ui.polPlats.map(p => `<th>${plat(p)}</th>`).join('')}</tr>
        ${c.rows.map(r => `<tr><td class="bold small">${esc(r.criterion)}</td>${r.cells.map(cellView).join('')}</tr>`).join('')}
        </table></div></section>
      <section class="card"><div class="card-h"><div class="title">${ic('calculator')}<h2>Tổng phí sàn cho đơn ${fmt(price)} – ${esc(indName(ui.polInd))}</h2></div></div>
        <div class="stack-sm">${c.costs.map((x, i) => `<div><div class="row between small"><span>${plat(x.platform)} ${i === 0 ? '<span class="badge ok">Thấp nhất</span>' : ''}</span><span><span class="muted">${fmt(x.current)} →</span> <b>${fmt(x.next)}</b> <span class="muted">(${pct(x.nextPct)})</span></span></div><div class="bar" style="margin-top:6px"><i style="width:${x.next / maxC * 100}%;background:${PLATFORMS[x.platform].color}"></i></div></div>`).join('')}</div></section>
      <section class="ai-box"><div class="ai-h">${ic('sparkles')} AI phân tích</div><ul class="small">${c.insights.map(s => `<li>${esc(s)}</li>`).join('')}<li>Xem <a href="#/profit">lợi nhuận thực tế theo SKU</a>.</li></ul></section>`
      : `<div class="card empty">Chọn ít nhất một sàn để so sánh</div>`}
    </div>
  </div>`;
};
// ---------- Thư viện chính sách (Policy Hub) ----------
const POL_TABS = [['overview', 'Tổng quan so sánh'], ['category', 'Phí theo ngành hàng'], ['changes', 'Thay đổi & ảnh hưởng'], ['compare', 'So sánh chi tiết'], ['lib', 'Văn bản chính sách']];
const policyTabs = () => `<div class="tabs">${POL_TABS.map(([k, l]) => `<button class="${ui.polTab === k ? 'on' : ''}" onclick="A.set('polTab','${k}')">${l}</button>`).join('')}</div>`;
const rate = (a, b) => a == null ? '—' : (a === b || b == null) ? pct(a) : `${pct(a)} – ${pct(b)}`;
LOAD.policy = async () => {
  if (ui.polTab === 'compare' || ui.polTab === 'lib') return loadPolicyOld();
  const jobs = [api('/api/library/overview').then(r => { D.libo = r; })];
  if (ui.polTab === 'category') {
    const p = new URLSearchParams({ q: ui.catQ });
    if (ui.catPlat !== 'ALL') p.set('platform', ui.catPlat);
    if (ui.catType) p.set('shopType', ui.catType);
    if (ui.catLevel) p.set('level', ui.catLevel);
    if (ui.catMine) p.set('mine', 'true');
    jobs.push(api('/api/library/categories?' + p).then(r => { D.cats = r; }));
  }
  await Promise.all(jobs);
};
function feeCell(c) {
  if (c.text != null) return `<td class="small">${esc(c.text || '—')}</td>`;
  const f = c.unit === '%' ? pct : fmt;
  const ref = c.refMin != null ? `<div class="xs muted">Tham khảo danh mục: ${rate(c.refMin, c.refMax)}</div>` : '';
  return `<td class="nowrap">${f(c.current)}${c.changed ? ` → <b class="${c.next > c.current ? 'neg' : 'pos'}">${f(c.next)}</b><div class="xs muted">từ ${fdate(c.effective)}</div>` : ''}${ref}</td>`;
}
VIEWS.policy = () => {
  if (ui.polTab === 'compare' || ui.polTab === 'lib') return viewPolicyOld();
  const o = D.libo, s = o.summary;
  const head = `${policyTabs()}
    <div class="grid g4">
      ${kpi('calendar-clock', 'Chính sách sắp thay đổi', s.upcoming, '<span class="muted">đã công bố, chưa hiệu lực</span>', 'warn')}
      ${kpi('check-circle-2', 'Chính sách đang áp dụng', s.active, '<span class="muted">văn bản hiện hành</span>', 'ok')}
      ${kpi('package-search', 'SKU của bạn bị ảnh hưởng', s.affectedSkus, '<span class="muted">bởi thay đổi sắp tới</span>', 'bad')}
      ${kpi('tags', 'Danh mục bạn kinh doanh', o.myCategories.length, `<span class="muted small">${esc(o.myCategories.join(', '))}</span>`)}
    </div>`;
  if (ui.polTab === 'overview') return head + o.groups.map(g => `<section class="card"><div class="card-h"><div class="title">${ic(g.key === 'general' ? 'receipt' : g.key === 'category' ? 'tags' : 'sparkles')}<h2>${esc(g.label)}</h2></div>
      <span class="badge ${g.mandatory ? 'bad' : 'grey'}">${g.mandatory ? 'Phí bắt buộc' : 'Phí không bắt buộc'}</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Khoản phí</th>${PKEYS.map(p => `<th>${plat(p)}</th>`).join('')}</tr>
    ${g.rows.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.note)}</div></td>${r.cells.map(feeCell).join('')}</tr>`).join('') || '<tr><td colspan="4" class="empty">Chưa có dữ liệu</td></tr>'}
    </table></div></section>`).join('')
    + `<p class="xs muted">Giá trị "→" là mức sau thay đổi đã công bố. Phí riêng ngành hàng lấy theo biểu phí áp dụng cho ngành của bạn, kèm khoảng tham khảo của danh mục cấp 1.</p>`;

  if (ui.polTab === 'changes') return head + `<section class="card"><div class="card-h"><div class="title">${ic('git-pull-request-arrow')}<h2>Chính sách đang và sắp thay đổi</h2></div><span class="small muted">Sắp hiệu lực trước · số SKU bạn đang bán bị ảnh hưởng</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Chính sách</th><th>Sàn</th><th>Nhóm</th><th>Thay đổi</th><th>Hiệu lực</th><th>Trạng thái</th><th class="num">SKU ảnh hưởng</th><th></th></tr>
    ${o.changes.map(x => { const st = POL_ST[x.status] || POL_ST.active; return `<tr><td class="small bold">${esc(x.title)}</td><td>${plat(x.platform)}</td><td class="small">${esc(x.group)}</td><td class="small">${esc(x.change)}</td>
      <td class="small nowrap">${fdate(x.effective)}${x.daysLeft != null ? `<div class="xs ${x.daysLeft <= 5 ? 'neg bold' : 'muted'}">còn ${x.daysLeft} ngày</div>` : ''}</td><td><span class="badge ${st[0]}">${st[1]}</span></td>
      <td class="num">${x.affectedSkus ? `<b class="${x.status === 'upcoming' ? 'neg' : ''}">${x.affectedSkus}</b>` : '<span class="muted">0</span>'}</td>
      <td class="nowrap">${x.affectedSkus && x.status === 'upcoming' ? `<a class="btn btn-soft btn-sm" href="#/profit">Xem tác động</a>` : ''}${x.sourceUrl ? `<a class="icon-btn" href="${esc(x.sourceUrl)}" target="_blank" rel="noopener noreferrer" aria-label="Nguồn">${ic('external-link')}</a>` : ''}</td></tr>`; }).join('')}
    </table></div></section>`;

  // Phí theo ngành hàng: bảng cấp 1 + tra cứu chi tiết tới cấp 3
  const cols = o.columns;
  return head + `<section class="card"><div class="card-h"><div class="title">${ic('table-2')}<div><h2>Phí cố định theo danh mục sản phẩm</h2><p class="small muted">Mức tham khảo theo danh mục cấp 1 – danh mục bạn kinh doanh được tô sáng.</p></div></div></div>
    <div class="table-wrap"><table class="t"><tr><th>Danh mục</th>${cols.map(c => `<th class="${c.platform}">${esc(c.label)}</th>`).join('')}</tr>
    ${o.matrix.map(r => `<tr class="${r.mine ? 'hl' : ''}"><td class="small bold">${esc(r.category)}${r.mine ? ' <span class="badge">Của bạn</span>' : ''}</td>${r.cells.map(c => `<td class="small nowrap">${rate(c.min, c.max)}${c.nextMax != null ? `<div class="xs neg">→ ${rate(c.nextMin, c.nextMax)} từ ${fdate(c.nextEffective)}</div>` : ''}</td>`).join('')}</tr>`).join('')}
    </table></div><p class="xs muted" style="margin-top:8px">${esc(o.note)}</p></section>
  <section class="card"><div class="card-h"><div class="title">${ic('search')}<div><h2>Tra cứu phí chi tiết theo danh mục (tới cấp 3)</h2><p class="small muted">Sàn cập nhật biểu phí tới cấp sản phẩm rất nhỏ – tìm theo mã danh mục hoặc tên.</p></div></div></div>
    <div class="grid g5" style="margin-bottom:12px">
      <div class="field"><label for="cat-q">Mã / tên danh mục</label><input class="input" id="cat-q" placeholder="VD: 11424 hoặc dàn âm thanh" value="${esc(ui.catQ)}" onchange="A.set('catQ',this.value)"></div>
      <div class="field"><label for="cat-plat">Sàn</label><select class="input" id="cat-plat" onchange="A.set('catPlat',this.value)"><option value="ALL">Tất cả sàn</option>${PKEYS.map(p => `<option value="${p}" ${ui.catPlat === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select></div>
      <div class="field"><label for="cat-type">Loại shop</label><select class="input" id="cat-type" onchange="A.set('catType',this.value)"><option value="">Tất cả</option><option value="normal" ${ui.catType === 'normal' ? 'selected' : ''}>Shop thường</option><option value="mall" ${ui.catType === 'mall' ? 'selected' : ''}>Mall</option></select></div>
      <div class="field"><label for="cat-level">Cấp danh mục</label><select class="input" id="cat-level" onchange="A.set('catLevel',this.value)"><option value="">Tất cả</option><option value="1" ${ui.catLevel === '1' ? 'selected' : ''}>Cấp 1</option><option value="3" ${ui.catLevel === '3' ? 'selected' : ''}>Cấp 3</option></select></div>
      <label class="check" style="align-self:end;padding-bottom:10px"><input type="checkbox" ${ui.catMine ? 'checked' : ''} onchange="A.set('catMine',this.checked)"> Chỉ danh mục của tôi</label>
    </div>
    <div class="table-wrap" style="max-height:520px"><table class="t"><tr><th>Mã</th><th>Danh mục</th><th>Sàn</th><th>Loại shop</th><th class="num">Phí</th><th>Hiệu lực</th><th>Trạng thái</th></tr>
    ${D.cats.map(r => `<tr class="${r.mine ? 'hl' : ''}"><td class="small">${esc(r.code)}</td><td><div class="small bold">${esc(r.path)}</div>${r.level > 1 ? `<div class="xs muted">${esc(r.level1)} · cấp ${r.level}${r.note ? ' · ' + esc(r.note) : ''}</div>` : ''}</td>
      <td>${plat(r.platform)}</td><td class="small">${SHOP_TYPE[r.shopType]}</td><td class="num bold">${rate(r.minRate, r.maxRate)}</td><td class="small nowrap">${fdate(r.effective)}</td>
      <td>${r.status === 'upcoming' ? '<span class="badge warn">Sắp hiệu lực</span>' : '<span class="badge ok">Đang áp dụng</span>'}</td></tr>`).join('') || '<tr><td colspan="7" class="empty">Không tìm thấy danh mục phù hợp</td></tr>'}
    </table></div></section>`;
};
AFTER.policy = () => { const g = $('#pol-grid'); if (g && innerWidth < 900) g.style.gridTemplateColumns = '1fr'; };

// ---------- Profit (B9 TN2, B10 TN3) ----------
LOAD.profit = async () => {
  if (ui.profitTab === 'cmp') {
    const skus = await ensureSkus();
    if (!skus.length) return;
    if (!ui.cmpSku || !skus.some(s => s.code === ui.cmpSku)) ui.cmpSku = skus[0].code;
    D.cmp = await api(`/api/analysis/compare/${encodeURIComponent(ui.cmpSku)}?which=${ui.cmpWhich}`);
    return;
  }
  D.impact = await api(`/api/analysis/impact?platform=${ui.impactPlat}&industry=${encodeURIComponent(ui.impactInd)}&sort=${ui.impactSort}`);
};
VIEWS.profit = () => {
  const tabs = `<div class="tabs"><button class="${ui.profitTab === 'impact' ? 'on' : ''}" onclick="A.set('profitTab','impact')">Tác động theo SKU (TN2)</button><button class="${ui.profitTab === 'cmp' ? 'on' : ''}" onclick="A.set('profitTab','cmp')">So sánh lợi nhuận đa sàn (TN3)</button></div>`;
  if (ui.profitTab === 'cmp') return tabs + (D.cmp ? viewCompare() : emptyData());
  const im = D.impact, s = im.summary, rows = im.rows;
  if (!s.totalPairs && ui.impactPlat === 'ALL' && ui.impactInd === 'ALL') return tabs + emptyData();
  return `${tabs}
  <div class="grid g4">
    ${kpi('list-checks', 'Cặp SKU–sàn bị ảnh hưởng', `${s.affectedPairs}/${s.totalPairs}`, '<span class="muted">theo bộ lọc hiện tại</span>', 'warn')}
    ${kpi('trending-down', 'LN giảm dự kiến/tháng', fmtM(-s.monthlyProfitChange), '<span class="muted">giữ nguyên giá & sản lượng</span>', 'bad')}
    ${kpi('calendar-clock', 'Hiệu lực sớm nhất', s.earliestEffective ? fdate(s.earliestEffective).slice(0, 5) : '—', `<span class="muted">${s.earliestPlatform ? pname(s.earliestPlatform) : 'Không có thay đổi'}</span>`)}
    ${kpi('x-circle', 'Chuyển sang lỗ', s.turnToLoss, '<span class="muted">cần xử lý ngay</span>', 'bad')}
  </div>
  <section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Bảng tác động chính sách tới từng SKU</h2></div>
    <div class="row wrap">
      <select class="input input-sm" aria-label="Lọc sàn" onchange="A.set('impactPlat',this.value)"><option value="ALL">Tất cả sàn</option>${PKEYS.map(p => `<option value="${p}" ${ui.impactPlat === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select>
      <select class="input input-sm" aria-label="Lọc ngành" onchange="A.set('impactInd',this.value)"><option value="ALL">Tất cả ngành</option>${Object.entries(INDS()).map(([k, v]) => `<option value="${esc(k)}" ${ui.impactInd === k ? 'selected' : ''}>${esc(v)}</option>`).join('')}</select>
      <select class="input input-sm" aria-label="Sắp xếp" onchange="A.set('impactSort',this.value)"><option value="delta">Sắp xếp: LN giảm nhiều nhất</option><option value="margin" ${ui.impactSort === 'margin' ? 'selected' : ''}>Sắp xếp: biên LN mới thấp nhất</option></select>
    </div></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn</th><th class="num">Giá hiện tại</th><th class="num">Biên LN hiện tại</th><th class="num">Biên LN mới (giá hiện tại)</th><th class="num">LN/đơn thay đổi</th><th class="num">Giá mới để giữ biên LN</th><th>Mức ảnh hưởng</th><th></th></tr>
    ${rows.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)}</div></td><td>${plat(r.platform)}</td><td class="num">${fmt(r.price)}</td><td class="num">${pct(r.current.margin)}</td><td class="num ${r.next.margin < 0 ? 'neg' : ''}">${pct(r.next.margin)}</td><td class="num ${r.delta < 0 ? 'neg' : ''}">${r.delta ? fmt(r.delta) : '0đ'}</td>
      <td class="num">${r.delta ? (r.keepMarginPrice ? `<b>${fmt(r.keepMarginPrice)}</b> <span class="xs muted">(+${pct(r.keepMarginPrice / r.price - 1)})</span>` : '—') : '<span class="muted">Không cần</span>'}</td><td><span class="badge ${r.level}">${esc(r.levelLabel)}</span></td>
      <td>${r.delta < 0 || r.next.profit < 0 ? `<button class="btn btn-soft btn-sm" onclick="A.simFor(${js(r.sku)},'${r.platform}')">Mô phỏng</button>` : ''}</td></tr>`).join('') || '<tr><td colspan="9" class="empty">Không có dòng phù hợp bộ lọc</td></tr>'}
    </table></div>
    <p class="xs muted" style="margin-top:12px">${esc(im.formula)} Tính toán xác định trên máy chủ, không dùng mô hình ngôn ngữ.</p>
  </section>`;
};
function viewCompare() {
  const c = D.cmp, b = {}; c.platforms.forEach(x => { b[x.platform] = x; });
  const line = (label, k, neg) => `<tr><td class="small">${label}</td>${PKEYS.map(p => `<td class="num">${neg ? '−' : ''}${fmt(b[p].breakdown[k])}</td>`).join('')}</tr>`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('git-compare')}<h2>So sánh cùng SKU trên 3 sàn</h2></div>
    <div class="row wrap"><select class="input input-sm" aria-label="Chọn SKU" onchange="A.set('cmpSku',this.value)">${SES.skus.map(x => `<option value="${esc(x.code)}" ${x.code === c.sku ? 'selected' : ''}>${esc(x.code)} · ${esc(x.name)}</option>`).join('')}</select>
    <div class="tabs"><button class="${ui.cmpWhich === 'cur' ? 'on' : ''}" onclick="A.set('cmpWhich','cur')">Chính sách hiện tại</button><button class="${ui.cmpWhich === 'next' ? 'on' : ''}" onclick="A.set('cmpWhich','next')">Sau thay đổi</button></div></div></div>
    <div class="grid g2" style="align-items:start">
      <div class="table-wrap"><table class="t"><tr><th>Chỉ tiêu / đơn</th>${PKEYS.map(p => `<th class="num">${plat(p)}</th>`).join('')}</tr>
        ${line('Doanh thu (giá bán)', 'price')}${line('Giá vốn', 'cost', 1)}${line('Phí nền tảng', 'platform', 1)}${line('Chi phí quảng cáo', 'ads', 1)}${line('Chi phí khuyến mãi', 'voucher', 1)}${line('Chi phí vận hành', 'ops', 1)}
        <tr class="hl"><td class="bold">Lợi nhuận ròng/đơn</td>${PKEYS.map(p => `<td class="num bold ${b[p].breakdown.profit < 0 ? 'neg' : ''}">${fmt(b[p].breakdown.profit)}</td>`).join('')}</tr>
        <tr><td class="small">Biên LN</td>${PKEYS.map(p => `<td class="num">${pct(b[p].margin)}</td>`).join('')}</tr>
        <tr><td class="small">Sản lượng tháng</td>${PKEYS.map(p => `<td class="num">${fmtN(b[p].qty)}</td>`).join('')}</tr>
        <tr class="hl"><td class="bold">LN tháng</td>${PKEYS.map(p => `<td class="num bold">${fmtM(b[p].monthlyProfit)}</td>`).join('')}</tr>
      </table></div>
      <div class="stack"><div class="chart-box"><canvas id="c-cmp"></canvas></div>
        <div class="ai-box"><div class="ai-h">${ic('sparkles')} Nhận định</div><p class="small">${esc(c.insight)} Các con số dựa trên biểu phí và dữ liệu gian hàng hiện có.</p>
        <div class="row wrap" style="margin-top:12px"><button class="btn btn-primary btn-sm" onclick="A.simFor(${js(c.sku)},'${c.best}')">Mô phỏng trên ${pname(c.best)}</button><a class="btn btn-ghost btn-sm" href="#/allocate">Xem phân bổ đa sàn</a></div></div>
      </div>
    </div></section>`;
}
AFTER.profit = () => {
  if (ui.profitTab !== 'cmp' || !D.cmp) return;
  const b = {}; D.cmp.platforms.forEach(x => { b[x.platform] = x.breakdown; });
  const parts = [['Giá vốn', 'cost', '#c4b5fd'], ['Phí nền tảng', 'platform', '#7c3aed'], ['Quảng cáo', 'ads', '#f59e0b'], ['Khuyến mãi', 'voucher', '#fb7185'], ['Vận hành', 'ops', '#94a3b8'], ['Lợi nhuận', 'profit', '#10b981']];
  mkChart('c-cmp', { type: 'bar', data: { labels: PKEYS.map(pname), datasets: parts.map(([l, k, c]) => ({ label: l, data: PKEYS.map(p => Math.round(b[p][k] / 1000)), backgroundColor: c })) }, options: Object.assign({}, baseOpts, { indexAxis: 'y', scales: { x: { stacked: true, grid: { color: '#f1f0f7' }, title: { display: true, text: 'nghìn đồng / đơn' } }, y: { stacked: true, grid: { display: false } } } }) });
};

// ---------- Simulate (B11) ----------
LOAD.simulate = async () => {
  const skus = await ensureSkus();
  if (!skus.length) return;
  if (!ui.simSku || !skus.some(s => s.code === ui.simSku)) ui.simSku = skus[0].code;
  D.sim = await post('/api/analysis/simulate', { sku: ui.simSku, platform: ui.simPlat, elasticity: ui.elastic, whatIf: ui.wi });
};
VIEWS.simulate = () => {
  if (!D.sim) return emptyData();
  const r = D.sim.result, cx = D.sim.context, p = ui.simPlat, sc = r.scenarios;
  const best = sc.find(x => x.key === r.bestKey);
  const pick = ui.simPick ? sc.find(x => x.key === ui.simPick) : null;
  const maxP = Math.max.apply(null, sc.map(x => Math.abs(x.profit)).concat([1]));
  const card = x => `<div class="scn ${ui.simPick === x.key ? 'on' : ''}" onclick="A.pick(${x.key})" role="button" tabindex="0" onkeydown="if(event.key==='Enter')A.pick(${x.key})">
      <div class="row between"><span class="badge ${x.key === 5 ? 'grey' : ''}">${x.key === 5 ? 'What-if' : 'Kịch bản ' + x.key}</span>${x === best ? `<span class="badge ok">${ic('award')} AI đề xuất</span>` : ''}</div>
      <h3>${esc(x.name)}</h3><p class="small muted">${esc(x.description)}</p>
      <div class="grid" style="grid-template-columns:1fr 1fr;gap:8px">
        <div><div class="xs muted">Giá bán</div><b>${fmt(x.price)}</b></div><div><div class="xs muted">Sản lượng dự báo</div><b>${fmtN(x.qty)}</b>${x.capped ? ' <span class="badge warn">giới hạn tồn kho</span>' : ''}</div>
        <div><div class="xs muted">Doanh thu</div><b>${fmtM(x.revenue)}</b></div><div><div class="xs muted">LN/đơn</div><b class="${x.unit < 0 ? 'neg' : ''}">${fmt(x.unit)}</b></div>
      </div>
      <div><div class="xs muted">Lợi nhuận ròng/tháng</div><div class="big ${x.profit < 0 ? 'neg' : ''}">${fmtM(x.profit)}</div><div class="xs ${x.vsBase < 0 ? 'neg' : 'pos'}">${x.vsBase < 0 ? '▼' : '▲'} ${fmtM(Math.abs(x.vsBase))} so với hiện tại</div></div>
      <div class="bar"><i style="width:${Math.max(0, x.profit) / maxP * 100}%;${x === best ? 'background:var(--ok)' : ''}"></i></div>
    </div>`;
  return `<section class="card"><div class="grid g4" style="align-items:end">
    <div class="field"><label for="ssku">Sản phẩm</label><select class="input" id="ssku" onchange="ui.simPick=null;A.set('simSku',this.value)">${SES.skus.map(x => `<option value="${esc(x.code)}" ${x.code === ui.simSku ? 'selected' : ''}>${esc(x.code)} · ${esc(x.name)}</option>`).join('')}</select></div>
    <div class="field"><label for="splat">Sàn</label><select class="input" id="splat" onchange="ui.simPick=null;A.set('simPlat',this.value)">${PKEYS.map(x => `<option value="${x}" ${x === p ? 'selected' : ''}>${pname(x)}</option>`).join('')}</select></div>
    <div class="field"><label for="sel">Độ co giãn giá của cầu</label><input class="input" id="sel" type="number" step="0.1" min="-10" max="0" value="${ui.elastic}" onchange="A.setNum('elastic',this.value)"></div>
    <div class="small"><div class="muted">Hiện tại: ${fmt(cx.price)} · ${fmtN(cx.qty)} đơn/tháng</div><div>LN hiện tại: <b>${fmtM(r.base)}</b>/tháng · tồn kho ${fmtN(cx.stock)}</div></div>
  </div>
  ${cx.hasChange ? `<div class="hint warn" style="margin-top:16px">${ic('alert-triangle')}<span>${pname(p)} thay đổi phí từ <b>${fdate(cx.effective)}</b>: tổng % phí ${pct(cx.feePctCurrent)} → <b>${pct(cx.feePctNext)}</b>${cx.fixedNext !== cx.fixedCurrent ? `, phí cố định ${fmt(cx.fixedCurrent)} → ${fmt(cx.fixedNext)}/đơn` : ''}.</span></div>` : `<div class="hint" style="margin-top:16px">${ic('info')}<span>${pname(p)} chưa có thay đổi chính sách – mô phỏng dùng biểu phí hiện tại.</span></div>`}
  </section>
  <div class="grid g3">${sc.slice(0, 4).map(card).join('')}</div>
  <div class="grid g2" style="align-items:start">
    <section class="card"><div class="card-h"><div class="title">${ic('sliders-horizontal')}<h2>What-if tùy chỉnh</h2></div><button class="btn btn-ghost btn-sm" onclick="A.resetWi()">Đặt lại</button></div>
      <div class="stack">${[['price', 'Thay đổi giá bán', -20, 20, '%'], ['voucher', 'Thay đổi voucher', -100, 100, '%'], ['ads', 'Thay đổi ngân sách quảng cáo', -100, 100, '%'], ['fee', 'Phí sàn tăng thêm (giả định)', 0, 5, ' điểm %']].map(([k, l, mn, mx, u]) => `
        <div class="field"><div class="row between"><label for="wi-${k}">${l}</label><b class="small">${ui.wi[k] > 0 ? '+' : ''}${ui.wi[k]}${u}</b></div><input id="wi-${k}" type="range" min="${mn}" max="${mx}" step="${k === 'fee' ? 0.5 : 5}" value="${ui.wi[k]}" onchange="A.wi('${k}',this.value)"></div>`).join('')}</div>
    </section>
    ${card(sc[4])}
  </div>
  <section class="card"><div class="card-h"><div class="title">${ic('bar-chart-big')}<h2>So sánh lợi nhuận các kịch bản</h2></div></div><div class="chart-box sm"><canvas id="c-sim"></canvas></div></section>
  ${pick ? `<section class="ai-box"><div class="ai-h">${ic('route')} Bạn đã chọn: ${esc(pick.name)} – các bước tiếp theo</div>
    <ul class="small">${pick.nextSteps.map(x => `<li>${esc(x)}</li>`).join('')}</ul>
    <div class="row wrap" style="margin-top:14px"><button class="btn btn-primary" onclick="A.addRec()">${ic('plus')} Thêm vào đề xuất</button><a class="btn btn-ghost" href="#/allocate">Xem phân bổ đa sàn</a></div>
    <p class="xs muted" style="margin-top:10px">AI chỉ hỗ trợ ra quyết định; bạn tự thực hiện thay đổi trên gian hàng.</p></section>`
    : `<div class="hint">${ic('mouse-pointer-click')}<span>Chọn một kịch bản để xem các bước tiếp theo và đưa vào đề xuất.</span></div>`}`;
};
AFTER.simulate = () => {
  if (!D.sim) return;
  const r = D.sim.result;
  mkChart('c-sim', { type: 'bar', data: { labels: r.scenarios.map(x => x.key === 5 ? 'What-if' : 'KB' + x.key + ': ' + x.name), datasets: [{ label: 'Lợi nhuận/tháng (tr)', data: r.scenarios.map(x => +(x.profit / 1e6).toFixed(2)), backgroundColor: r.scenarios.map(x => x.key === r.bestKey ? '#10b981' : x.key === ui.simPick ? '#6d28d9' : '#c4b5fd'), borderRadius: 8 }, { type: 'line', label: 'Hiện tại', data: r.scenarios.map(() => +(r.base / 1e6).toFixed(2)), borderColor: '#94a3b8', borderDash: [6, 4], pointRadius: 0 }] }, options: baseOpts });
};

// ---------- Allocate (B12) ----------
LOAD.allocate = async () => { D.alloc = await api(`/api/analysis/allocate?adsBudget=${ui.adsBudget}&promoBudget=${ui.promoBudget}&capacity=${ui.capacity}`); };
VIEWS.allocate = () => {
  const a = D.alloc;
  if (!a.skus.length) return emptyData();
  return `<section class="card"><div class="card-h"><div class="title">${ic('settings-2')}<h2>Giới hạn & mục tiêu</h2></div><span class="badge">Mục tiêu: tối đa LN toàn gian hàng</span></div>
    <div class="grid g3">
      <div class="field"><label for="ab">Ngân sách quảng cáo/tháng</label><input class="input" id="ab" type="number" min="0" step="1000000" value="${ui.adsBudget}" onchange="A.setNum('adsBudget',this.value)"></div>
      <div class="field"><label for="pb">Ngân sách khuyến mãi/tháng</label><input class="input" id="pb" type="number" min="0" step="1000000" value="${ui.promoBudget}" onchange="A.setNum('promoBudget',this.value)"></div>
      <div class="field"><label for="cap">Năng lực xử lý đơn/ngày</label><input class="input" id="cap" type="number" min="1" step="10" value="${ui.capacity}" onchange="A.setNum('capacity',this.value)"></div>
    </div>
    <div class="hint ${a.overCapacity ? 'bad' : 'ok'}" style="margin-top:16px">${ic(a.overCapacity ? 'alert-octagon' : 'check-circle-2')}<span>${esc(a.capacityNote)}</span></div>
  </section>
  <div class="grid g3">${a.platforms.map(x => `<div class="card stack-sm"><div class="row between">${plat(x.platform)}<span class="badge">${pct(x.weight, 0)} trọng số</span></div>
    <div class="k-val" style="font-size:22px;font-weight:700">${fmtM(x.expectedProfit)}<span class="small muted" style="font-weight:500"> LN dự kiến/tháng</span></div>
    <div class="small row between"><span class="muted">Ngân sách QC</span><b>${fmtM(x.adsBudget)}</b></div>
    <div class="small row between"><span class="muted">Ngân sách KM</span><b>${fmtM(x.promoBudget)}</b></div>
    <div class="small row between"><span class="muted">Tồn kho phân bổ</span><b>${fmtN(x.stock)} sp</b></div></div>`).join('')}</div>
  <section class="card"><div class="card-h"><div class="title">${ic('git-fork')}<h2>Đề xuất phân bổ theo SKU</h2></div><div class="row small">${PKEYS.map(plat).join('')}</div></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn ưu tiên</th><th style="min-width:220px">Phân bổ tồn kho</th><th class="num">Shopee</th><th class="num">TikTok</th><th class="num">Lazada</th><th>Ghi chú</th></tr>
    ${a.skus.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)} · tồn ${fmtN(r.stock)}</div></td><td>${r.top ? plat(r.top) : '<span class="badge bad">Không sàn nào có lãi</span>'}</td>
      <td><div class="stackbar">${PKEYS.map(p => `<i style="width:${r.share[p] * 100}%;background:${PLATFORMS[p].color}" title="${pname(p)} ${pct(r.share[p], 0)}"></i>`).join('')}</div></td>
      ${PKEYS.map(p => `<td class="num">${fmtN(r.stockAllocation[p])}</td>`).join('')}
      <td class="xs">${r.stopPush.map(p => `<span class="badge bad">Dừng đẩy ${p}</span>`).join(' ') || '<span class="muted">—</span>'}</td></tr>`).join('')}
    </table></div>
    <p class="xs muted" style="margin-top:12px">Phương pháp MVP: phân bổ theo trọng số (LN/đơn sau chính sách mới × sản lượng). Giai đoạn 2: bài toán tối ưu có ràng buộc tồn kho, ngân sách và năng lực vận hành.</p></section>`;
};

// ---------- Alerts (B8) ----------
LOAD.alerts = async () => { D.alerts = await api('/api/alerts'); };
VIEWS.alerts = () => {
  const list = D.alerts.items;
  return `<section class="card"><div class="card-h"><div class="title">${ic('bell')}<h2>Thông báo (${list.length})</h2></div><button class="btn btn-ghost btn-sm" onclick="A.readAll()">${ic('check-check')} Đánh dấu đã đọc tất cả</button></div>
  <div class="stack-sm">${list.map(n => { const pol = n.type === 'policy'; return `<div class="notif ${n.read ? '' : 'unread'}">
    <span class="ico" style="background:${pol ? 'var(--warn-bg)' : 'var(--bad-bg)'};color:${pol ? 'var(--warn)' : 'var(--bad)'}">${ic(pol ? 'file-warning' : 'trending-down')}</span>
    <div style="flex:1;min-width:0"><div class="row between wrap"><b class="small">${esc(n.title)}</b><span class="xs muted">${n.effective ? 'Hiệu lực ' + fdate(n.effective) : ''}</span></div><p class="small muted" style="margin-top:2px">${esc(n.body)}</p>
      <div class="row wrap" style="margin-top:10px">${pol ? `<span class="badge warn">Yêu cầu cập nhật</span><button class="btn btn-primary btn-sm" onclick="A.openNotif(${js(n.id)})">Xem tác động SKU</button>` : `<span class="badge bad">Rủi ro lợi nhuận</span><button class="btn btn-primary btn-sm" onclick="A.openNotif(${js(n.id)},${js(n.sku)},'${n.platform}')">Mô phỏng phương án</button>`}${n.read ? '' : '<span class="badge">Mới</span>'}</div></div></div>`; }).join('') || '<div class="empty">Không có thông báo</div>'}</div></section>`;
};

// ---------- Report (B13, B14) ----------
LOAD.report = async () => {
  if (ui.reportTab === 'track') D.track = await api('/api/report/tracking');
  else D.rep = await api('/api/report/recommendations');
};
VIEWS.report = () => {
  const tabs = `<div class="tabs"><button class="${ui.reportTab === 'recs' ? 'on' : ''}" onclick="A.set('reportTab','recs')">Báo cáo & đề xuất</button><button class="${ui.reportTab === 'track' ? 'on' : ''}" onclick="A.set('reportTab','track')">Theo dõi hiệu quả</button></div>`;
  if (ui.reportTab === 'track') {
    const t = D.track, done = t.points.filter(x => x.actual != null).length;
    return `${tabs}<div class="grid g4">
      ${kpi('target', 'Độ chính xác dự báo', pct(t.accuracy), `<span class="muted">1 − MAPE, ${done} tuần</span>`, 'ok')}
      ${kpi('piggy-bank', `LN thực tế (${done} tuần)`, (+t.actualTotal.toFixed(1)).toLocaleString('vi-VN') + ' tr', `<span class="muted">Dự báo ${(+t.forecastTotal.toFixed(1)).toLocaleString('vi-VN')} tr</span>`)}
      ${kpi('check-circle-2', 'Đề xuất đã áp dụng', t.appliedRecommendations, '<span class="muted">đang được theo dõi</span>')}
      ${kpi('calendar', 'Số tuần theo dõi', t.points.length, `<span class="muted">${t.points.length - done} tuần chờ số thực tế</span>`)}
    </div>
    <section class="card"><div class="card-h"><div class="title">${ic('activity')}<h2>Lợi nhuận thực tế vs dự báo</h2></div><span class="small muted">${esc(t.unit)}</span></div><div class="chart-box"><canvas id="c-track"></canvas></div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Nhập kết quả thực tế</h2></div></div><div class="table-wrap"><table class="t"><tr><th>Tuần</th><th class="num">LN dự báo (tr)</th><th class="num">LN thực tế (tr)</th><th class="num">Chênh lệch</th><th>Đánh giá</th></tr>
      ${t.points.map(x => { const d = x.actual == null ? null : x.actual - x.forecast; return `<tr><td class="bold small">${esc(x.label)}</td><td class="num">${x.forecast}</td>
        <td class="num"><input class="input input-sm" style="width:100px;text-align:right" type="number" step="0.1" value="${x.actual == null ? '' : x.actual}" aria-label="LN thực tế ${esc(x.label)}" onchange="A.setActual(${x.week},${x.forecast},this.value)"></td>
        <td class="num ${d == null ? '' : d < 0 ? 'neg' : 'pos'}">${d == null ? '—' : (d > 0 ? '+' : '') + d.toFixed(1) + ' tr'}</td>
        <td>${d == null ? '<span class="badge grey">Chờ số liệu</span>' : Math.abs(d / x.forecast) < 0.05 ? '<span class="badge ok">Đúng dự báo</span>' : d > 0 ? '<span class="badge ok">Vượt dự báo</span>' : '<span class="badge warn">Cần xem lại</span>'}</td></tr>`; }).join('')}
    </table></div>
    <div class="row wrap" style="margin-top:12px"><input class="input input-sm" id="new-fc" type="number" step="0.1" placeholder="LN dự báo tuần mới (tr)" style="width:220px"><button class="btn btn-soft btn-sm" onclick="A.addWeek()">${ic('plus')} Thêm tuần</button></div>
    <p class="xs muted" style="margin-top:12px">Dữ liệu thực tế mới được dùng để đánh giá độ chính xác và cải thiện dự báo các lần sau.</p></section>`;
  }
  const r = D.rep, s = r.summary;
  const recRow = it => { const x = it.recommendation, st = it.decision; return `<div class="notif"><span class="ico" style="background:var(--p-100);color:var(--p)">${ic('lightbulb')}</span>
    <div style="flex:1;min-width:0"><div class="row between wrap"><b class="small">${esc(x.name)} · ${plat(x.platform)}</b><span class="badge ok">+${fmtM(x.gain)}/tháng</span></div>
    <p class="small" style="margin-top:4px"><b>${esc(x.scenario)}:</b> ${esc(x.text)}</p>
    <div class="row wrap" style="margin-top:10px">${st ? `<span class="badge ${st === 'ok' ? 'ok' : 'grey'}">${st === 'ok' ? 'Đã chấp nhận' : 'Đã từ chối'}</span><button class="btn btn-ghost btn-sm" onclick="A.undoRec(${js(x.id)})">Hoàn tác</button>`
    : `<button class="btn btn-ok btn-sm" onclick="A.rec(${js(x.id)},'ok')">${ic('check')} Chấp nhận</button><button class="btn btn-danger btn-sm" onclick="A.rec(${js(x.id)},'no')">${ic('x')} Từ chối</button><button class="btn btn-ghost btn-sm" onclick="A.simFor(${js(x.sku)},'${x.platform}')">${ic('pencil')} Điều chỉnh</button>`}</div></div></div>`; };
  return `${tabs}
  <div class="grid g4">
    ${kpi('file-warning', 'Chính sách thay đổi', s.upcomingPolicies, '<span class="muted">sắp hiệu lực</span>', 'warn')}
    ${kpi('trending-down', 'LN giảm nếu không làm gì', fmtM(s.profitDropIfNoAction), '<span class="muted">mỗi tháng</span>', 'bad')}
    ${kpi('trending-up', 'LN phục hồi nhờ đề xuất', fmtM(s.recoveredByRecommendations), `<span class="muted">top ${r.items.length} SKU ảnh hưởng nhất</span>`, 'ok')}
    ${kpi('clipboard-check', 'Đã xử lý', `${r.handled}/${r.items.length}`, '<span class="muted">đề xuất AI</span>')}
  </div>
  <section class="ai-box"><div class="ai-h">${ic('sparkles')} Tóm tắt báo cáo</div><ul class="small">${s.lines.map(l => `<li>${esc(l)}</li>`).join('')}<li>Xem thêm <a href="#/allocate">phân bổ đa sàn</a>.</li></ul></section>
  <section class="card"><div class="card-h"><div class="title">${ic('list-todo')}<h2>Đề xuất của AI</h2></div><span class="small muted">Bạn là người quyết định cuối cùng</span></div><div class="stack-sm">${r.items.map(recRow).join('') || '<div class="empty">Không có SKU bị ảnh hưởng – chưa cần đề xuất.</div>'}</div></section>
  ${r.custom.length ? `<section class="card"><div class="card-h"><div class="title">${ic('user-check')}<h2>Đề xuất bạn đã chọn từ mô phỏng</h2></div></div><div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn</th><th>Kịch bản</th><th class="num">Giá</th><th class="num">LN/tháng</th><th class="num">So với hiện tại</th><th></th></tr>
    ${r.custom.map(x => `<tr><td class="bold small">${esc(x.skuCode)}</td><td>${plat(x.platform)}</td><td class="small">${esc(x.scenario)}</td><td class="num">${fmt(x.price)}</td><td class="num">${fmtM(x.profit)}</td><td class="num ${x.vsBase < 0 ? 'neg' : 'pos'}">${fmtM(x.vsBase)}</td><td><button class="icon-btn" aria-label="Xóa" onclick="A.delCustom(${x.id})">${ic('trash-2')}</button></td></tr>`).join('')}</table></div></section>` : ''}`;
};
AFTER.report = () => {
  if (ui.reportTab !== 'track') return;
  const t = D.track;
  mkChart('c-track', { type: 'line', data: { labels: t.points.map(x => x.label), datasets: [{ label: 'Dự báo', data: t.points.map(x => x.forecast), borderColor: '#c4b5fd', borderDash: [6, 4], tension: .3 }, { label: 'Thực tế', data: t.points.map(x => x.actual), borderColor: '#6d28d9', backgroundColor: 'rgba(109,40,217,.08)', fill: true, tension: .3 }] }, options: Object.assign({}, baseOpts, { scales: { x: { grid: { display: false } }, y: { grid: { color: '#f1f0f7' } } } }) });
};

// ---------- Assistant ----------
LOAD.assistant = async () => { D.chat = await api('/api/assistant/messages'); };
VIEWS.assistant = () => {
  const c = D.chat;
  const msgs = [{ fromUser: false, text: `Xin chào ${(SES.me.name || '').split(' ').pop()}! Mình là trợ lý AI của Platform-Shock. Hỏi mình về chính sách, chi phí, lợi nhuận hoặc đề xuất nhé.` }].concat(c.messages);
  if (ui.asking) msgs.push({ fromUser: true, text: ui.asking }, { fromUser: false, text: '…' });
  return `<section class="card chat"><div class="msgs" id="msgs">${msgs.map(m => `<div class="msg ${m.fromUser ? 'me' : 'ai'}">${esc(m.text)}</div>`).join('')}</div>
    <div class="chips" style="margin-top:12px">${c.suggestions.map(x => `<button onclick="A.ask(${js(x)})">${esc(x)}</button>`).join('')}</div>
    <form class="composer" onsubmit="event.preventDefault();A.ask()"><input class="input" id="q" placeholder="Nhập câu hỏi…" autocomplete="off" aria-label="Câu hỏi" maxlength="1000"><button class="btn btn-primary" aria-label="Gửi">${ic('send')}</button>${c.messages.length ? `<button type="button" class="btn btn-ghost" onclick="A.clearChat()" aria-label="Xóa hội thoại">${ic('rotate-ccw')}</button>` : ''}</form></section>`;
};
AFTER.assistant = () => { const m = $('#msgs'); if (m) m.scrollTop = m.scrollHeight; const q = $('#q'); if (q) q.focus(); };

// ---------- History ----------
LOAD.history = async () => { D.hist = await api(ui.histTab === 'act' ? '/api/activity' : '/api/policies/history'); };
VIEWS.history = () => {
  const tabs = `<div class="tabs"><button class="${ui.histTab === 'policy' ? 'on' : ''}" onclick="A.set('histTab','policy')">Lịch sử chính sách</button><button class="${ui.histTab === 'act' ? 'on' : ''}" onclick="A.set('histTab','act')">Hoạt động tài khoản</button></div>`;
  if (ui.histTab === 'act') return `${tabs}<section class="card">${D.hist.length ? `<div class="timeline">${D.hist.map(a => `<div class="tl"><span class="dot">${ic('circle-dot')}</span><div><div class="small bold">${esc(a.text)}</div><div class="xs muted">${new Date(a.createdAt).toLocaleString('vi-VN')}</div></div></div>`).join('')}</div>` : '<div class="empty">Chưa có hoạt động</div>'}</section>`;
  return `${tabs}<section class="card"><div class="timeline">${D.hist.map(d => { const st = POL_ST[d.status] || POL_ST.active, col = PLATFORMS[d.platform] ? PLATFORMS[d.platform].color : '#6d28d9'; return `<div class="tl"><span class="dot" style="background:${col}1a;color:${col}">${ic('file-text')}</span>
    <div style="flex:1"><div class="row wrap"><b class="small">${esc(d.title)}</b>${plat(d.platform)}<span class="badge ${st[0]}">${st[1]}</span></div>
    <div class="small muted">${esc(d.group)} · ${esc(d.change)} · hiệu lực ${fdate(d.effective)}</div></div></div>`; }).join('')}</div></section>`;
};

