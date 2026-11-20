/* PLATFORM-SHOCK AI – frontend (vanilla JS, hash router). Dữ liệu mô phỏng trong data.js. */
'use strict';

// ---------- Helpers ----------
const $ = (s, r = document) => r.querySelector(s);
const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmt = n => (n == null || !isFinite(n)) ? '—' : Math.round(n).toLocaleString('vi-VN') + 'đ';
const fmtN = n => Math.round(n).toLocaleString('vi-VN');
const fmtM = n => (n / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + ' tr';
const pct = (x, d = 1) => (x == null || !isFinite(x)) ? '—' : (x * 100).toFixed(d).replace('.', ',') + '%';
const ic = (n, cls = '') => `<i data-lucide="${n}" class="${cls}"></i>`;
const plat = p => `<span class="plat ${p}"><span class="dot"></span>${PLATFORMS[p].name}</span>`;
const pad = n => String(n).padStart(3, '0');
const sum = a => a.reduce((x, y) => x + y, 0);
const skuBy = id => SKUS.find(s => s.sku === id);

function toast(msg) {
  const t = $('#toast'); t.textContent = msg; t.classList.add('show');
  clearTimeout(toast._t); toast._t = setTimeout(() => t.classList.remove('show'), 2600);
}

// ---------- State (localStorage, best-effort) ----------
const DEFAULT_STATE = {
  auth: false, onboarded: false,
  user: { name: 'Nguyễn Thị Trâm', email: '' },
  company: { name: 'Công ty TNHH ABC Việt Nam', code: 'ABC', scale: 'Doanh nghiệp vừa và nhỏ', tax: '0312345678' },
  industries: [
    { code: 'NGA', name: 'Thời trang', plats: { SHO: 2, LAZ: 3, TTK: 1 } },
    { code: 'NGB', name: 'Mỹ phẩm', plats: { SHO: 2, LAZ: 1, TTK: 2 } },
  ],
  connected: false, dataFile: null, read: [], recs: {}, custom: [], chat: [], activity: [],
};
let S;
try { S = Object.assign({}, DEFAULT_STATE, JSON.parse(localStorage.getItem('psai') || '{}')); } catch (e) { S = Object.assign({}, DEFAULT_STATE); }
function save() { try { localStorage.setItem('psai', JSON.stringify(S)); } catch (e) { /* storage có thể bị chặn */ } }
function log(text) { S.activity.unshift({ t: new Date().toLocaleString('vi-VN'), text }); S.activity = S.activity.slice(0, 50); save(); }

// UI state không cần lưu
const ui = {
  impactPlat: 'ALL', impactInd: 'ALL', impactSort: 'delta',
  cmpSku: SKUS[0].sku, cmpWhich: 'next',
  polPlats: ['SHO', 'TTK', 'LAZ'], polGroups: POLICY_GROUPS.slice(0, 3), polInd: 'NGB', polPrice: 200000, polTab: 'compare',
  simSku: SKUS[0].sku, simPlat: 'SHO', simPick: null, elastic: -1.3, wi: { price: 0, voucher: 0, ads: 0, fee: 0 },
  adsBudget: 60000000, promoBudget: 30000000, capacity: 400,
  reportTab: 'recs', histTab: 'policy', skuQ: '', skuInd: 'ALL', profitTab: 'impact', upload: null,
};
let charts = [];

// ---------- Tính toán xác định (không giao cho LLM) ----------
function pol(p, which) { return which === 'next' && POLICIES[p].next ? POLICIES[p].next : POLICIES[p].cur; }
function feePct(p, ind, which) { const x = pol(p, which); return x.commission[ind] + x.payment + x.service; }
function feeFixed(p, which) { return pol(p, which).fixed; }
// Chi phí không phụ thuộc giá trên mỗi đơn
function flatCost(s, p, o = {}) {
  const ads = (o.ads != null ? o.ads : s.ads) * ADS_FACTOR[p];
  const v = o.voucher != null ? o.voucher : s.voucher;
  return s.cost + s.pack + s.ship + ads + v;
}
function breakdown(s, p, which = 'cur', price = s.price, o = {}) {
  const platform = price * (feePct(p, s.ind, which) + (o.extraPct || 0)) + feeFixed(p, which);
  const ads = (o.ads != null ? o.ads : s.ads) * ADS_FACTOR[p];
  const voucher = o.voucher != null ? o.voucher : s.voucher;
  const ops = s.pack + s.ship;
  const profit = price - s.cost - platform - ads - voucher - ops;
  return { price, cost: s.cost, platform, ads, voucher, ops, profit, margin: profit / price };
}
const unitProfit = (s, p, which, price, o) => breakdown(s, p, which, price, o).profit;
// Giá để giữ lợi nhuận tuyệt đối: P = (chi phí cố định + LN mục tiêu) / (1 − %phí)
function priceKeepProfit(s, p, target) { const r = feePct(p, s.ind, 'next'); return (flatCost(s, p) + feeFixed(p, 'next') + target) / (1 - r); }
// Giá để giữ biên LN %: P = (chi phí cố định) / (1 − %phí − biên)
function priceKeepMargin(s, p, m) { const d = 1 - feePct(p, s.ind, 'next') - m; return d > 0 ? (flatCost(s, p) + feeFixed(p, 'next')) / d : null; }
const hasChange = p => !!POLICIES[p].next;

function impactRows() {
  const rows = [];
  SKUS.forEach(s => PKEYS.forEach(p => {
    const a = breakdown(s, p, 'cur'), b = breakdown(s, p, 'next');
    rows.push({ s, p, a, b, delta: b.profit - a.profit, monthly: (b.profit - a.profit) * s.sold[p], keep: priceKeepMargin(s, p, a.margin) });
  }));
  return rows;
}
function level(r) {
  if (r.b.profit < 0) return ['bad', 'Thua lỗ'];
  if (r.delta === 0) return ['grey', 'Không đổi'];
  const d = r.a.profit > 0 ? -r.delta / r.a.profit : 1;
  if (d >= 0.3) return ['bad', 'Cao'];
  if (d >= 0.1) return ['warn', 'Trung bình'];
  return ['ok', 'Thấp'];
}
function totals(which = 'cur') {
  let rev = 0, profit = 0; const byP = {};
  PKEYS.forEach(p => { byP[p] = { rev: 0, profit: 0, qty: 0 }; });
  SKUS.forEach(s => PKEYS.forEach(p => {
    const q = s.sold[p], b = breakdown(s, p, which);
    byP[p].rev += s.price * q; byP[p].profit += b.profit * q; byP[p].qty += q;
  }));
  PKEYS.forEach(p => { rev += byP[p].rev; profit += byP[p].profit; });
  return { rev, profit, byP };
}

// ponytail: mô hình cầu tuyến tính theo độ co giãn giá, thay bằng mô hình ML dự báo khi có dữ liệu thật
function simulate(s, p, e) {
  const q0 = s.sold[p], p0 = s.price, cur = unitProfit(s, p, 'cur');
  const mk = (key, name, desc, price, qty, which, o, extra) => {
    const b = breakdown(s, p, which, price, o);
    const q = Math.min(qty, s.stock);
    return Object.assign({ key, name, desc, price, qty: q, rev: price * q, fee: b.platform * q, unit: b.profit, profit: b.profit * q, capped: qty > s.stock }, extra || {});
  };
  const p2 = Math.round(priceKeepProfit(s, p, cur) / 1000) * 1000;
  const fsPrice = Math.round(p0 * 0.88 / 1000) * 1000;
  const s4pre = breakdown(s, p, 'cur', fsPrice, { extraPct: 0.02 }).profit * q0 * 0.5 * 1.55;
  const s4post = unitProfit(s, p, 'next') * q0 * 0.5 * 0.9;
  const sc = [
    mk(1, 'Giữ nguyên giá', 'Chấp nhận lợi nhuận/đơn giảm theo phí mới.', p0, q0, 'next'),
    mk(2, 'Tăng giá bù phí', `Tăng lên ${fmt(p2)} để giữ ${fmt(cur)}/đơn; sản lượng giảm theo độ co giãn.`, p2, q0 * (1 + e * (p2 - p0) / p0), 'next'),
    mk(3, 'Giữ giá, tối ưu KM/QC', 'Giảm 50% voucher, 30% quảng cáo; sản lượng giảm ~8%.', p0, q0 * 0.92, 'next', { voucher: s.voucher * 0.5, ads: s.ads * 0.7 }),
  ];
  const q4 = q0 * 0.5 * 1.55 + q0 * 0.5 * 0.9;
  sc.push({ key: 4, name: 'Flash Sale trước hiệu lực', desc: `Giảm còn ${fmt(fsPrice)} (−12%) nửa tháng trước ngày áp dụng phí mới, phí chương trình +2%.`, price: fsPrice, qty: Math.min(q4, s.stock), rev: fsPrice * q0 * 0.775 + p0 * q0 * 0.45, fee: 0, unit: (s4pre + s4post) / q4, profit: s4pre + s4post, capped: q4 > s.stock });
  const w = ui.wi, pw = p0 * (1 + w.price / 100);
  const qw = q0 * (1 + e * w.price / 100) * (1 + 0.2 * w.ads / 100) * (1 + 0.15 * w.voucher / 100);
  sc.push(mk(5, 'What-if tùy chỉnh', 'Kịch bản theo thanh trượt bên dưới.', pw, Math.max(0, qw), 'next', { voucher: s.voucher * (1 + w.voucher / 100), ads: s.ads * (1 + w.ads / 100), extraPct: w.fee / 100 }));
  const base = cur * q0;
  sc.forEach(x => { x.vsBase = x.profit - base; });
  const best = sc.slice(0, 4).reduce((a, b) => b.profit > a.profit ? b : a);
  return { sc, best, base };
}

// ponytail: phân bổ tỉ lệ theo (LN/đơn dương × sản lượng), thay bằng bài toán tối ưu có ràng buộc (LP) ở giai đoạn 2
function allocate() {
  const rows = SKUS.map(s => {
    const score = {}; PKEYS.forEach(p => { score[p] = Math.max(unitProfit(s, p, 'next'), 0) * s.sold[p]; });
    const tot = sum(PKEYS.map(p => score[p])) || 1;
    const share = {}; PKEYS.forEach(p => { share[p] = score[p] / tot; });
    const top = PKEYS.slice().sort((a, b) => score[b] - score[a])[0];
    return { s, score, share, top, tot };
  });
  const pScore = {}; PKEYS.forEach(p => { pScore[p] = sum(rows.map(r => r.score[p])); });
  const all = sum(PKEYS.map(p => pScore[p])) || 1;
  const pShare = {}; PKEYS.forEach(p => { pShare[p] = pScore[p] / all; });
  return { rows, pShare, pScore };
}

function notifications() {
  const n = POLICY_DOCS.filter(d => d.status === 'upcoming').map(d => ({ id: d.id, type: 'policy', plat: d.plat, title: `${PLATFORMS[d.plat].name}: ${d.title}`, body: `${d.change} · Hiệu lực ${d.effective}. Yêu cầu cập nhật phân tích tác động.`, time: d.id.endsWith('11') ? '2 giờ trước' : '1 ngày trước' }));
  impactRows().filter(r => r.b.profit < 0 || (r.a.profit > 0 && -r.delta / r.a.profit >= 0.3)).slice(0, 5).forEach(r => {
    n.push({ id: 'A-' + r.s.sku + r.p, type: 'profit', plat: r.p, title: `Cảnh báo lợi nhuận: ${r.s.name}`, body: `${PLATFORMS[r.p].name}: LN/đơn ${fmt(r.a.profit)} → ${fmt(r.b.profit)}${r.b.profit < 0 ? ' (chuyển sang lỗ)' : ''}.`, time: 'Hôm nay', sku: r.s.sku });
  });
  return n;
}
const unread = () => notifications().filter(n => S.read.indexOf(n.id) < 0).length;

// ---------- Router ----------
const NAV = [
  ['dashboard', 'layout-dashboard', 'Tổng quan'],
  ['business', 'building-2', 'Quản lý doanh nghiệp'],
  ['sku', 'package', 'Quản lý SKU'],
  ['policy', 'scale', 'So sánh chính sách'],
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
  policy: ['So sánh chính sách đa sàn', 'Theo dõi, đọc hiểu và so sánh biểu phí Shopee · TikTok Shop · Lazada'],
  profit: ['Phân tích lợi nhuận', 'Tác động chính sách tới từng SKU và so sánh lợi nhuận giữa các sàn'],
  simulate: ['Mô phỏng chiến lược', 'AI thử các phương án và chọn chiến lược có lợi nhuận kỳ vọng cao nhất'],
  allocate: ['Phân bổ đa sàn', 'Đề xuất phân bổ tồn kho và ngân sách để tối đa lợi nhuận toàn gian hàng'],
  alerts: ['Cảnh báo & thông báo', 'Thay đổi chính sách và rủi ro lợi nhuận cần xử lý'],
  report: ['Đề xuất & theo dõi', 'Báo cáo AI, quyết định của bạn và hiệu quả thực tế'],
  assistant: ['Trợ lý AI', 'Hỏi về chính sách, chi phí, lợi nhuận và đề xuất của hệ thống'],
  history: ['Lịch sử hoạt động', 'Lịch sử thay đổi chính sách và thao tác trong hệ thống'],
};

function route() {
  const h = (location.hash || '#/').slice(2).split('/');
  let page = h[0] || 'dashboard';
  if (!S.auth) page = 'login';
  else if (!S.onboarded && page !== 'onboarding') { location.hash = '#/onboarding/1'; return; }
  else if (page === 'login') page = 'dashboard';
  charts.forEach(c => c.destroy()); charts = [];
  const app = $('#app');
  if (page === 'login') app.innerHTML = viewLogin();
  else if (page === 'onboarding') app.innerHTML = viewOnboarding(+(h[1] || 1));
  else {
    const v = VIEWS[page] || VIEWS.dashboard;
    app.innerHTML = shell(VIEWS[page] ? page : 'dashboard', v());
  }
  if (window.lucide) lucide.createIcons();
  (AFTER[page] || (() => {}))();
  window.scrollTo(0, 0);
}
function rerender() { const y = window.scrollY; route(); window.scrollTo(0, y); }
window.addEventListener('hashchange', route);
const go = h => { location.hash = h; };

function shell(page, body) {
  const [t, sub] = TITLES[page];
  const n = unread();
  const ini = (S.user.name || 'U').trim().split(/\s+/).pop()[0].toUpperCase();
  return `<div class="shell">
  <aside class="side" id="side">
    <a class="brand" href="#/dashboard"><span class="logo">${ic('bar-chart-3')}</span><span>PLATFORM-<br>SHOCK <small>AI</small></span></a>
    <nav class="nav">
      ${NAV.map(([k, i, l], idx) => `${idx === 3 ? '<div class="nav-sep">Phân tích & tối ưu</div>' : ''}${idx === 9 ? '<div class="nav-sep">Hỗ trợ</div>' : ''}
      <a href="#/${k}" class="${k === page ? 'active' : ''}">${ic(i)}${l}${k === 'alerts' && n ? `<span class="cnt">${n}</span>` : ''}</a>`).join('')}
    </nav>
    <div class="upgrade">${ic('crown')}<b>Nâng cấp gói Pro</b><p class="small muted">Kết nối API sàn, tự động cập nhật chính sách và dữ liệu theo lịch.</p>
      <button class="btn btn-primary btn-sm" style="margin-top:12px" onclick="toast('Gói Pro sẽ mở ở Giai đoạn 2')">Nâng cấp ngay ${ic('arrow-right')}</button></div>
    <div class="user"><span class="avatar">${esc(ini)}</span><div style="flex:1;min-width:0"><div class="bold small">${esc(S.user.name)}</div><div class="xs muted">Quản trị viên</div></div>
      <button class="icon-btn" title="Đăng xuất" aria-label="Đăng xuất" onclick="A.logout()">${ic('log-out')}</button></div>
  </aside>
  <div class="main">
    <header class="topbar">
      <button class="icon-btn menu-btn" aria-label="Mở menu" onclick="A.menu()">${ic('menu')}</button>
      <div class="t-title"><h1>${t}</h1><p>${sub}</p></div>
      <a class="icon-btn bell" href="#/alerts" aria-label="Thông báo">${ic('bell')}${n ? `<span class="n">${n}</span>` : ''}</a>
      <a class="icon-btn" href="#/assistant" aria-label="Trợ lý AI">${ic('message-circle')}</a>
      <span class="avatar" title="${esc(S.user.name)}">${esc(ini)}</span>
    </header>
    <main class="content">${body}</main>
  </div></div>`;
}

// ---------- Actions ----------
const A = {
  menu() { const s = $('#side'); s.classList.toggle('open'); if (s.classList.contains('open')) { const d = document.createElement('div'); d.className = 'scrim'; d.onclick = () => { s.classList.remove('open'); d.remove(); }; document.body.appendChild(d); } },
  authTab(t) { ui.authTab = t; route(); },
  login(e) {
    e.preventDefault();
    const f = e.target, email = f.email.value.trim();
    if (!/^\S+@\S+\.\S+$/.test(email)) return toast('Email không hợp lệ');
    if (f.password.value.length < 6) return toast('Mật khẩu tối thiểu 6 ký tự');
    if (ui.authTab === 'register') { if (!f.biz.value.trim()) return toast('Vui lòng nhập tên doanh nghiệp'); S.company.name = f.biz.value.trim(); S.onboarded = false; }
    S.auth = true; S.user.email = email; log('Đăng nhập bằng email'); save(); go(S.onboarded ? '#/dashboard' : '#/onboarding/1'); route();
  },
  google() { S.auth = true; S.user.email = 'google-account'; log('Đăng nhập bằng Google'); save(); go(S.onboarded ? '#/dashboard' : '#/onboarding/1'); route(); },
  logout() { S.auth = false; save(); go('#/login'); },
  demo() { S.auth = true; S.onboarded = true; S.connected = true; S.dataFile = 'du-lieu-mau.csv'; log('Vào chế độ demo'); save(); go('#/dashboard'); },
  co(k, v) { S.company[k] = k === 'code' ? v.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 6) : v; save(); },
  coLive(k, el) { A.co(k, el.value); if (k === 'code') { el.value = S.company.code; document.querySelectorAll('[data-code]').forEach(x => { x.textContent = S.company.code || 'ABC'; }); } },
  indName(i, v) { S.industries[i].name = v; save(); },
  togglePlat(i, p) { const x = S.industries[i].plats; x[p] = x[p] > 0 ? 0 : 1; save(); rerender(); },
  shop(i, p, d) { const x = S.industries[i].plats; x[p] = Math.max(0, Math.min(20, (x[p] || 0) + d)); save(); rerender(); },
  addInd() {
    const used = S.industries.map(x => x.code); let k = 0, code;
    do { code = 'NG' + String.fromCharCode(65 + k++); } while (used.indexOf(code) >= 0);
    S.industries.push({ code, name: 'Ngành mới', plats: { SHO: 1, LAZ: 0, TTK: 0 } }); save(); rerender(); toast('Đã thêm ngành hàng ' + code);
  },
  delInd(i) { if (S.industries.length <= 1) return toast('Cần ít nhất một ngành hàng'); if (!confirm('Xóa ngành “' + S.industries[i].name + '”?')) return; S.industries.splice(i, 1); save(); rerender(); },
  next(step) {
    if (step === 1 && (!S.company.name.trim() || !S.company.code)) return toast('Vui lòng nhập tên và mã công ty');
    if (step === 2 && !S.industries.some(x => PKEYS.some(p => x.plats[p] > 0))) return toast('Chọn ít nhất một sàn đang hoạt động');
    if (step === 3 && !S.connected) return toast('Hãy kết nối gian hàng (dùng file mẫu cho MVP)');
    if (step === 4 && !S.dataFile) return toast('Hãy tải lên file dữ liệu hoặc dùng dữ liệu mẫu');
    go('#/onboarding/' + (step + 1));
  },
  connectAll() { S.connected = true; log('Kết nối gian hàng bằng file mẫu'); save(); rerender(); toast('Đã kết nối tất cả gian hàng (chế độ file mẫu)'); },
  pickFile() { $('#file').click(); },
  onFile(input) {
    const f = input.files[0]; if (!f) return;
    if (!/\.(csv|xlsx?|CSV|XLSX?)$/.test(f.name)) return toast('Chỉ hỗ trợ file Excel hoặc CSV');
    const done = rows => { ui.upload = { name: f.name, rows }; S.dataFile = f.name; log('Tải lên dữ liệu: ' + f.name); save(); rerender(); toast('Đã tải lên và chuẩn hóa ' + f.name); };
    if (/\.csv$/i.test(f.name)) { const r = new FileReader(); r.onload = () => done(Math.max(0, String(r.result).trim().split(/\r?\n/).length - 1)); r.readAsText(f); }
    else done(null);
  },
  sampleData() { ui.upload = { name: 'du-lieu-mau.csv', rows: SKUS.length * 3 }; S.dataFile = 'du-lieu-mau.csv'; log('Dùng dữ liệu mẫu'); save(); rerender(); toast('Đã nạp dữ liệu mẫu (có gắn nhãn mô phỏng)'); },
  template() {
    const head = 'platform,shop_code,sku,ten_san_pham,gia_ban,gia_von,phi_thanh_toan,phi_van_chuyen,chi_phi_dong_goi,chi_phi_quang_cao,voucher,flash_sale,ton_kho,so_luong_nhap,so_luong_ban,ty_le_hoan,ty_le_huy,ty_le_giao_thanh_cong';
    const lines = SKUS.flatMap(s => PKEYS.map(p => [PLATFORMS[p].name, `${S.company.code}-${s.ind}-${p}-001`, s.sku, s.name, s.price, s.cost, '', s.ship, s.pack, s.ads, s.voucher, 0, s.stock, '', s.sold[p], s.ret, 0.01, (1 - s.ret - 0.01).toFixed(2)].join(',')));
    const blob = new Blob(['﻿' + [head].concat(lines).join('\n')], { type: 'text/csv;charset=utf-8' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'mau-du-lieu-platform-shock.csv'; a.click(); URL.revokeObjectURL(a.href);
  },
  finish() { S.onboarded = true; log('Hoàn tất thiết lập tài khoản'); save(); go('#/dashboard'); },
  set(k, v) { ui[k] = v; rerender(); },
  setNum(k, v) { ui[k] = +v || 0; rerender(); },
  toggleArr(k, v) { const a = ui[k], i = a.indexOf(v); if (i >= 0) a.splice(i, 1); else a.push(v); rerender(); },
  wi(k, v) { ui.wi[k] = +v; ui.simPick = ui.simPick; rerender(); },
  pick(k) { ui.simPick = k; rerender(); },
  addRec() {
    const s = skuBy(ui.simSku), r = simulate(s, ui.simPlat, ui.elastic).sc.find(x => x.key === ui.simPick);
    S.custom.push({ id: 'C' + Date.now(), sku: s.sku, plat: ui.simPlat, scn: r.name, price: r.price, profit: r.profit, vs: r.vsBase });
    log(`Thêm đề xuất "${r.name}" cho ${s.sku} trên ${PLATFORMS[ui.simPlat].name}`); save(); toast('Đã thêm vào danh sách đề xuất'); go('#/report');
  },
  simFor(sku, p) { ui.simSku = sku; if (p) ui.simPlat = p; ui.simPick = null; go('#/simulate'); },
  rec(id, st) {
    S.recs[id] = st; const lbl = { ok: 'Chấp nhận', no: 'Từ chối' }[st];
    log(`${lbl} đề xuất ${id}`); save(); rerender(); toast('Đã ghi nhận: ' + lbl);
  },
  readAll() { S.read = notifications().map(n => n.id); save(); rerender(); },
  openNotif(id, sku, p) { if (S.read.indexOf(id) < 0) S.read.push(id); save(); if (sku) A.simFor(sku, p); else { ui.profitTab = 'impact'; go('#/profit'); } },
  uploadPolicy(input) {
    const f = input.files[0]; if (!f) return;
    ui.polDoc = { name: f.name, busy: true }; rerender();
    setTimeout(() => { ui.polDoc = { name: f.name, busy: false }; log('Tải lên văn bản chính sách: ' + f.name); save(); rerender(); }, 1200);
  },
  ask(q) {
    q = (q || $('#q').value).trim(); if (!q) return;
    S.chat.push({ me: true, text: q }, { me: false, text: answer(q) }); save(); rerender();
    const m = $('#msgs'); if (m) m.scrollTop = m.scrollHeight;
  },
  clearChat() { S.chat = []; save(); rerender(); },
  saveCompany(e) { e.preventDefault(); log('Cập nhật thông tin doanh nghiệp'); toast('Đã lưu thông tin doanh nghiệp'); },
};
window.A = A;

// ---------- Login (M1) ----------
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
    ${reg ? `<div class="field"><label for="biz">Tên doanh nghiệp</label><input class="input" id="biz" name="biz" placeholder="VD: Công ty TNHH ABC Việt Nam" autocomplete="organization"></div>` : ''}
    <div class="field"><label for="email">Email</label><input class="input" id="email" name="email" type="email" placeholder="ban@doanhnghiep.vn" autocomplete="email" required></div>
    <div class="field"><label for="password">Mật khẩu</label><input class="input" id="password" name="password" type="password" placeholder="Tối thiểu 6 ký tự" autocomplete="${reg ? 'new-password' : 'current-password'}" required></div>
    <button class="btn btn-primary btn-lg btn-block" type="submit">${reg ? 'Tạo tài khoản' : 'Đăng nhập'} ${ic('arrow-right')}</button>
    <button type="button" class="btn btn-soft btn-block" onclick="A.demo()">${ic('play')} Xem demo với dữ liệu mẫu</button>
    <p class="xs muted">Bản demo frontend: chưa kết nối máy chủ, dữ liệu lưu trên trình duyệt.</p>
  </form></section></div>`;
}

// ---------- Onboarding (M2, M3) ----------
const STEPS = ['Thông tin công ty', 'Thiết lập kinh doanh', 'Kết nối gian hàng', 'Nhập dữ liệu', 'Hoàn tất'];
function stepper(cur) {
  return `<div class="stepper">${STEPS.map((s, i) => {
    const n = i + 1, st = n < cur ? 'done' : n === cur ? 'on' : '';
    return `${i ? `<span class="ln ${n <= cur ? 'done' : ''}"></span>` : ''}<span class="s ${st}"><span class="c">${n < cur ? ic('check') : n}</span>${s}</span>`;
  }).join('')}</div>`;
}
function shopCodes(ind, p) { const n = ind.plats[p] || 0; return Array.from({ length: n }, (_, i) => `${S.company.code || 'ABC'}-${ind.code}-${p}-${pad(i + 1)}`); }
function allShops() { const r = []; S.industries.forEach(ind => PKEYS.forEach(p => shopCodes(ind, p).forEach(c => r.push({ code: c, p, ind })))); return r; }

function companyCard(editable) {
  return `<section class="card"><div class="card-h"><div class="title">${ic('building-2')}<h2>Thông tin công ty</h2></div></div>
  <div class="grid g2" style="align-items:start">
    <div class="row" style="align-items:flex-start;gap:20px">
      <div style="width:120px;height:96px;border-radius:14px;background:var(--p-50);display:grid;place-items:center;flex:none;font-weight:800;font-size:26px;color:var(--p-700)"><span data-code>${esc(S.company.code || 'ABC')}</span></div>
      <div class="stack-sm" style="flex:1;min-width:0">
        ${editable ? `
        <div class="field"><label for="co-name">Tên công ty</label><input class="input" id="co-name" value="${esc(S.company.name)}" oninput="A.co('name',this.value)"></div>
        <div class="grid g2" style="grid-template-columns:repeat(auto-fit,minmax(140px,1fr))">
          <div class="field"><label for="co-code">Mã công ty (tên tắt)</label><input class="input" id="co-code" value="${esc(S.company.code)}" maxlength="6" oninput="A.coLive('code',this)"></div>
          <div class="field"><label for="co-tax">Mã số thuế</label><input class="input" id="co-tax" value="${esc(S.company.tax)}" oninput="A.co('tax',this.value)"></div>
        </div>
        <div class="field"><label for="co-scale">Quy mô</label><select class="input" id="co-scale" onchange="A.co('scale',this.value)">${['Hộ kinh doanh', 'Doanh nghiệp vừa và nhỏ', 'Doanh nghiệp lớn'].map(x => `<option ${x === S.company.scale ? 'selected' : ''}>${x}</option>`).join('')}</select></div>`
        : `<h3>${esc(S.company.name)}</h3><div class="small muted">Mã công ty: <b class="bold" style="color:var(--ink)">CT-${esc(S.company.code)}</b></div><div class="small muted">Quy mô: ${esc(S.company.scale)}</div>`}
      </div>
    </div>
    <div class="hint">${ic('lightbulb')}<span>Một tài khoản có thể quản lý nhiều ngành hàng, nhiều shop và nhiều sàn cùng lúc. Mã công ty dùng để tự sinh mã shop.</span></div>
  </div></section>`;
}

function industryEditor() {
  return `<section class="card"><div class="card-h"><div class="title">${ic('boxes')}<h2>Ngành hàng của bạn</h2></div>
    <button class="btn btn-primary btn-sm" onclick="A.addInd()">${ic('plus')} Thêm ngành hàng</button></div>
  <p class="small muted" style="margin:-8px 0 16px">Tích chọn sàn đang hoạt động và nhập số lượng shop. Mã shop được sinh tự động.</p>
  <div class="grid g2">${S.industries.map((ind, i) => `
    <div class="ind-card">
      <div class="ind-h">${ic(i % 2 ? 'sparkle' : 'shirt')}<input aria-label="Tên ngành" value="${esc(ind.name)}" oninput="A.indName(${i},this.value)"><span class="badge">Mã: ${ind.code}</span>
        <button class="icon-btn" aria-label="Xóa ngành" onclick="A.delInd(${i})">${ic('trash-2')}</button></div>
      <div class="ind-cols">${PKEYS.map(p => {
        const on = ind.plats[p] > 0;
        return `<div class="ind-col ${p} ${on ? '' : 'off'}">
          <label class="check pname"><input type="checkbox" ${on ? 'checked' : ''} onchange="A.togglePlat(${i},'${p}')"> ${plat(p)}</label>
          <div class="shopcount"><button aria-label="Bớt shop" onclick="A.shop(${i},'${p}',-1)">−</button><span>${ind.plats[p] || 0} shop</span><button aria-label="Thêm shop" onclick="A.shop(${i},'${p}',1)">+</button></div>
          ${shopCodes(ind, p).map(c => `<span class="chip-code">${c}</span>`).join('')}
        </div>`;
      }).join('')}</div>
    </div>`).join('')}</div>
  <div class="grid g2" style="margin-top:16px">
    <div class="card flat" style="background:var(--p-50);border:none"><div class="row" style="margin-bottom:12px">${ic('key-round')}<h3>Quy tắc đặt mã shop</h3></div>
      <div class="row wrap" style="gap:24px"><div class="code-rule"><span data-code>${esc(S.company.code || 'ABC')}</span>-<span>NGA</span>-<span>SHO</span>-<span>001</span></div>
      <ul class="small" style="margin:0;padding-left:18px"><li><b data-code>${esc(S.company.code || 'ABC')}</b>: mã công ty</li><li>NGA/NGB: mã ngành hàng</li><li>SHO/TTK/LAZ: mã sàn</li><li>001: số thứ tự shop</li></ul></div></div>
    <div class="card flat" style="background:var(--p-50);border:none"><div class="row" style="margin-bottom:12px">${ic('star')}<h3>Ví dụ minh họa</h3></div>
      <div class="stack-sm small"><div><b>${esc(S.company.code || 'ABC')}-NGA-SHO-001</b> → Shop Thời trang trên Shopee</div><div><b>${esc(S.company.code || 'ABC')}-NGB-TTK-002</b> → Shop Mỹ phẩm thứ 2 trên TikTok Shop</div></div></div>
  </div></section>`;
}

const MAPPING = [
  ['Mã SKU / SKU người bán / Seller SKU', 'sku', 'Shopee · TikTok · Lazada'],
  ['Giá bán / Giá ưu đãi / Special price', 'gia_ban', 'Shopee · Lazada'],
  ['Phí cố định / Commission fee', 'phi_san', 'Shopee · TikTok'],
  ['Phí thanh toán / Transaction fee', 'phi_thanh_toan', 'Cả 3 sàn'],
  ['Số lượng bán / Units sold', 'so_luong_ban', 'Cả 3 sàn'],
  ['Tỷ lệ hoàn / Return rate', 'ty_le_hoan', 'Cả 3 sàn'],
];
const DATA_GROUPS = [
  ['tag', 'Thông tin sản phẩm', 'SKU, tên sản phẩm, giá bán'],
  ['wallet', 'Chi phí', 'Giá vốn, phí thanh toán, vận chuyển, đóng gói'],
  ['megaphone', 'Marketing', 'Quảng cáo, voucher, Flash Sale, khuyến mãi'],
  ['warehouse', 'Kho hàng', 'Tồn kho, số lượng nhập, số lượng bán'],
  ['badge-check', 'Chất lượng đơn', 'Tỷ lệ hoàn, hủy, giao thành công'],
];
function uploadBlock() {
  const u = ui.upload || (S.dataFile ? { name: S.dataFile, rows: null } : null);
  return `<div class="grid g2" style="align-items:start">
    <div class="stack">
      <div class="drop" onclick="A.pickFile()" ondragover="event.preventDefault();this.classList.add('over')" ondragleave="this.classList.remove('over')" ondrop="event.preventDefault();this.classList.remove('over');$('#file').files=event.dataTransfer.files;A.onFile($('#file'))" role="button" tabindex="0" onkeydown="if(event.key==='Enter')A.pickFile()">
        ${ic('upload-cloud')}<h3 style="margin-top:12px">Kéo thả hoặc chọn file Excel/CSV</h3><p class="small muted" style="margin-top:4px">Hỗ trợ .xlsx, .xls, .csv · tối đa 20MB</p>
        <input type="file" id="file" accept=".csv,.xlsx,.xls" hidden onchange="A.onFile(this)">
      </div>
      <div class="row wrap"><button class="btn btn-ghost btn-sm" onclick="A.template()">${ic('download')} Tải file mẫu</button><button class="btn btn-soft btn-sm" onclick="A.sampleData()">${ic('database')} Dùng dữ liệu mẫu</button></div>
      ${u ? `<div class="hint ok">${ic('check-circle-2')}<div><b>${esc(u.name)}</b> đã được tải lên${u.rows != null ? ` · ${fmtN(u.rows)} dòng` : ''}. Dữ liệu đã chuẩn hóa về một cấu trúc chung.</div></div>` : ''}
    </div>
    <div class="stack">
      <div class="card flat"><h3 style="margin-bottom:12px">Nhóm dữ liệu cần có</h3><div class="stack-sm">${DATA_GROUPS.map(([i, t, d]) => `<div class="row" style="align-items:flex-start">${u ? `<span class="pos">${ic('check-circle-2')}</span>` : `<span class="muted">${ic(i)}</span>`}<div><div class="bold small">${t}</div><div class="xs muted">${d}</div></div></div>`).join('')}</div></div>
    </div>
  </div>
  ${u ? `<div class="card flat" style="margin-top:16px"><div class="card-h"><div class="title">${ic('git-merge')}<h3>Chuẩn hóa dữ liệu giữa các sàn</h3></div><span class="badge ok">6/6 cột đã khớp</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Tên cột trên sàn</th><th>Trường chuẩn</th><th>Nguồn</th></tr>${MAPPING.map(m => `<tr><td>${m[0]}</td><td><code>${m[1]}</code></td><td class="small muted">${m[2]}</td></tr>`).join('')}</table></div></div>` : ''}`;
}

function viewOnboarding(step) {
  step = Math.min(5, Math.max(1, step || 1));
  let body = '';
  if (step === 1) body = companyCard(true);
  if (step === 2) body = companyCard(false) + industryEditor();
  if (step === 3) {
    const shops = allShops();
    body = `<section class="card"><div class="card-h"><div class="title">${ic('plug')}<h2>Kết nối gian hàng</h2></div>
      <button class="btn btn-primary btn-sm" onclick="A.connectAll()" ${S.connected ? 'disabled' : ''}>${ic('link')} ${S.connected ? 'Đã kết nối' : 'Kết nối tất cả bằng file mẫu'}</button></div>
      <div class="hint" style="margin-bottom:16px">${ic('info')}<span>MVP dùng file dữ liệu mẫu / mô phỏng. Kết nối API trực tiếp với sàn sẽ có ở Giai đoạn 2 theo phạm vi quyền truy cập được hỗ trợ.</span></div>
      <div class="table-wrap"><table class="t"><tr><th>Mã shop</th><th>Sàn</th><th>Ngành</th><th>Phương thức</th><th>Trạng thái</th></tr>
      ${shops.map(x => `<tr><td class="bold">${x.code}</td><td>${plat(x.p)}</td><td>${esc(x.ind.name)}</td><td><select class="input input-sm" aria-label="Phương thức kết nối"><option>File mẫu (MVP)</option><option disabled>API sàn (Giai đoạn 2)</option></select></td>
      <td>${S.connected ? '<span class="badge ok">Đã kết nối</span>' : '<span class="badge grey">Chưa kết nối</span>'}</td></tr>`).join('')}</table></div></section>`;
  }
  if (step === 4) body = `<section class="card"><div class="card-h"><div class="title">${ic('file-spreadsheet')}<h2>Nhập dữ liệu kinh doanh</h2></div></div>${uploadBlock()}</section>`;
  if (step === 5) body = `<section class="card" style="text-align:center;padding:48px 24px"><div id="fin" class="stack" style="max-width:520px;margin:0 auto;align-items:center">
      <div class="kpi"><span class="k-ico" style="width:64px;height:64px;border-radius:20px;margin:0 auto">${ic('sparkles')}</span></div>
      <h2 style="font-size:22px">AI đang phân tích tình hình kinh doanh…</h2>
      <p class="muted">Doanh thu, lợi nhuận từng SKU trên từng sàn, hiệu quả quảng cáo – khuyến mãi và tồn kho. Kết quả tạo Baseline để so sánh khi chính sách thay đổi.</p>
      <div class="progress" style="width:100%"><i id="bar"></i></div>
      <div id="fin-steps" class="stack-sm small" style="text-align:left;width:100%"></div>
      <button class="btn btn-primary btn-lg" id="fin-btn" onclick="A.finish()" hidden>Vào Dashboard ${ic('arrow-right')}</button>
    </div></section>`;
  return `<div style="min-height:100vh;display:flex;flex-direction:column">
    <header class="topbar" style="flex-wrap:wrap"><a class="brand" href="#/onboarding/1" style="padding:0"><span class="logo">${ic('bar-chart-3')}</span></a>
      <div class="t-title"><h1>${step === 2 ? 'Thiết lập thông tin kinh doanh' : STEPS[step - 1]}</h1><p>Cấu hình doanh nghiệp, ngành hàng và các gian hàng của bạn để bắt đầu phân tích đa sàn.</p></div>
      <button class="btn btn-ghost btn-sm" onclick="A.logout()">${ic('log-out')} Thoát</button></header>
    <main class="content" style="margin:0 auto">
      ${stepper(step)}
      ${body}
      ${step < 5 ? `<div class="footer-bar">${step > 1 ? `<a class="btn btn-ghost btn-lg" href="#/onboarding/${step - 1}">${ic('arrow-left')} Quay lại</a>` : '<span></span>'}
        <button class="btn btn-primary btn-lg" onclick="A.next(${step})">Tiếp tục ${ic('arrow-right')}</button></div>` : ''}
    </main></div>`;
}

// ---------- Dashboard (M4) ----------
function kpi(icon, label, val, sub, tone) {
  return `<div class="card kpi"><div class="k-label"><span class="k-ico" ${tone ? `style="background:var(--${tone}-bg);color:var(--${tone})"` : ''}>${ic(icon)}</span>${label}</div><div class="k-val">${val}</div><div class="k-sub">${sub}</div></div>`;
}
const VIEWS = {};
const AFTER = {};

VIEWS.dashboard = () => {
  const c = totals('cur'), n = totals('next');
  const rows = impactRows();
  const skuProfit = SKUS.map(s => ({ s, profit: sum(PKEYS.map(p => unitProfit(s, p, 'cur') * s.sold[p])), rev: sum(PKEYS.map(p => s.price * s.sold[p])) })).sort((a, b) => b.profit - a.profit);
  const losing = rows.filter(r => r.a.profit < 0);
  const affected = new Set(rows.filter(r => r.delta < 0).map(r => r.s.sku)).size;
  return `
  <div class="hint">${ic('database')}<span>Dữ liệu: <b>${esc(S.dataFile || 'du-lieu-mau.csv')}</b> · Baseline tháng 11/2026 · <span class="badge">Dữ liệu mô phỏng</span></span></div>
  <div class="grid g4">
    ${kpi('banknote', 'Doanh thu tháng', fmtM(c.rev), '<span class="pos">▲ 6,2%</span> <span class="muted">so với tháng trước</span>')}
    ${kpi('piggy-bank', 'Lợi nhuận ròng', fmtM(c.profit), `<span class="muted">Biên LN</span> <b>${pct(c.profit / c.rev)}</b>`)}
    ${kpi('trending-down', 'LN sau chính sách mới', fmtM(n.profit), `<span class="neg">▼ ${fmtM(c.profit - n.profit)}/tháng</span>`, 'bad')}
    ${kpi('alert-triangle', 'SKU bị ảnh hưởng', `${affected}/${SKUS.length}`, `<span class="neg">${losing.length} cặp SKU–sàn đang lỗ</span>`, 'warn')}
  </div>
  <div class="grid g2">
    <section class="card"><div class="card-h"><div class="title">${ic('line-chart')}<h2>Lợi nhuận 6 tháng theo sàn</h2></div><span class="small muted">triệu đồng</span></div><div class="chart-box"><canvas id="c-line"></canvas></div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('bar-chart-3')}<h2>Doanh thu & lợi nhuận theo sàn</h2></div><span class="small muted">tháng này</span></div><div class="chart-box"><canvas id="c-bar"></canvas></div></section>
  </div>
  <div class="grid g2">
    <section class="card"><div class="card-h"><div class="title">${ic('trophy')}<h2>Hiệu quả SKU</h2></div><a class="btn btn-ghost btn-sm" href="#/profit">Xem chi tiết ${ic('arrow-right')}</a></div>
      <div class="table-wrap"><table class="t"><tr><th>SKU</th><th class="num">Doanh thu</th><th class="num">Lợi nhuận</th><th class="num">Biên</th><th>Nhóm</th></tr>
      ${skuProfit.map(x => { const m = x.profit / x.rev; return `<tr><td><div class="bold small">${x.s.name}</div><div class="xs muted">${x.s.sku}</div></td><td class="num">${fmtM(x.rev)}</td><td class="num ${x.profit < 0 ? 'neg' : ''}">${fmtM(x.profit)}</td><td class="num">${pct(m)}</td><td>${m >= 0.15 ? '<span class="badge ok">Lãi cao</span>' : m > 0 ? '<span class="badge warn">Lãi thấp</span>' : '<span class="badge bad">Thua lỗ</span>'}</td></tr>`; }).join('')}
      </table></div></section>
    <div class="stack">
      <section class="card"><div class="card-h"><div class="title">${ic('pie-chart')}<h2>Tỷ trọng doanh thu</h2></div></div><div class="chart-box sm"><canvas id="c-pie"></canvas></div></section>
      <section class="ai-box"><div class="ai-h">${ic('sparkles')} AI tóm tắt</div><ul class="small">
        <li>TikTok Shop tăng trưởng nhanh nhất (+76% doanh thu trong 6 tháng) nhưng chi phí quảng cáo cao nhất.</li>
        <li>Shopee sẽ tăng phí cố định ngành Mỹ phẩm lên 13% từ 01/12/2026, LN toàn gian hàng giảm khoảng ${fmtM(c.profit - n.profit)}/tháng.</li>
        <li>${losing.length ? `${losing[0].s.name} đang lỗ trên ${PLATFORMS[losing[0].p].name}, nên xem lại giá bán hoặc chuyển ưu tiên sang sàn khác.` : 'Không có SKU nào đang lỗ.'}</li>
      </ul><div class="row wrap" style="margin-top:14px"><a class="btn btn-primary btn-sm" href="#/profit">Xem tác động SKU</a><a class="btn btn-ghost btn-sm" href="#/simulate">Mô phỏng chiến lược</a></div></section>
    </div>
  </div>`;
};
if (window.Chart) { Chart.defaults.font.family = 'Inter'; Chart.defaults.color = '#64748b'; }
function mkChart(id, cfg) { const el = document.getElementById(id); if (el && window.Chart) charts.push(new Chart(el, cfg)); }
const colors = PKEYS.map(p => PLATFORMS[p].color);
const baseOpts = { responsive: true, maintainAspectRatio: false, plugins: { legend: { position: 'bottom', labels: { usePointStyle: true, boxWidth: 8 } } }, scales: { x: { grid: { display: false } }, y: { grid: { color: '#f1f0f7' }, beginAtZero: true } } };
AFTER.dashboard = () => {
  const t = totals('cur');
  mkChart('c-line', { type: 'line', data: { labels: HISTORY.months, datasets: PKEYS.map((p, i) => ({ label: PLATFORMS[p].name, data: HISTORY.profit[p], borderColor: colors[i], backgroundColor: colors[i], tension: .35, pointRadius: 3 })) }, options: baseOpts });
  mkChart('c-bar', { type: 'bar', data: { labels: PKEYS.map(p => PLATFORMS[p].name), datasets: [{ label: 'Doanh thu (tr)', data: PKEYS.map(p => t.byP[p].rev / 1e6), backgroundColor: '#ddd6fe', borderRadius: 8 }, { label: 'Lợi nhuận (tr)', data: PKEYS.map(p => t.byP[p].profit / 1e6), backgroundColor: '#6d28d9', borderRadius: 8 }] }, options: baseOpts });
  mkChart('c-pie', { type: 'doughnut', data: { labels: PKEYS.map(p => PLATFORMS[p].name), datasets: [{ data: PKEYS.map(p => t.byP[p].rev), backgroundColor: colors, borderWidth: 0 }] }, options: { responsive: true, maintainAspectRatio: false, cutout: '68%', plugins: { legend: { position: 'right', labels: { usePointStyle: true, boxWidth: 8 } } } } });
};

// ---------- Business ----------
VIEWS.business = () => {
  const shops = allShops();
  return `<form onsubmit="A.saveCompany(event)">${companyCard(true)}<div class="row" style="justify-content:flex-end;margin-top:12px"><button class="btn btn-primary">${ic('save')} Lưu thông tin</button></div></form>
  ${industryEditor()}
  <section class="card"><div class="card-h"><div class="title">${ic('store')}<h2>Danh sách gian hàng (${shops.length})</h2></div><span class="badge ${S.connected ? 'ok' : 'grey'}">${S.connected ? 'Đã kết nối bằng file mẫu' : 'Chưa kết nối'}</span></div>
    <div class="table-wrap"><table class="t"><tr><th>Mã shop</th><th>Sàn</th><th>Ngành hàng</th><th>Nguồn dữ liệu</th><th>Cập nhật</th></tr>
    ${shops.map(x => `<tr><td class="bold">${x.code}</td><td>${plat(x.p)}</td><td>${esc(x.ind.name)}</td><td class="small">File mẫu (MVP)</td><td class="small muted">13/11/2026</td></tr>`).join('')}</table></div></section>`;
};

// ---------- SKU ----------
VIEWS.sku = () => {
  const q = ui.skuQ.toLowerCase();
  const list = SKUS.filter(s => (ui.skuInd === 'ALL' || s.ind === ui.skuInd) && (!q || (s.sku + s.name).toLowerCase().indexOf(q) >= 0));
  return `<section class="card"><div class="card-h"><div class="title">${ic('package')}<h2>Danh mục sản phẩm (${list.length})</h2></div>
    <div class="row wrap"><input class="input input-sm" style="width:220px" placeholder="Tìm SKU, tên sản phẩm…" value="${esc(ui.skuQ)}" onchange="A.set('skuQ',this.value)" aria-label="Tìm SKU">
    <select class="input input-sm" onchange="A.set('skuInd',this.value)" aria-label="Lọc ngành"><option value="ALL">Tất cả ngành</option>${Object.keys(INDUSTRIES).map(k => `<option value="${k}" ${ui.skuInd === k ? 'selected' : ''}>${INDUSTRIES[k]}</option>`).join('')}</select>
    <button class="btn btn-ghost btn-sm" onclick="A.template()">${ic('download')} File mẫu</button></div></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Ngành</th><th class="num">Giá bán</th><th class="num">Giá vốn</th><th class="num">Đóng gói + ship</th><th class="num">QC/đơn</th><th class="num">Voucher/đơn</th><th class="num">Tồn kho</th><th class="num">Đã bán (S/T/L)</th><th class="num">Tỷ lệ hoàn</th></tr>
    ${list.map(s => `<tr><td><div class="bold small">${s.name}</div><div class="xs muted">${s.sku}</div></td><td><span class="badge grey">${INDUSTRIES[s.ind]}</span></td><td class="num">${fmt(s.price)}</td><td class="num">${fmt(s.cost)}</td><td class="num">${fmt(s.pack + s.ship)}</td><td class="num">${fmt(s.ads)}</td><td class="num">${fmt(s.voucher)}</td>
    <td class="num">${fmtN(s.stock)}${s.stock < sum(PKEYS.map(p => s.sold[p])) ? ' <span class="badge warn">Thấp</span>' : ''}</td><td class="num">${PKEYS.map(p => s.sold[p]).join(' / ')}</td><td class="num ${s.ret > 0.07 ? 'neg' : ''}">${pct(s.ret)}</td></tr>`).join('') || `<tr><td colspan="10" class="empty">Không tìm thấy SKU phù hợp</td></tr>`}
    </table></div></section>
  <section class="card"><div class="card-h"><div class="title">${ic('file-spreadsheet')}<h2>Cập nhật dữ liệu</h2></div></div>${uploadBlock()}</section>`;
};

// ---------- Policy (B6, B7 – TN1) ----------
function polRows() {
  const ind = ui.polInd, rows = [];
  const pc = (k, label) => rows.push({ label, vals: ui.polPlats.map(p => { const a = k(POLICIES[p].cur), b = POLICIES[p].next ? k(POLICIES[p].next) : a; return { a, b, fmt: k.fmt }; }) });
  const g = ui.polGroups;
  if (g.indexOf('Phí cố định/hoa hồng') >= 0) { const f = x => x.commission[ind]; f.fmt = pct; pc(f, `Phí cố định/hoa hồng (${INDUSTRIES[ind]})`); }
  if (g.indexOf('Phí thanh toán') >= 0) { const f = x => x.payment; f.fmt = pct; pc(f, 'Phí thanh toán'); }
  if (g.indexOf('Phí dịch vụ & chương trình') >= 0) { const f = x => x.service; f.fmt = pct; pc(f, 'Phí dịch vụ & chương trình'); const h = x => x.fixed; h.fmt = fmt; pc(h, 'Phí cố định/đơn'); }
  const txt = (key, label) => rows.push({ label, text: ui.polPlats.map(p => POLICIES[p][key]) });
  if (g.indexOf('Vận chuyển') >= 0) txt('shipping', 'Vận chuyển');
  if (g.indexOf('Hoàn tiền & trả hàng') >= 0) txt('returns', 'Hoàn tiền & trả hàng');
  if (g.indexOf('Điều kiện khuyến mãi') >= 0) txt('promo', 'Điều kiện khuyến mãi');
  if (g.indexOf('Quảng cáo & hỗ trợ') >= 0) txt('ads', 'Quảng cáo & hỗ trợ');
  rows.push({ label: 'Ngày hiệu lực thay đổi', text: ui.polPlats.map(p => POLICIES[p].next ? POLICIES[p].effective : 'Không có thay đổi') });
  return rows;
}
VIEWS.policy = () => {
  const tabs = `<div class="tabs"><button class="${ui.polTab === 'compare' ? 'on' : ''}" onclick="A.set('polTab','compare')">So sánh chính sách</button><button class="${ui.polTab === 'lib' ? 'on' : ''}" onclick="A.set('polTab','lib')">Thư viện chính sách</button></div>`;
  if (ui.polTab === 'lib') {
    const st = { upcoming: ['warn', 'Sắp hiệu lực'], active: ['ok', 'Đang hiệu lực'], expired: ['grey', 'Đã thay thế'] };
    return `${tabs}<section class="card"><div class="card-h"><div class="title">${ic('library')}<h2>Thư viện chính sách</h2></div>
      <label class="btn btn-primary btn-sm">${ic('upload')} Tải lên văn bản chính sách<input type="file" hidden accept=".pdf,.doc,.docx,.txt" onchange="A.uploadPolicy(this)"></label></div>
      <div class="hint" style="margin-bottom:16px">${ic('info')}<span>Hệ thống lưu <b>chính sách cũ gần nhất và chính sách mới</b> để phân tích (dự kiến áp dụng RAG). AI trích xuất: loại phí, mức phí, đối tượng, ngành hàng, ngày hiệu lực, trạng thái.</span></div>
      ${ui.polDoc ? `<div class="ai-box" style="margin-bottom:16px"><div class="ai-h">${ic(ui.polDoc.busy ? 'loader-2' : 'sparkles', ui.polDoc.busy ? 'spin' : '')} ${ui.polDoc.busy ? 'AI đang đọc hiểu' : 'Kết quả trích xuất'}: ${esc(ui.polDoc.name)}</div>
        ${ui.polDoc.busy ? '<p class="small muted">Đang phân loại và trích xuất nội dung…</p>' : `<div class="table-wrap"><table class="t"><tr><th>Trường</th><th>Giá trị trích xuất</th></tr><tr><td>Sàn</td><td>Shopee</td></tr><tr><td>Loại phí</td><td>Phí cố định/hoa hồng</td></tr><tr><td>Mức phí</td><td>10% → 13%</td></tr><tr><td>Ngành áp dụng</td><td>Mỹ phẩm</td></tr><tr><td>Ngày hiệu lực</td><td>01/12/2026</td></tr><tr><td>Độ tin cậy</td><td><span class="badge ok">92%</span> · cần người dùng xác nhận</td></tr></table></div>`}</div>` : ''}
      <div class="table-wrap"><table class="t"><tr><th>Mã</th><th>Sàn</th><th>Chính sách</th><th>Nhóm</th><th>Ngành</th><th>Thay đổi</th><th>Hiệu lực</th><th>Trạng thái</th></tr>
      ${POLICY_DOCS.map(d => `<tr><td class="xs muted">${d.id}</td><td>${plat(d.plat)}</td><td class="bold small">${d.title}</td><td class="small">${d.group}</td><td class="small">${d.ind}</td><td class="small">${d.change}</td><td class="small nowrap">${d.effective}</td><td><span class="badge ${st[d.status][0]}">${st[d.status][1]}</span></td></tr>`).join('')}</table></div></section>`;
  }
  const rows = polRows(), price = ui.polPrice;
  const costs = ui.polPlats.map(p => ({ p, cur: price * feePct(p, ui.polInd, 'cur') + feeFixed(p, 'cur'), next: price * feePct(p, ui.polInd, 'next') + feeFixed(p, 'next') })).sort((a, b) => a.next - b.next);
  const maxC = Math.max.apply(null, costs.map(c => c.next).concat([1]));
  return `${tabs}
  <div class="grid" style="grid-template-columns:minmax(240px,300px) 1fr;align-items:start" id="pol-grid">
    <section class="card stack">
      <h3>${ic('sliders-horizontal')} Bộ lọc so sánh</h3>
      <div class="field"><label>Sàn</label><div class="listbox">${PKEYS.map(p => `<label><input type="checkbox" ${ui.polPlats.indexOf(p) >= 0 ? 'checked' : ''} onchange="A.toggleArr('polPlats','${p}')">${plat(p)}</label>`).join('')}</div></div>
      <div class="field"><label>Nhóm chính sách</label><div class="listbox">${POLICY_GROUPS.map(g => `<label><input type="checkbox" ${ui.polGroups.indexOf(g) >= 0 ? 'checked' : ''} onchange="A.toggleArr('polGroups','${g}')">${g}</label>`).join('')}</div></div>
      <div class="field"><label for="pind">Ngành hàng</label><select class="input" id="pind" onchange="A.set('polInd',this.value)">${Object.keys(INDUSTRIES).map(k => `<option value="${k}" ${ui.polInd === k ? 'selected' : ''}>${INDUSTRIES[k]}</option>`).join('')}</select></div>
      <div class="field"><label for="pprice">Giá bán mẫu để tính tổng phí</label><input class="input" id="pprice" type="number" min="1000" step="1000" value="${price}" onchange="A.setNum('polPrice',this.value)"></div>
    </section>
    <div class="stack">
      ${ui.polPlats.length ? `<section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Bảng so sánh theo tiêu chí</h2></div><span class="small muted">Hiện tại → Sau thay đổi</span></div>
        <div class="table-wrap"><table class="t"><tr><th>Tiêu chí</th>${ui.polPlats.map(p => `<th>${plat(p)}</th>`).join('')}</tr>
        ${rows.map(r => `<tr><td class="bold small">${r.label}</td>${r.text ? r.text.map(t => `<td class="small">${t}</td>`).join('') : r.vals.map(v => `<td class="nowrap">${v.fmt(v.a)}${v.a !== v.b ? ` → <b class="neg">${v.fmt(v.b)}</b> <span class="badge bad">Tăng</span>` : ' <span class="badge grey">Giữ nguyên</span>'}</td>`).join('')}</tr>`).join('')}
        </table></div></section>
      <section class="card"><div class="card-h"><div class="title">${ic('calculator')}<h2>Tổng phí sàn cho đơn ${fmt(price)} – ${INDUSTRIES[ui.polInd]}</h2></div></div>
        <div class="stack-sm">${costs.map((c, i) => `<div><div class="row between small"><span>${plat(c.p)} ${i === 0 ? '<span class="badge ok">Thấp nhất</span>' : ''}</span><span><span class="muted">${fmt(c.cur)} →</span> <b>${fmt(c.next)}</b> <span class="muted">(${pct(c.next / price)})</span></span></div><div class="bar" style="margin-top:6px"><i style="width:${c.next / maxC * 100}%;background:${PLATFORMS[c.p].color}"></i></div></div>`).join('')}</div></section>
      <section class="ai-box"><div class="ai-h">${ic('sparkles')} AI phân tích</div><ul class="small">
        <li>Với đơn ${fmt(price)} ngành ${INDUSTRIES[ui.polInd]}, <b>${PLATFORMS[costs[0].p].name}</b> có tổng phí sàn thấp nhất (${fmt(costs[0].next)}) sau khi chính sách mới có hiệu lực.</li>
        ${ui.polPlats.indexOf('SHO') >= 0 ? `<li>Shopee: phí cố định ngành ${INDUSTRIES[ui.polInd]} tăng lên ${pct(POLICIES.SHO.next.commission[ui.polInd], 0)} và thêm 3.000đ/đơn từ ${POLICIES.SHO.effective} – ảnh hưởng mạnh nhất tới sản phẩm giá thấp.</li>` : ''}
        ${ui.polPlats.indexOf('TTK') >= 0 ? `<li>TikTok Shop: phí thanh toán 4% → 5% từ ${POLICIES.TTK.effective}; chi phí quảng cáo thực tế thường cao hơn nên cần xem tổng chi phí theo SKU.</li>` : ''}
        <li>Lưu ý: không kết luận sàn rẻ nhất chỉ dựa vào một mức phí – hãy xem <a href="#/profit">lợi nhuận thực tế theo SKU</a>.</li>
      </ul></section>` : `<div class="card empty">Chọn ít nhất một sàn để so sánh</div>`}
    </div>
  </div>`;
};
AFTER.policy = () => { const g = $('#pol-grid'); if (g && innerWidth < 900) g.style.gridTemplateColumns = '1fr'; };

// ---------- Profit (B9 TN2, B10 TN3) ----------
VIEWS.profit = () => {
  const tabs = `<div class="tabs"><button class="${ui.profitTab === 'impact' ? 'on' : ''}" onclick="A.set('profitTab','impact')">Tác động theo SKU (TN2)</button><button class="${ui.profitTab === 'cmp' ? 'on' : ''}" onclick="A.set('profitTab','cmp')">So sánh lợi nhuận đa sàn (TN3)</button></div>`;
  if (ui.profitTab === 'cmp') return tabs + viewCompare();
  let rows = impactRows().filter(r => (ui.impactPlat === 'ALL' || r.p === ui.impactPlat) && (ui.impactInd === 'ALL' || r.s.ind === ui.impactInd));
  rows.sort(ui.impactSort === 'delta' ? (a, b) => a.monthly - b.monthly : (a, b) => a.b.margin - b.b.margin);
  const loss = sum(rows.map(r => r.monthly));
  const hit = rows.filter(r => r.delta < 0).length;
  return `${tabs}
  <div class="grid g4">
    ${kpi('list-checks', 'Cặp SKU–sàn bị ảnh hưởng', `${hit}/${rows.length}`, '<span class="muted">theo bộ lọc hiện tại</span>', 'warn')}
    ${kpi('trending-down', 'LN giảm dự kiến/tháng', fmtM(-loss), '<span class="muted">giữ nguyên giá & sản lượng</span>', 'bad')}
    ${kpi('calendar-clock', 'Hiệu lực sớm nhất', '01/12', '<span class="muted">Shopee – phí cố định</span>')}
    ${kpi('x-circle', 'Chuyển sang lỗ', rows.filter(r => r.b.profit < 0 && r.a.profit >= 0).length, '<span class="muted">cần xử lý ngay</span>', 'bad')}
  </div>
  <section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Bảng tác động chính sách tới từng SKU</h2></div>
    <div class="row wrap">
      <select class="input input-sm" aria-label="Lọc sàn" onchange="A.set('impactPlat',this.value)"><option value="ALL">Tất cả sàn</option>${PKEYS.map(p => `<option value="${p}" ${ui.impactPlat === p ? 'selected' : ''}>${PLATFORMS[p].name}</option>`).join('')}</select>
      <select class="input input-sm" aria-label="Lọc ngành" onchange="A.set('impactInd',this.value)"><option value="ALL">Tất cả ngành</option>${Object.keys(INDUSTRIES).map(k => `<option value="${k}" ${ui.impactInd === k ? 'selected' : ''}>${INDUSTRIES[k]}</option>`).join('')}</select>
      <select class="input input-sm" aria-label="Sắp xếp" onchange="A.set('impactSort',this.value)"><option value="delta">Sắp xếp: LN giảm nhiều nhất</option><option value="margin" ${ui.impactSort === 'margin' ? 'selected' : ''}>Sắp xếp: biên LN mới thấp nhất</option></select>
    </div></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn</th><th class="num">Giá hiện tại</th><th class="num">Biên LN hiện tại</th><th class="num">Biên LN mới (giá hiện tại)</th><th class="num">LN/đơn thay đổi</th><th class="num">Giá mới để giữ biên LN</th><th>Mức ảnh hưởng</th><th></th></tr>
    ${rows.map(r => { const lv = level(r); return `<tr><td><div class="bold small">${r.s.name}</div><div class="xs muted">${r.s.sku}</div></td><td>${plat(r.p)}</td><td class="num">${fmt(r.s.price)}</td><td class="num">${pct(r.a.margin)}</td><td class="num ${r.b.margin < 0 ? 'neg' : ''}">${pct(r.b.margin)}</td><td class="num ${r.delta < 0 ? 'neg' : ''}">${r.delta ? fmt(r.delta) : '0đ'}</td><td class="num">${r.delta ? (r.keep ? `<b>${fmt(Math.ceil(r.keep / 1000) * 1000)}</b> <span class="xs muted">(+${pct(r.keep / r.s.price - 1)})</span>` : '—') : '<span class="muted">Không cần</span>'}</td><td><span class="badge ${lv[0]}">${lv[1]}</span></td>
      <td>${r.delta < 0 || r.b.profit < 0 ? `<button class="btn btn-soft btn-sm" onclick="A.simFor('${r.s.sku}','${r.p}')">Mô phỏng</button>` : ''}</td></tr>`; }).join('')}
    </table></div>
    <p class="xs muted" style="margin-top:12px">Công thức: Giá giữ biên = (giá vốn + đóng gói + ship + QC + voucher + phí cố định/đơn) ÷ (1 − %phí sàn mới − biên LN hiện tại). Tính toán xác định, không dùng mô hình ngôn ngữ.</p>
  </section>`;
};
function viewCompare() {
  const s = skuBy(ui.cmpSku), w = ui.cmpWhich;
  const b = {}; PKEYS.forEach(p => { b[p] = breakdown(s, p, w); });
  const best = PKEYS.slice().sort((x, y) => b[y].profit - b[x].profit)[0];
  const line = (label, k, neg) => `<tr><td class="small">${label}</td>${PKEYS.map(p => `<td class="num">${neg ? '−' : ''}${fmt(b[p][k])}</td>`).join('')}</tr>`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('git-compare')}<h2>So sánh cùng SKU trên 3 sàn</h2></div>
    <div class="row wrap"><select class="input input-sm" aria-label="Chọn SKU" onchange="A.set('cmpSku',this.value)">${SKUS.map(x => `<option value="${x.sku}" ${x.sku === s.sku ? 'selected' : ''}>${x.sku} · ${x.name}</option>`).join('')}</select>
    <div class="tabs"><button class="${w === 'cur' ? 'on' : ''}" onclick="A.set('cmpWhich','cur')">Chính sách hiện tại</button><button class="${w === 'next' ? 'on' : ''}" onclick="A.set('cmpWhich','next')">Sau thay đổi</button></div></div></div>
    <div class="grid g2" style="align-items:start">
      <div class="table-wrap"><table class="t"><tr><th>Chỉ tiêu / đơn</th>${PKEYS.map(p => `<th class="num">${plat(p)}</th>`).join('')}</tr>
        ${line('Doanh thu (giá bán)', 'price')}${line('Giá vốn', 'cost', 1)}${line('Phí nền tảng', 'platform', 1)}${line('Chi phí quảng cáo', 'ads', 1)}${line('Chi phí khuyến mãi', 'voucher', 1)}${line('Chi phí vận hành', 'ops', 1)}
        <tr class="hl"><td class="bold">Lợi nhuận ròng/đơn</td>${PKEYS.map(p => `<td class="num bold ${b[p].profit < 0 ? 'neg' : ''}">${fmt(b[p].profit)}</td>`).join('')}</tr>
        <tr><td class="small">Biên LN</td>${PKEYS.map(p => `<td class="num">${pct(b[p].margin)}</td>`).join('')}</tr>
        <tr><td class="small">Sản lượng tháng</td>${PKEYS.map(p => `<td class="num">${fmtN(s.sold[p])}</td>`).join('')}</tr>
        <tr class="hl"><td class="bold">LN tháng</td>${PKEYS.map(p => `<td class="num bold">${fmtM(b[p].profit * s.sold[p])}</td>`).join('')}</tr>
      </table></div>
      <div class="stack"><div class="chart-box"><canvas id="c-cmp"></canvas></div>
        <div class="ai-box"><div class="ai-h">${ic('sparkles')} Nhận định</div><p class="small"><b>${PLATFORMS[best].name}</b> mang lại lợi nhuận/đơn cao nhất cho ${s.name} (${fmt(b[best].profit)}). ${PKEYS.filter(p => p !== best).map(p => `${PLATFORMS[p].name} thấp hơn ${fmt(b[best].profit - b[p].profit)}`).join(', ')}. Các con số mang tính minh họa, dựa trên biểu phí và dữ liệu mô phỏng.</p>
        <div class="row wrap" style="margin-top:12px"><button class="btn btn-primary btn-sm" onclick="A.simFor('${s.sku}','${best}')">Mô phỏng trên ${PLATFORMS[best].name}</button><a class="btn btn-ghost btn-sm" href="#/allocate">Xem phân bổ đa sàn</a></div></div>
      </div>
    </div></section>`;
}
AFTER.profit = () => {
  if (ui.profitTab !== 'cmp') return;
  const s = skuBy(ui.cmpSku), b = {}; PKEYS.forEach(p => { b[p] = breakdown(s, p, ui.cmpWhich); });
  const parts = [['Giá vốn', 'cost', '#c4b5fd'], ['Phí nền tảng', 'platform', '#7c3aed'], ['Quảng cáo', 'ads', '#f59e0b'], ['Khuyến mãi', 'voucher', '#fb7185'], ['Vận hành', 'ops', '#94a3b8'], ['Lợi nhuận', 'profit', '#10b981']];
  mkChart('c-cmp', { type: 'bar', data: { labels: PKEYS.map(p => PLATFORMS[p].name), datasets: parts.map(([l, k, c]) => ({ label: l, data: PKEYS.map(p => Math.round(b[p][k] / 1000)), backgroundColor: c })) }, options: Object.assign({}, baseOpts, { indexAxis: 'y', scales: { x: { stacked: true, grid: { color: '#f1f0f7' }, title: { display: true, text: 'nghìn đồng / đơn' } }, y: { stacked: true, grid: { display: false } } } }) });
};

// ---------- Simulate (B11) ----------
const NEXT_STEPS = {
  1: ['Theo dõi biên LN hàng tuần, đặt cảnh báo nếu biên < 5%.', 'Cân nhắc chuyển một phần tồn kho sang sàn có phí thấp hơn.', 'Rà soát lại chi phí đóng gói/vận chuyển để bù phần phí tăng.'],
  2: ['Cập nhật giá trên sàn trước ngày hiệu lực, thông báo khách hàng thân thiết.', 'Theo dõi tỷ lệ chuyển đổi 7 ngày sau khi tăng giá.', 'Nếu sản lượng giảm hơn dự báo, chuyển sang kịch bản kết hợp voucher.'],
  3: ['Giảm voucher đại trà, giữ voucher cho khách quay lại.', 'Tập trung ngân sách QC vào khung giờ có ROAS cao.', 'Theo dõi thứ hạng tìm kiếm của sản phẩm sau khi cắt QC.'],
  4: ['Đăng ký Flash Sale trước ngày phí mới có hiệu lực.', 'Chuẩn bị tồn kho và năng lực xử lý đơn cho sản lượng tăng.', 'Sau hiệu lực, quay lại giá chuẩn và đánh giá lại kịch bản 2/3.'],
  5: ['Lưu kịch bản tùy chỉnh để so sánh với thực tế.', 'Kiểm tra giả định độ co giãn với dữ liệu tháng gần nhất.', 'Đưa vào đề xuất nếu lợi nhuận cao hơn phương án AI.'],
};
VIEWS.simulate = () => {
  const s = skuBy(ui.simSku), p = ui.simPlat, r = simulate(s, p, ui.elastic);
  const pick = ui.simPick ? r.sc.find(x => x.key === ui.simPick) : null;
  const maxP = Math.max.apply(null, r.sc.map(x => Math.abs(x.profit)).concat([1]));
  const card = x => `<div class="scn ${ui.simPick === x.key ? 'on' : ''}" onclick="A.pick(${x.key})" role="button" tabindex="0" onkeydown="if(event.key==='Enter')A.pick(${x.key})">
      <div class="row between"><span class="badge ${x.key === 5 ? 'grey' : ''}">${x.key === 5 ? 'What-if' : 'Kịch bản ' + x.key}</span>${x === r.best ? `<span class="badge ok">${ic('award')} AI đề xuất</span>` : ''}</div>
      <h3>${x.name}</h3><p class="small muted">${x.desc}</p>
      <div class="grid" style="grid-template-columns:1fr 1fr;gap:8px" class="small">
        <div><div class="xs muted">Giá bán</div><b>${fmt(x.price)}</b></div><div><div class="xs muted">Sản lượng dự báo</div><b>${fmtN(x.qty)}</b>${x.capped ? ' <span class="badge warn">giới hạn tồn kho</span>' : ''}</div>
        <div><div class="xs muted">Doanh thu</div><b>${fmtM(x.rev)}</b></div><div><div class="xs muted">LN/đơn</div><b class="${x.unit < 0 ? 'neg' : ''}">${fmt(x.unit)}</b></div>
      </div>
      <div><div class="xs muted">Lợi nhuận ròng/tháng</div><div class="big ${x.profit < 0 ? 'neg' : ''}">${fmtM(x.profit)}</div><div class="xs ${x.vsBase < 0 ? 'neg' : 'pos'}">${x.vsBase < 0 ? '▼' : '▲'} ${fmtM(Math.abs(x.vsBase))} so với hiện tại</div></div>
      <div class="bar"><i style="width:${Math.max(0, x.profit) / maxP * 100}%;${x === r.best ? 'background:var(--ok)' : ''}"></i></div>
    </div>`;
  return `<section class="card"><div class="grid g4" style="align-items:end">
    <div class="field"><label for="ssku">Sản phẩm</label><select class="input" id="ssku" onchange="ui.simPick=null;A.set('simSku',this.value)">${SKUS.map(x => `<option value="${x.sku}" ${x.sku === s.sku ? 'selected' : ''}>${x.sku} · ${x.name}</option>`).join('')}</select></div>
    <div class="field"><label for="splat">Sàn</label><select class="input" id="splat" onchange="ui.simPick=null;A.set('simPlat',this.value)">${PKEYS.map(x => `<option value="${x}" ${x === p ? 'selected' : ''}>${PLATFORMS[x].name}${hasChange(x) ? ' · có thay đổi phí' : ''}</option>`).join('')}</select></div>
    <div class="field"><label for="sel">Độ co giãn giá của cầu</label><input class="input" id="sel" type="number" step="0.1" max="0" value="${ui.elastic}" onchange="A.setNum('elastic',this.value)"></div>
    <div class="small"><div class="muted">Hiện tại: ${fmt(s.price)} · ${fmtN(s.sold[p])} đơn/tháng</div><div>LN hiện tại: <b>${fmtM(r.base)}</b>/tháng · tồn kho ${fmtN(s.stock)}</div></div>
  </div>
  ${hasChange(p) ? `<div class="hint warn" style="margin-top:16px">${ic('alert-triangle')}<span>${PLATFORMS[p].name} thay đổi phí từ <b>${POLICIES[p].effective}</b>: tổng % phí ${pct(feePct(p, s.ind, 'cur'))} → <b>${pct(feePct(p, s.ind, 'next'))}</b>${feeFixed(p, 'next') !== feeFixed(p, 'cur') ? `, phí cố định ${fmt(feeFixed(p, 'cur'))} → ${fmt(feeFixed(p, 'next'))}/đơn` : ''}.</span></div>` : `<div class="hint" style="margin-top:16px">${ic('info')}<span>${PLATFORMS[p].name} chưa có thay đổi chính sách – mô phỏng dùng biểu phí hiện tại.</span></div>`}
  </section>
  <div class="grid g3">${r.sc.slice(0, 4).map(card).join('')}</div>
  <div class="grid g2" style="align-items:start">
    <section class="card"><div class="card-h"><div class="title">${ic('sliders-horizontal')}<h2>What-if tùy chỉnh</h2></div><button class="btn btn-ghost btn-sm" onclick="ui.wi={price:0,voucher:0,ads:0,fee:0};rerender()">Đặt lại</button></div>
      <div class="stack">${[['price', 'Thay đổi giá bán', -20, 20, '%'], ['voucher', 'Thay đổi voucher', -100, 100, '%'], ['ads', 'Thay đổi ngân sách quảng cáo', -100, 100, '%'], ['fee', 'Phí sàn tăng thêm (giả định)', 0, 5, ' điểm %']].map(([k, l, mn, mx, u]) => `
        <div class="field"><div class="row between"><label for="wi-${k}">${l}</label><b class="small">${ui.wi[k] > 0 ? '+' : ''}${ui.wi[k]}${u}</b></div><input id="wi-${k}" type="range" min="${mn}" max="${mx}" step="${k === 'fee' ? 0.5 : 5}" value="${ui.wi[k]}" onchange="A.wi('${k}',this.value)"></div>`).join('')}</div>
    </section>
    ${card(r.sc[4])}
  </div>
  <section class="card"><div class="card-h"><div class="title">${ic('bar-chart-big')}<h2>So sánh lợi nhuận các kịch bản</h2></div></div><div class="chart-box sm"><canvas id="c-sim"></canvas></div></section>
  ${pick ? `<section class="ai-box"><div class="ai-h">${ic('route')} Bạn đã chọn: ${pick.name} – các bước tiếp theo</div>
    <ul class="small">${NEXT_STEPS[pick.key].map(x => `<li>${x}</li>`).join('')}</ul>
    <div class="row wrap" style="margin-top:14px"><button class="btn btn-primary" onclick="A.addRec()">${ic('plus')} Thêm vào đề xuất</button><a class="btn btn-ghost" href="#/allocate">Xem phân bổ đa sàn</a></div>
    <p class="xs muted" style="margin-top:10px">AI chỉ hỗ trợ ra quyết định; bạn tự thực hiện thay đổi trên gian hàng.</p></section>`
    : `<div class="hint">${ic('mouse-pointer-click')}<span>Chọn một kịch bản để xem các bước tiếp theo và đưa vào đề xuất.</span></div>`}`;
};
AFTER.simulate = () => {
  const s = skuBy(ui.simSku), r = simulate(s, ui.simPlat, ui.elastic);
  mkChart('c-sim', { type: 'bar', data: { labels: r.sc.map(x => x.key === 5 ? 'What-if' : 'KB' + x.key + ': ' + x.name), datasets: [{ label: 'Lợi nhuận/tháng (tr)', data: r.sc.map(x => +(x.profit / 1e6).toFixed(2)), backgroundColor: r.sc.map(x => x === r.best ? '#10b981' : x.key === ui.simPick ? '#6d28d9' : '#c4b5fd'), borderRadius: 8 }, { type: 'line', label: 'Hiện tại', data: r.sc.map(() => +(r.base / 1e6).toFixed(2)), borderColor: '#94a3b8', borderDash: [6, 4], pointRadius: 0 }] }, options: baseOpts });
};

// ---------- Allocate (B12) ----------
VIEWS.allocate = () => {
  const a = allocate();
  const pLines = PKEYS.map(p => ({ p, ads: ui.adsBudget * a.pShare[p], promo: ui.promoBudget * a.pShare[p], stock: sum(a.rows.map(r => r.s.stock * r.share[p])), profit: a.pScore[p] }));
  const totalOrders = sum(SKUS.map(s => sum(PKEYS.map(p => s.sold[p])))) / 30;
  return `<section class="card"><div class="card-h"><div class="title">${ic('settings-2')}<h2>Giới hạn & mục tiêu</h2></div><span class="badge">Mục tiêu: tối đa LN toàn gian hàng</span></div>
    <div class="grid g3">
      <div class="field"><label for="ab">Ngân sách quảng cáo/tháng</label><input class="input" id="ab" type="number" step="1000000" value="${ui.adsBudget}" onchange="A.setNum('adsBudget',this.value)"></div>
      <div class="field"><label for="pb">Ngân sách khuyến mãi/tháng</label><input class="input" id="pb" type="number" step="1000000" value="${ui.promoBudget}" onchange="A.setNum('promoBudget',this.value)"></div>
      <div class="field"><label for="cap">Năng lực xử lý đơn/ngày</label><input class="input" id="cap" type="number" step="10" value="${ui.capacity}" onchange="A.setNum('capacity',this.value)"></div>
    </div>
    ${totalOrders > ui.capacity ? `<div class="hint bad" style="margin-top:16px">${ic('alert-octagon')}<span>Dự kiến ~${fmtN(totalOrders)} đơn/ngày, vượt năng lực ${fmtN(ui.capacity)} đơn/ngày. Cần tăng nhân sự kho hoặc giảm phân bổ cho SKU lợi nhuận thấp.</span></div>` : `<div class="hint ok" style="margin-top:16px">${ic('check-circle-2')}<span>Dự kiến ~${fmtN(totalOrders)} đơn/ngày, trong giới hạn năng lực vận hành.</span></div>`}
  </section>
  <div class="grid g3">${pLines.map(x => `<div class="card stack-sm"><div class="row between">${plat(x.p)}<span class="badge">${pct(a.pShare[x.p], 0)} trọng số</span></div>
    <div class="k-val" style="font-size:22px;font-weight:700">${fmtM(x.profit)}<span class="small muted" style="font-weight:500"> LN dự kiến/tháng</span></div>
    <div class="small row between"><span class="muted">Ngân sách QC</span><b>${fmtM(x.ads)}</b></div>
    <div class="small row between"><span class="muted">Ngân sách KM</span><b>${fmtM(x.promo)}</b></div>
    <div class="small row between"><span class="muted">Tồn kho phân bổ</span><b>${fmtN(x.stock)} sp</b></div></div>`).join('')}</div>
  <section class="card"><div class="card-h"><div class="title">${ic('git-fork')}<h2>Đề xuất phân bổ theo SKU</h2></div><div class="row small">${PKEYS.map(p => plat(p)).join('')}</div></div>
    <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn ưu tiên</th><th style="min-width:220px">Phân bổ tồn kho</th><th class="num">Shopee</th><th class="num">TikTok</th><th class="num">Lazada</th><th>Ghi chú</th></tr>
    ${a.rows.map(r => `<tr><td><div class="bold small">${r.s.name}</div><div class="xs muted">${r.s.sku} · tồn ${fmtN(r.s.stock)}</div></td><td>${r.tot > 1 ? plat(r.top) : '<span class="badge bad">Không sàn nào có lãi</span>'}</td>
      <td><div class="stackbar">${PKEYS.map(p => `<i style="width:${r.share[p] * 100}%;background:${PLATFORMS[p].color}" title="${PLATFORMS[p].name} ${pct(r.share[p], 0)}"></i>`).join('')}</div></td>
      ${PKEYS.map(p => `<td class="num">${fmtN(r.s.stock * r.share[p])}</td>`).join('')}
      <td class="xs">${PKEYS.filter(p => unitProfit(r.s, p, 'next') <= 0).map(p => `<span class="badge bad">Dừng đẩy ${PLATFORMS[p].short}</span>`).join(' ') || '<span class="muted">—</span>'}</td></tr>`).join('')}
    </table></div>
    <p class="xs muted" style="margin-top:12px">Phương pháp MVP: phân bổ theo trọng số (LN/đơn sau chính sách mới × sản lượng). Giai đoạn 2: bài toán tối ưu có ràng buộc tồn kho, ngân sách và năng lực vận hành.</p></section>`;
};

// ---------- Alerts (B8) ----------
VIEWS.alerts = () => {
  const list = notifications();
  return `<section class="card"><div class="card-h"><div class="title">${ic('bell')}<h2>Thông báo (${list.length})</h2></div><button class="btn btn-ghost btn-sm" onclick="A.readAll()">${ic('check-check')} Đánh dấu đã đọc tất cả</button></div>
  <div class="stack-sm">${list.map(n => { const un = S.read.indexOf(n.id) < 0; const pol = n.type === 'policy'; return `<div class="notif ${un ? 'unread' : ''}">
    <span class="ico" style="background:${pol ? 'var(--warn-bg)' : 'var(--bad-bg)'};color:${pol ? 'var(--warn)' : 'var(--bad)'}">${ic(pol ? 'file-warning' : 'trending-down')}</span>
    <div style="flex:1;min-width:0"><div class="row between wrap"><b class="small">${n.title}</b><span class="xs muted">${n.time}</span></div><p class="small muted" style="margin-top:2px">${n.body}</p>
      <div class="row wrap" style="margin-top:10px">${pol ? `<span class="badge warn">Yêu cầu cập nhật</span><button class="btn btn-primary btn-sm" onclick="A.openNotif('${n.id}')">Xem tác động SKU</button>` : `<span class="badge bad">Rủi ro lợi nhuận</span><button class="btn btn-primary btn-sm" onclick="A.openNotif('${n.id}','${n.sku}','${n.plat}')">Mô phỏng phương án</button>`}${un ? '<span class="badge">Mới</span>' : ''}</div></div></div>`; }).join('')}</div></section>`;
};

// ---------- Report (B13, B14) ----------
function aiRecs() {
  const rows = impactRows().filter(r => r.delta < 0).sort((a, b) => a.monthly - b.monthly).slice(0, 5);
  return rows.map(r => {
    const sim = simulate(r.s, r.p, -1.3), b = sim.best;
    return { id: 'R-' + r.s.sku + '-' + r.p, sku: r.s.sku, name: r.s.name, plat: r.p, scn: b.name, text: b.desc, gain: b.profit - sim.sc[0].profit, profit: b.profit };
  });
}
VIEWS.report = () => {
  const tabs = `<div class="tabs"><button class="${ui.reportTab === 'recs' ? 'on' : ''}" onclick="A.set('reportTab','recs')">Báo cáo & đề xuất</button><button class="${ui.reportTab === 'track' ? 'on' : ''}" onclick="A.set('reportTab','track')">Theo dõi hiệu quả</button></div>`;
  if (ui.reportTab === 'track') {
    const done = TRACKING.actual.filter(x => x != null);
    const mape = sum(done.map((x, i) => Math.abs(x - TRACKING.forecast[i]) / x)) / done.length;
    return `${tabs}<div class="grid g4">
      ${kpi('target', 'Độ chính xác dự báo', pct(1 - mape), '<span class="muted">1 − MAPE, 5 tuần</span>', 'ok')}
      ${kpi('piggy-bank', 'LN thực tế (5 tuần)', sum(done) + ' tr', `<span class="muted">Dự báo ${sum(TRACKING.forecast.slice(0, done.length))} tr</span>`)}
      ${kpi('check-circle-2', 'Đề xuất đã áp dụng', Object.keys(S.recs).filter(k => S.recs[k] === 'ok').length + S.custom.length, '<span class="muted">đang được theo dõi</span>')}
      ${kpi('alert-triangle', 'SKU giảm hiệu quả', 1, '<span class="muted">Váy hoa midi trên Lazada</span>', 'warn')}
    </div>
    <section class="card"><div class="card-h"><div class="title">${ic('activity')}<h2>Lợi nhuận thực tế vs dự báo</h2></div><span class="small muted">triệu đồng/tuần</span></div><div class="chart-box"><canvas id="c-track"></canvas></div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('table-2')}<h2>Hiệu quả theo SKU</h2></div></div><div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Chiến lược</th><th class="num">LN dự báo</th><th class="num">LN thực tế</th><th class="num">Chênh lệch</th><th>Đánh giá</th></tr>
      ${SKUS.slice(0, 6).map((s, i) => { const f = sum(PKEYS.map(p => unitProfit(s, p, 'next') * s.sold[p])) / 1e6, act = f * [1.04, 0.97, 1.08, 0.92, 1.01, 0.85][i], d = act - f; return `<tr><td><div class="bold small">${s.name}</div><div class="xs muted">${s.sku}</div></td><td class="small">${['Flash Sale trước hiệu lực', 'Tăng giá bù phí', 'Tối ưu KM/QC', 'Giữ nguyên giá', 'Tối ưu KM/QC', 'Tăng giá bù phí'][i]}</td><td class="num">${f.toFixed(1)} tr</td><td class="num">${act.toFixed(1)} tr</td><td class="num ${d < 0 ? 'neg' : 'pos'}">${d > 0 ? '+' : ''}${d.toFixed(1)} tr</td><td>${Math.abs(d / f) < 0.05 ? '<span class="badge ok">Đúng dự báo</span>' : d > 0 ? '<span class="badge ok">Vượt dự báo</span>' : '<span class="badge warn">Cần xem lại</span>'}</td></tr>`; }).join('')}
    </table></div><p class="xs muted" style="margin-top:12px">Dữ liệu thực tế mới được đưa ngược vào Baseline để cải thiện dự báo các lần sau.</p></section>`;
  }
  const recs = aiRecs(), c = totals('cur'), n = totals('next');
  const gain = sum(recs.map(r => r.gain));
  const st = id => S.recs[id];
  const recRow = r => `<div class="notif"><span class="ico" style="background:var(--p-100);color:var(--p)">${ic('lightbulb')}</span>
    <div style="flex:1;min-width:0"><div class="row between wrap"><b class="small">${r.name} · ${plat(r.plat)}</b><span class="badge ok">+${fmtM(r.gain)}/tháng</span></div>
    <p class="small" style="margin-top:4px"><b>${r.scn}:</b> ${r.text}</p>
    <div class="row wrap" style="margin-top:10px">${st(r.id) ? `<span class="badge ${st(r.id) === 'ok' ? 'ok' : 'grey'}">${st(r.id) === 'ok' ? 'Đã chấp nhận' : 'Đã từ chối'}</span><button class="btn btn-ghost btn-sm" onclick="delete S.recs['${r.id}'];save();rerender()">Hoàn tác</button>`
    : `<button class="btn btn-ok btn-sm" onclick="A.rec('${r.id}','ok')">${ic('check')} Chấp nhận</button><button class="btn btn-danger btn-sm" onclick="A.rec('${r.id}','no')">${ic('x')} Từ chối</button><button class="btn btn-ghost btn-sm" onclick="A.simFor('${r.sku}','${r.plat}')">${ic('pencil')} Điều chỉnh</button>`}</div></div></div>`;
  return `${tabs}
  <div class="grid g4">
    ${kpi('file-warning', 'Chính sách thay đổi', POLICY_DOCS.filter(d => d.status === 'upcoming').length, '<span class="muted">Shopee 2 · TikTok 1</span>', 'warn')}
    ${kpi('trending-down', 'LN giảm nếu không làm gì', fmtM(c.profit - n.profit), '<span class="muted">mỗi tháng</span>', 'bad')}
    ${kpi('trending-up', 'LN phục hồi nhờ đề xuất', fmtM(gain), '<span class="muted">top 5 SKU ảnh hưởng nhất</span>', 'ok')}
    ${kpi('clipboard-check', 'Đã xử lý', `${Object.keys(S.recs).length}/${recs.length}`, '<span class="muted">đề xuất AI</span>')}
  </div>
  <section class="ai-box"><div class="ai-h">${ic('sparkles')} Tóm tắt báo cáo</div><ul class="small">
    <li>Shopee tăng phí cố định (Mỹ phẩm 13%, Thời trang 12%) và thêm 3.000đ/đơn từ 01/12/2026; TikTok Shop tăng phí thanh toán lên 5% từ 15/12/2026.</li>
    <li>${new Set(impactRows().filter(r => r.delta < 0).map(r => r.s.sku)).size} SKU bị ảnh hưởng; giữ nguyên chiến lược sẽ làm LN giảm ${pct((c.profit - n.profit) / c.profit)}.</li>
    <li>Áp dụng các đề xuất dưới đây giúp phục hồi khoảng ${fmtM(gain)}/tháng. Xem thêm <a href="#/allocate">phân bổ đa sàn</a>.</li></ul></section>
  <section class="card"><div class="card-h"><div class="title">${ic('list-todo')}<h2>Đề xuất của AI</h2></div><span class="small muted">Bạn là người quyết định cuối cùng</span></div><div class="stack-sm">${recs.map(recRow).join('')}</div></section>
  ${S.custom.length ? `<section class="card"><div class="card-h"><div class="title">${ic('user-check')}<h2>Đề xuất bạn đã chọn từ mô phỏng</h2></div></div><div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Sàn</th><th>Kịch bản</th><th class="num">Giá</th><th class="num">LN/tháng</th><th class="num">So với hiện tại</th><th></th></tr>
    ${S.custom.map((x, i) => `<tr><td class="bold small">${x.sku}</td><td>${plat(x.plat)}</td><td class="small">${x.scn}</td><td class="num">${fmt(x.price)}</td><td class="num">${fmtM(x.profit)}</td><td class="num ${x.vs < 0 ? 'neg' : 'pos'}">${fmtM(x.vs)}</td><td><button class="icon-btn" aria-label="Xóa" onclick="S.custom.splice(${i},1);save();rerender()">${ic('trash-2')}</button></td></tr>`).join('')}</table></div></section>` : ''}`;
};
AFTER.report = () => {
  if (ui.reportTab !== 'track') return;
  mkChart('c-track', { type: 'line', data: { labels: TRACKING.weeks, datasets: [{ label: 'Dự báo', data: TRACKING.forecast, borderColor: '#c4b5fd', borderDash: [6, 4], tension: .3 }, { label: 'Thực tế', data: TRACKING.actual, borderColor: '#6d28d9', backgroundColor: 'rgba(109,40,217,.08)', fill: true, tension: .3 }] }, options: Object.assign({}, baseOpts, { scales: { x: { grid: { display: false } }, y: { grid: { color: '#f1f0f7' } } } }) });
};

// ---------- Assistant ----------
function answer(q) {
  const t = q.toLowerCase();
  const rows = impactRows();
  if (/lỗ|thua/.test(t)) {
    const l = rows.filter(r => r.b.profit < 0);
    return l.length ? 'Sau chính sách mới, các cặp SKU–sàn sẽ lỗ:\n' + l.map(r => `• ${r.s.name} trên ${PLATFORMS[r.p].name}: ${fmt(r.b.profit)}/đơn`).join('\n') + '\nGợi ý: mở “Mô phỏng chiến lược” để thử tăng giá hoặc giảm voucher.' : 'Hiện không có SKU nào lỗ sau chính sách mới.';
  }
  if (/shopee|phí/.test(t) && !/sàn nào/.test(t)) return `Shopee thay đổi từ ${POLICIES.SHO.effective}:\n• Phí cố định Mỹ phẩm 10% → 13%, Thời trang 10% → 12%\n• Thêm phí hạ tầng 3.000đ/đơn\nTikTok Shop: phí thanh toán 4% → 5% từ ${POLICIES.TTK.effective}.\nLazada: chưa có thay đổi.`;
  if (/sàn nào|nên bán|ưu tiên/.test(t)) {
    const a = allocate(); const top = PKEYS.slice().sort((x, y) => a.pScore[y] - a.pScore[x]);
    return `Theo lợi nhuận dự kiến sau chính sách mới, thứ tự ưu tiên: ${top.map(p => PLATFORMS[p].name + ' (' + pct(a.pShare[p], 0) + ')').join(' → ')}.\nChi tiết từng SKU xem ở “Phân bổ đa sàn”.`;
  }
  if (/lợi nhuận|tổng/.test(t)) { const c = totals('cur'), n = totals('next'); return `Lợi nhuận tháng hiện tại: ${fmtM(c.profit)} (biên ${pct(c.profit / c.rev)}).\nNếu giữ nguyên chiến lược sau chính sách mới: ${fmtM(n.profit)} (giảm ${fmtM(c.profit - n.profit)}).`; }
  const s = SKUS.find(x => t.indexOf(x.sku.toLowerCase()) >= 0 || t.indexOf(x.name.toLowerCase().split(' ').slice(0, 2).join(' ')) >= 0);
  if (s) { const r = simulate(s, 'SHO', -1.3); return `${s.name} (${s.sku}) trên Shopee: LN/đơn ${fmt(unitProfit(s, 'SHO', 'cur'))} → ${fmt(unitProfit(s, 'SHO', 'next'))}.\nPhương án tốt nhất: ${r.best.name} – LN dự kiến ${fmtM(r.best.profit)}/tháng.`; }
  return 'Mình có thể trả lời về: thay đổi phí của từng sàn, SKU nào sẽ lỗ, nên ưu tiên bán sàn nào, tổng lợi nhuận, hoặc một sản phẩm cụ thể (VD: “Serum Vitamin C”).\nLưu ý: số liệu là dữ liệu mô phỏng.';
}
VIEWS.assistant = () => {
  const msgs = [{ me: false, text: `Xin chào ${S.user.name.split(' ').pop()}! Mình là trợ lý AI của Platform-Shock. Hỏi mình về chính sách, chi phí, lợi nhuận hoặc đề xuất nhé.` }].concat(S.chat);
  return `<section class="card chat"><div class="msgs" id="msgs">${msgs.map(m => `<div class="msg ${m.me ? 'me' : 'ai'}">${esc(m.text)}</div>`).join('')}</div>
    <div class="chips" style="margin-top:12px">${['Shopee thay đổi phí gì?', 'SKU nào sẽ bị lỗ?', 'Nên ưu tiên bán sàn nào?', 'Tổng lợi nhuận thay đổi ra sao?', 'Serum Vitamin C nên làm gì?'].map(x => `<button onclick="A.ask('${x}')">${x}</button>`).join('')}</div>
    <form class="composer" onsubmit="event.preventDefault();A.ask()"><input class="input" id="q" placeholder="Nhập câu hỏi…" autocomplete="off" aria-label="Câu hỏi"><button class="btn btn-primary" aria-label="Gửi">${ic('send')}</button>${S.chat.length ? `<button type="button" class="btn btn-ghost" onclick="A.clearChat()" aria-label="Xóa hội thoại">${ic('rotate-ccw')}</button>` : ''}</form></section>`;
};
AFTER.assistant = () => { const m = $('#msgs'); if (m) m.scrollTop = m.scrollHeight; const q = $('#q'); if (q) q.focus(); };

// ---------- History ----------
VIEWS.history = () => {
  const tabs = `<div class="tabs"><button class="${ui.histTab === 'policy' ? 'on' : ''}" onclick="A.set('histTab','policy')">Lịch sử chính sách</button><button class="${ui.histTab === 'act' ? 'on' : ''}" onclick="A.set('histTab','act')">Hoạt động tài khoản</button></div>`;
  if (ui.histTab === 'act') return `${tabs}<section class="card">${S.activity.length ? `<div class="timeline">${S.activity.map(a => `<div class="tl"><span class="dot">${ic('circle-dot')}</span><div><div class="small bold">${esc(a.text)}</div><div class="xs muted">${a.t}</div></div></div>`).join('')}</div>` : '<div class="empty">Chưa có hoạt động</div>'}</section>`;
  const order = d => d.effective.split('/').reverse().join('');
  const docs = POLICY_DOCS.slice().sort((a, b) => order(b) > order(a) ? 1 : -1);
  return `${tabs}<section class="card"><div class="timeline">${docs.map(d => `<div class="tl"><span class="dot" style="background:${PLATFORMS[d.plat].color}1a;color:${PLATFORMS[d.plat].color}">${ic('file-text')}</span>
    <div style="flex:1"><div class="row wrap"><b class="small">${d.title}</b>${plat(d.plat)}<span class="badge ${d.status === 'upcoming' ? 'warn' : d.status === 'active' ? 'ok' : 'grey'}">${d.status === 'upcoming' ? 'Sắp hiệu lực' : d.status === 'active' ? 'Đang hiệu lực' : 'Đã thay thế'}</span></div>
    <div class="small muted">${d.group} · ${d.change} · hiệu lực ${d.effective}</div></div></div>`).join('')}</div></section>`;
};

// ---------- Onboarding step 5 animation ----------
AFTER.onboarding = () => {
  if (!$('#fin')) return;
  const steps = ['Đọc dữ liệu & chuẩn hóa giữa các sàn', 'Tính doanh thu, chi phí, lợi nhuận từng SKU', 'Đánh giá hiệu quả quảng cáo & khuyến mãi', 'Phân tích tốc độ tiêu thụ & tồn kho', 'Tạo Baseline để so sánh khi chính sách thay đổi'];
  let i = 0;
  const tick = () => {
    if (!$('#fin-steps')) return;
    $('#fin-steps').innerHTML = steps.map((s, k) => `<div class="row">${k < i ? '<span class="pos">✓</span>' : k === i ? '<span class="muted">…</span>' : '<span class="muted">○</span>'}<span class="${k < i ? '' : 'muted'}">${s}</span></div>`).join('');
    $('#bar').style.width = (i / steps.length * 100) + '%';
    if (i++ < steps.length) setTimeout(tick, 550); else $('#fin-btn').hidden = false;
  };
  tick();
};

route();
