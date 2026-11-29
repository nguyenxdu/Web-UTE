/* PLATFORM-SHOCK AI – Role System Admin (4 trang) + trang Yêu cầu hỗ trợ của người dùng. Dùng helper của app.js. */
'use strict';

ADMIN_NAV.push(
  ['admin', 'layout-dashboard', 'Dashboard Admin'],
  ['admin-policies', 'file-stack', 'Quản lý chính sách'],
  ['admin-companies', 'building', 'Người dùng & doanh nghiệp'],
  ['admin-logs', 'scroll-text', 'Nhật ký hoạt động'],
);
NAV.push(['support', 'life-buoy', 'Yêu cầu hỗ trợ']);
Object.assign(TITLES, {
  admin: ['Dashboard Admin', 'Tổng quan vận hành PLATFORM-SHOCK AI: chính sách, doanh nghiệp, yêu cầu hỗ trợ và cảnh báo dữ liệu'],
  'admin-policies': ['Quản lý chính sách', 'Tải tài liệu → AI phân tích & đối chiếu → Admin xác minh → công bố'],
  'admin-companies': ['Quản lý người dùng & doanh nghiệp', 'Tài khoản doanh nghiệp, trạng thái, gói dịch vụ và yêu cầu hỗ trợ'],
  'admin-logs': ['Nhật ký hoạt động', 'Lịch sử thao tác quản trị – người thực hiện, thời gian, dữ liệu trước/sau thay đổi'],
  support: ['Yêu cầu hỗ trợ', 'Gửi vấn đề hoặc đề xuất tới đội ngũ PLATFORM-SHOCK AI và theo dõi phản hồi'],
});
Object.assign(ui, {
  apPlat: '', apGroup: '', apStatus: '', apFrom: '', apTo: '', apQ: '',
  acQ: '', acStatus: '', acPlan: '', acFrom: '', acTo: '', acTab: 'companies', asStatus: '', asCat: '',
  alActor: '', alAction: '', alModule: '', alStatus: '', alFrom: '', alTo: '',
});

const ADM_ST = { pending: ['warn', 'Chờ xác minh'], upcoming: ['', 'Sắp có hiệu lực'], active: ['ok', 'Đang hiện hành'], expired: ['grey', 'Hết hiệu lực'], rejected: ['bad', 'Đã từ chối'] };
const admSt = s => `<span class="badge ${(ADM_ST[s] || ['grey', s])[0]}">${(ADM_ST[s] || ['grey', s])[1]}</span>`;
const RESULT_TONE = { 'Tăng': 'bad', 'Giảm': 'ok', 'Không đổi': 'grey', 'Thay đổi': 'warn', 'Mới': '', 'Chưa xác định': 'grey', 'Chưa đủ dữ liệu': 'warn' };
const SUP_ST = { new: ['bad', 'Mới'], processing: ['warn', 'Đang xử lý'], forwarded: ['', 'Đã chuyển bộ phận'], resolved: ['ok', 'Đã giải quyết'], closed: ['grey', 'Đã đóng'] };
const supSt = s => `<span class="badge ${(SUP_ST[s] || ['grey', s])[0]}">${(SUP_ST[s] || ['grey', s])[1]}</span>`;
const SUP_CAT = { account: 'Tài khoản', data: 'Dữ liệu', calc: 'Tính toán', policy: 'Chính sách', feature: 'Tính năng' };
const MODULES = { auth: 'Đăng nhập', policy: 'Chính sách', company: 'Doanh nghiệp', support: 'Hỗ trợ', system: 'Hệ thống' };
const dt = iso => iso ? new Date(iso).toLocaleString('vi-VN') : '—';
const qs = o => new URLSearchParams(Object.entries(o).filter(([, v]) => v !== '' && v != null)).toString();
const valTxt = (feeType, v) => v == null ? '—' : feeType === 'fixed' ? fmt(v) + '/đơn' : pct(v);

// ======================= Trang 1 – Dashboard Admin =======================
LOAD.admin = async () => { D.ad = await api('/api/admin/dashboard'); };
VIEWS.admin = () => {
  const d = D.ad, k = d.kpi;
  return `<div class="grid g6">
    ${kpi('store', 'Tổng số sàn', k.platforms, '<span class="muted">Shopee · TikTok Shop · Lazada</span>')}
    ${kpi('files', 'Tổng chính sách', k.policies, '<span class="muted">đã tải lên & lưu trữ</span>')}
    ${kpi('file-clock', 'Chính sách cần cập nhật', k.needUpdate, '<span class="muted">chờ Admin xác minh</span>', 'warn')}
    ${kpi('calendar-clock', 'Thay đổi sắp hiệu lực', k.upcoming, '<span class="muted">đã công bố, chưa áp dụng</span>')}
    ${kpi('building-2', 'Tổng doanh nghiệp', k.companies, '<span class="muted">đã đăng ký</span>', 'ok')}
    ${kpi('life-buoy', 'Yêu cầu hỗ trợ', k.supportOpen, '<span class="muted">đang mở</span>', 'bad')}
  </div>
  <div class="grid g2" style="align-items:start">
    <section class="card"><div class="card-h"><div class="title">${ic('megaphone')}<h2>Chính sách vừa cập nhật</h2></div><a class="btn btn-ghost btn-sm" href="#/admin-policies">Quản lý ${ic('arrow-right')}</a></div>
      <div class="stack-sm">${d.recentlyPublished.map(p => `<div class="row between"><div><div class="small bold">${esc(p.name)}</div><div class="xs muted">${plat(p.platform)} · ${esc(p.group)} · công bố ${dt(p.publishedAt)}</div></div>${admSt(p.status)}</div>`).join('') || '<div class="empty">Chưa có</div>'}</div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('calendar-clock')}<h2>Chính sách sắp có hiệu lực</h2></div></div>
      <div class="stack-sm">${d.upcoming.map(p => `<div class="row between"><div><div class="small bold">${esc(p.name)}</div><div class="xs muted">${plat(p.platform)} · hiệu lực ${fdate(p.effective)}</div></div><span class="badge ${p.daysLeft <= 5 ? 'bad' : 'warn'}">Còn ${p.daysLeft} ngày</span></div>`).join('') || '<div class="empty">Không có</div>'}</div></section>
  </div>
  <div class="grid g3" style="align-items:start">
    <section class="card"><div class="card-h"><div class="title">${ic('alert-triangle')}<h2>Cảnh báo dữ liệu</h2></div></div>
      <div class="stack-sm">${d.dataAlerts.map(a => `<div class="hint ${a.level === 'bad' ? 'bad' : a.level === 'warn' ? 'warn' : ''}" style="padding:10px 12px">${ic(a.level === 'info' ? 'info' : 'alert-circle')}<span class="small">${esc(a.text)}${a.policyId ? ` <a href="javascript:void 0" onclick="A.apOpen(${a.policyId})">Xử lý</a>` : ''}</span></div>`).join('') || '<div class="empty">Dữ liệu ổn định</div>'}</div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('lightbulb')}<h2>Yêu cầu tính năng mới</h2></div><a class="btn btn-ghost btn-sm" href="#/admin-companies" onclick="ui.acTab='support'">Xem ${ic('arrow-right')}</a></div>
      <div class="stack-sm">${d.featureRequests.map(s => `<div><div class="small bold">${esc(s.title)}</div><div class="xs muted">${supSt(s.status)} · ${dt(s.createdAt)}</div></div>`).join('') || '<div class="empty">Không có đề xuất đang chờ</div>'}</div></section>
    <section class="card"><div class="card-h"><div class="title">${ic('history')}<h2>Hoạt động gần đây</h2></div><a class="btn btn-ghost btn-sm" href="#/admin-logs">Nhật ký ${ic('arrow-right')}</a></div>
      <div class="timeline">${d.recentActivity.map(l => `<div class="tl"><span class="dot">${ic('circle-dot')}</span><div><div class="small bold">${esc(l.action)} <span class="muted">· ${esc(l.target)}</span></div><div class="xs muted">${esc(l.actorName)} · ${dt(l.createdAt)}${l.status !== 'success' ? ' · <span class="neg">Thất bại</span>' : ''}</div></div></div>`).join('') || '<div class="empty">Chưa có hoạt động</div>'}</div></section>
  </div>`;
};

// ======================= Trang 2 – Quản lý chính sách =======================
LOAD['admin-policies'] = async () => {
  await ensureOpts();
  D.ap = await api('/api/admin/policies?' + qs({ platform: ui.apPlat, group: ui.apGroup, status: ui.apStatus, from: ui.apFrom, to: ui.apTo, q: ui.apQ }));
};
Object.assign(A, {
  apOpen: run(async id => {
    await ensureOpts();
    const p = await api('/api/admin/policies/' + id);
    ui.modal = { kind: 'adm-policy', title: `${p.code} · ${p.name}`, sub: `${pname(p.platform)} · ${p.group} · phiên bản ${p.version}`, data: p };
  }),
  apUploadOpen(prevId) {
    const prev = prevId ? ((D.ap && D.ap.items.find(x => x.id === prevId)) || (ui.modal && ui.modal.data.id === prevId ? ui.modal.data : null)) : null;
    A.openModal('adm-upload', prev ? `Cập nhật phiên bản mới – ${prev.code}` : 'Tải lên chính sách mới', 'AI đọc tài liệu, trích xuất mức phí & đối chiếu với chính sách hiện hành cùng sàn và nhóm.', { prevId: prevId || null, prev });
  },
  apUpload: run(async () => {
    const f = $('#apu-form'), d = ui.modal.data, form = new FormData();
    ['platform', 'group', 'name', 'announced', 'effective', 'sourceUrl', 'category', 'text'].forEach(k => { if (f[k] && f[k].value.trim()) form.append(k, f[k].value.trim()); });
    const file = f.file.files[0];
    if (file) form.append('file', file);
    if (!d.prevId && !f.name.value.trim()) throw new Error('Nhập tên tài liệu');
    if (!file && !f.text.value.trim()) throw new Error('Tải lên file chính sách hoặc dán nội dung văn bản');
    const p = await api(d.prevId ? `/api/admin/policies/${d.prevId}/version` : '/api/admin/policies', { method: 'POST', form });
    ui.modal = { kind: 'adm-policy', title: `${p.code} · ${p.name}`, sub: `${pname(p.platform)} · ${p.group} · phiên bản ${p.version}`, data: p };
    return 'AI đã phân tích tài liệu – hãy kiểm tra và xác minh trước khi công bố';
  }),
  apSave: run(async (mode) => {
    const p = ui.modal.data, f = $('#apd-form');
    const pctOrNum = v => v === '' ? null : (f.feeType.value === 'fixed' ? +v : +v / 100);
    const analysis = [...document.querySelectorAll('#apd-analysis tr[data-i]')].map(tr => ({
      item: tr.dataset.item, current: tr.querySelector('[name=cur]').value, new: tr.querySelector('[name=new]').value, result: tr.querySelector('[name=res]').value,
    }));
    const body = {
      name: f.name.value.trim(), effective: f.effective.value || null, announced: f.announced.value || null, sourceUrl: f.sourceUrl.value.trim(),
      category: f.category.value, text: f.text.value, clearFee: !f.feeType.value,
      feeType: f.feeType.value || null, oldValue: pctOrNum(f.oldValue.value), newValue: pctOrNum(f.newValue.value),
      analysis: mode === 'reanalyze' ? null : analysis,
    };
    await put('/api/admin/policies/' + p.id, body);
    if (mode === 'draft') await post(`/api/admin/policies/${p.id}/draft`);
    if (mode === 'publish') {
      const r = await post(`/api/admin/policies/${p.id}/publish`, { reason: f.reason.value.trim() || null });
      ui.modal = null;
      return `Đã công bố – cập nhật cho ${r.appliedCompanies} doanh nghiệp`;
    }
    ui.modal.data = await api('/api/admin/policies/' + p.id);
    return mode === 'draft' ? 'Đã lưu bản nháp' : 'AI đã phân tích lại theo thông tin mới';
  }),
  apReject: run(async () => {
    const p = ui.modal.data, reason = ($('#apd-form').reason.value || '').trim();
    if (!reason) throw new Error('Nhập lý do từ chối (VD: sai nguồn, tài liệu không hợp lệ)');
    await post(`/api/admin/policies/${p.id}/reject`, { reason }); ui.modal = null;
    return 'Đã từ chối tài liệu';
  }),
  apStatus: run(async (id, status) => {
    const reason = status === 'stopped' ? prompt('Lý do ngừng áp dụng?') : null;
    if (status === 'stopped' && reason === null) return;
    await post(`/api/admin/policies/${id}/status`, { status, reason });
    if (ui.modal && ui.modal.kind === 'adm-policy') ui.modal.data = await api('/api/admin/policies/' + id);
    return status === 'stopped' ? 'Đã ngừng áp dụng chính sách' : 'Đã khôi phục chính sách';
  }),
  async apFile(id, name) { try { download(await api(`/api/admin/policies/${id}/file`, { blob: true }), name || 'chinh-sach'); } catch (e) { toast(e.message); } },
});
VIEWS['admin-policies'] = () => {
  const d = D.ap;
  const sel = (id, k, label, opts) => `<div class="field"><label for="${id}">${label}</label><select class="input" id="${id}" onchange="A.set('${k}',this.value)"><option value="">Tất cả</option>${opts.map(([v, l]) => `<option value="${esc(v)}" ${ui[k] === v ? 'selected' : ''}>${esc(l)}</option>`).join('')}</select></div>`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('file-stack')}<div><h2>Danh sách chính sách (${d.items.length})</h2><p class="small muted">AI hỗ trợ trích xuất & đối chiếu – Admin là người xác minh cuối cùng trước khi công bố.</p></div></div>
      <button class="btn btn-primary btn-sm" onclick="A.apUploadOpen()">${ic('plus')} Tải lên chính sách mới</button></div>
    <div class="grid g6" style="margin-bottom:12px">
      ${sel('ap-plat', 'apPlat', 'Sàn thương mại điện tử', PKEYS.map(p => [p, pname(p)]))}
      ${sel('ap-group', 'apGroup', 'Nhóm chính sách', d.groups.map(g => [g, g]))}
      ${sel('ap-status', 'apStatus', 'Trạng thái', [['active', 'Đang hiện hành'], ['upcoming', 'Sắp có hiệu lực'], ['expired', 'Hết hiệu lực'], ['pending', 'Chờ xác minh'], ['rejected', 'Đã từ chối']])}
      <div class="field"><label for="ap-from">Cập nhật từ</label><input class="input" type="date" id="ap-from" value="${ui.apFrom}" onchange="A.set('apFrom',this.value)"></div>
      <div class="field"><label for="ap-to">đến</label><input class="input" type="date" id="ap-to" value="${ui.apTo}" onchange="A.set('apTo',this.value)"></div>
      <div class="field"><label for="ap-q">Tìm kiếm</label><input class="input" id="ap-q" placeholder="Mã / tên chính sách" value="${esc(ui.apQ)}" onchange="A.set('apQ',this.value)"></div>
    </div>
    <div class="table-wrap"><table class="t"><tr><th>STT</th><th>Tên chính sách</th><th>Sàn</th><th>Nhóm chính sách</th><th>Ngày hiệu lực</th><th>Trạng thái</th><th>Thao tác</th></tr>
    ${d.items.map((p, i) => `<tr><td class="muted">${String(i + 1).padStart(2, '0')}</td><td><div class="small bold">${esc(p.name)}</div><div class="xs muted">${esc(p.code)} · v${p.version} · cập nhật ${dt(p.updatedAt)}</div></td><td>${plat(p.platform)}</td><td class="small">${esc(p.group)}${p.category ? `<div class="xs muted">${esc(p.category)}</div>` : ''}</td>
      <td class="small nowrap">${fdate(p.effective)}</td><td>${admSt(p.status)}</td>
      <td class="nowrap"><button class="icon-btn" title="Xem chi tiết" aria-label="Xem chi tiết ${esc(p.code)}" onclick="A.apOpen(${p.id})">${ic('eye')}</button>
        <button class="icon-btn" title="Tải xuống file gốc" aria-label="Tải file ${esc(p.code)}" ${p.hasFile ? '' : 'disabled'} onclick="A.apFile(${p.id})">${ic('download')}</button>
        <button class="icon-btn" title="Cập nhật phiên bản mới" aria-label="Phiên bản mới ${esc(p.code)}" onclick="A.apUploadOpen(${p.id})">${ic('file-plus-2')}</button>
        <button class="icon-btn" title="Xem lịch sử thay đổi" aria-label="Lịch sử ${esc(p.code)}" onclick="A.apOpen(${p.id})">${ic('history')}</button>
        ${p.status === 'active' || p.status === 'upcoming' ? `<button class="icon-btn" title="Ngừng áp dụng" aria-label="Ngừng áp dụng ${esc(p.code)}" onclick="A.apStatus(${p.id},'stopped')">${ic('ban')}</button>` : ''}</td></tr>`).join('') || '<tr><td colspan="7" class="empty">Không có chính sách phù hợp</td></tr>'}
    </table></div></section>
  <section class="card"><div class="card-h"><div class="title">${ic('workflow')}<h2>Quy trình AI phân tích & đối chiếu</h2></div></div>
    <div class="steps6">${['Tải lên chính sách mới', 'AI đọc & phân tích tài liệu', 'Đối chiếu với phiên bản hiện hành', 'Hiển thị kết quả phân tích', 'Admin kiểm tra & xác nhận', 'Công bố lên PLATFORM-SHOCK AI'].map((s, i) => `<div><span class="c">${i + 1}</span><span class="small">${s}</span></div>`).join('')}</div></section>`;
};

MODALS['adm-upload'] = m => {
  const pv = m.data.prev;
  return `<form id="apu-form" class="stack" onsubmit="event.preventDefault();A.apUpload()">
    <div class="grid g2c">
      <div class="field"><label for="apu-plat">Sàn thương mại điện tử *</label><select class="input" id="apu-plat" name="platform">${PKEYS.map(p => `<option value="${p}" ${pv && pv.platform === p ? 'selected' : ''}>${pname(p)}</option>`).join('')}</select></div>
      <div class="field"><label for="apu-group">Nhóm chính sách *</label><select class="input" id="apu-group" name="group">${POLICY_GROUPS.map(g => `<option ${pv && pv.group === g ? 'selected' : ''}>${esc(g)}</option>`).join('')}</select></div></div>
    <div class="field"><label for="apu-name">Tên tài liệu *</label><input class="input" id="apu-name" name="name" value="${esc(pv ? pv.name : '')}" placeholder="Tên chính sách hoặc thông báo" autofocus></div>
    <div class="field"><label for="apu-file">File chính sách</label><input class="input" id="apu-file" name="file" type="file" accept=".pdf,.docx,.txt,.md" aria-label="File chính sách"><span class="xs muted">PDF, DOCX, TXT. Với PDF dạng ảnh/quét, hãy dán nội dung vào ô bên dưới để AI phân tích.</span></div>
    <div class="grid g3">
      <div class="field"><label for="apu-ann">Ngày công bố</label><input class="input" id="apu-ann" name="announced" type="date"></div>
      <div class="field"><label for="apu-eff">Ngày hiệu lực</label><input class="input" id="apu-eff" name="effective" type="date"></div>
      <div class="field"><label for="apu-cat">Danh mục áp dụng</label><select class="input" id="apu-cat" name="category"><option value="">Tự nhận diện / tất cả</option>${OPTS().categories.map(c => `<option>${esc(c)}</option>`).join('')}</select></div></div>
    <div class="field"><label for="apu-src">Nguồn tài liệu</label><input class="input" id="apu-src" name="sourceUrl" type="url" placeholder="Đường dẫn thông báo / tài liệu chính thức của sàn" value="${esc(pv && pv.sourceUrl || '')}"></div>
    <div class="field"><label for="apu-text">Nội dung văn bản (tùy chọn)</label><textarea class="input" id="apu-text" name="text" rows="3" placeholder="VD: Shopee điều chỉnh phí cố định ngành Mỹ phẩm từ 13% lên 15%, áp dụng từ ngày 01/03/2027."></textarea></div>
    <div class="row" style="justify-content:flex-end"><button type="button" class="btn btn-ghost" onclick="A.closeModal()">Hủy</button><button class="btn btn-primary">${ic('sparkles')} Tải lên & AI phân tích</button></div></form>`;
};

MODALS['adm-policy'] = m => {
  const p = m.data, draft = p.status === 'pending', dis = draft ? '' : 'disabled';
  const fv = v => v == null ? '' : p.feeType === 'fixed' ? v : +(v * 100).toFixed(4);
  return `<form id="apd-form" class="stack" onsubmit="event.preventDefault()">
    <div class="row wrap">${admSt(p.status)}<span class="xs muted">Tải lên bởi ${esc(p.createdBy)} · ${dt(p.createdAt)}${p.publishedAt ? ' · công bố ' + dt(p.publishedAt) : ''}${p.appliedCompanies ? ` · áp dụng cho ${p.appliedCompanies} doanh nghiệp` : ''}</span>
      ${p.hasFile ? `<button type="button" class="btn btn-ghost btn-sm" onclick="A.apFile(${p.id},${js(p.fileName)})">${ic('download')} ${esc(p.fileName)}</button>` : ''}</div>
    ${p.rejectReason ? `<div class="hint bad">${ic('x-circle')}<span>Đã từ chối: ${esc(p.rejectReason)}</span></div>` : ''}
    <h3>Kết quả AI phân tích ${p.insufficientData ? '<span class="badge warn">Chưa đủ dữ liệu để đối chiếu</span>' : ''} <span class="badge grey">Độ tin cậy ${pct(p.confidence, 0)}</span></h3>
    ${p.insufficientData ? `<div class="hint warn">${ic('alert-triangle')}<span>Chưa có chính sách cũ cùng sàn & nhóm để đối chiếu – hệ thống không tự kết luận. Admin cần xác minh với tài liệu gốc.</span></div>` : ''}
    <div class="table-wrap"><table class="t" id="apd-analysis"><tr><th>Nội dung</th><th>Chính sách hiện tại</th><th>Chính sách mới</th><th>Kết quả</th></tr>
      ${p.analysis.map((r, i) => `<tr data-i="${i}" data-item="${esc(r.item)}"><td class="small bold">${esc(r.item)}</td>
        <td>${draft ? `<input class="input input-sm" name="cur" value="${esc(r.current)}" aria-label="Hiện tại ${esc(r.item)}">` : `<input type="hidden" name="cur" value="${esc(r.current)}"><span class="small">${esc(r.current)}</span>`}</td>
        <td>${draft ? `<input class="input input-sm" name="new" value="${esc(r.new)}" aria-label="Mới ${esc(r.item)}">` : `<input type="hidden" name="new" value="${esc(r.new)}"><span class="small">${esc(r.new)}</span>`}</td>
        <td>${draft ? `<select class="input input-sm" name="res" aria-label="Kết quả ${esc(r.item)}">${Object.keys(RESULT_TONE).map(x => `<option ${x === r.result ? 'selected' : ''}>${x}</option>`).join('')}</select>` : `<input type="hidden" name="res" value="${esc(r.result)}"><span class="badge ${RESULT_TONE[r.result] || ''}">${esc(r.result)}</span>`}</td></tr>`).join('')}
    </table></div>
    <details ${draft ? 'open' : ''}><summary class="bold small" style="cursor:pointer">Thông tin trích xuất ${draft ? '(chỉnh sửa nếu chưa chính xác)' : ''}</summary>
      <div class="stack-sm" style="margin-top:10px">
        <div class="field"><label for="apd-name">Tên chính sách</label><input class="input" id="apd-name" name="name" value="${esc(p.name)}" ${dis}></div>
        <div class="grid g3">
          <div class="field"><label for="apd-fee">Loại phí</label><select class="input" id="apd-fee" name="feeType" ${dis}><option value="">Không phải thay đổi phí</option>${Object.entries(FEE_TYPES).map(([k, l]) => `<option value="${k}" ${p.feeType === k ? 'selected' : ''}>${esc(l)}</option>`).join('')}</select></div>
          <div class="field"><label for="apd-old">Mức cũ (% hoặc đ/đơn)</label><input class="input" id="apd-old" name="oldValue" type="number" step="any" min="0" value="${fv(p.oldValue)}" ${dis}></div>
          <div class="field"><label for="apd-new">Mức mới (% hoặc đ/đơn)</label><input class="input" id="apd-new" name="newValue" type="number" step="any" min="0" value="${fv(p.newValue)}" ${dis}></div>
          <div class="field"><label for="apd-cat">Danh mục áp dụng</label><select class="input" id="apd-cat" name="category" ${dis}><option value="">Tất cả ngành</option>${OPTS().categories.map(c => `<option ${p.category === c ? 'selected' : ''}>${esc(c)}</option>`).join('')}</select></div>
          <div class="field"><label for="apd-ann">Ngày công bố</label><input class="input" id="apd-ann" name="announced" type="date" value="${p.announced || ''}" ${dis}></div>
          <div class="field"><label for="apd-eff">Ngày hiệu lực</label><input class="input" id="apd-eff" name="effective" type="date" value="${p.effective || ''}" ${dis}></div></div>
        <div class="field"><label for="apd-src">Nguồn tài liệu</label><input class="input" id="apd-src" name="sourceUrl" value="${esc(p.sourceUrl || '')}" ${dis}></div>
        <div class="field"><label for="apd-text">Nội dung gốc được AI trích xuất</label><textarea class="input" id="apd-text" name="text" rows="4" ${dis}>${esc(p.text)}</textarea></div>
      </div></details>
    <details><summary class="bold small" style="cursor:pointer">Lịch sử thay đổi (${p.versions.length} phiên bản)</summary>
      <div class="table-wrap" style="margin-top:8px"><table class="t"><tr><th>Phiên bản</th><th>Mã</th><th>Hiệu lực</th><th>Trạng thái</th><th>Cập nhật</th></tr>
        ${p.versions.map(v => `<tr class="${v.id === p.id ? 'hl' : ''}"><td>v${v.version}</td><td class="small"><a href="javascript:void 0" onclick="A.apOpen(${v.id})">${esc(v.code)}</a></td><td class="small">${fdate(v.effective)}</td><td>${admSt(v.status)}</td><td class="xs muted">${dt(v.updatedAt)}</td></tr>`).join('')}</table></div>
      <div class="timeline" style="margin-top:10px">${p.history.map(l => `<div class="tl"><span class="dot">${ic('circle-dot')}</span><div><div class="small bold">${esc(l.action)}</div><div class="xs muted">${esc(l.actorName)} · ${dt(l.createdAt)}${l.reason ? ' · ' + esc(l.reason) : ''}</div></div></div>`).join('') || '<div class="xs muted">Chưa có nhật ký</div>'}</div></details>
    ${draft ? `<div class="field"><label for="apd-reason">Ghi chú xác minh / lý do từ chối</label><input class="input" id="apd-reason" name="reason" placeholder="VD: Đã đối chiếu văn bản gốc · hoặc: Sai nguồn"></div>
      <div class="hint">${ic('shield-check')}<span>AI chỉ hỗ trợ trích xuất và đối chiếu. Admin xác minh với tài liệu gốc trước khi công bố; công bố sẽ cập nhật biểu phí & thư viện chính sách của mọi doanh nghiệp.</span></div>
      <div class="row between wrap"><button type="button" class="btn btn-danger" onclick="A.apReject()">${ic('x')} Từ chối tài liệu</button>
        <div class="row wrap"><button type="button" class="btn btn-ghost" onclick="A.apSave('reanalyze')">${ic('sparkles')} AI phân tích lại</button><button type="button" class="btn btn-soft" onclick="A.apSave('draft')">${ic('save')} Xác nhận & lưu bản nháp</button><button type="button" class="btn btn-primary" onclick="A.apSave('publish')">${ic('send')} Công bố chính sách</button></div></div>`
      : `<div class="row wrap" style="justify-content:flex-end"><button type="button" class="btn btn-ghost" onclick="A.apUploadOpen(${p.id})">${ic('file-plus-2')} Cập nhật phiên bản mới</button>
        ${p.status === 'active' || p.status === 'upcoming' ? `<button type="button" class="btn btn-danger" onclick="A.apStatus(${p.id},'stopped')">${ic('ban')} Ngừng áp dụng</button>` : ''}
        ${p.status === 'expired' && p.publishedAt ? `<button type="button" class="btn btn-soft" onclick="A.apStatus(${p.id},'published')">${ic('rotate-ccw')} Khôi phục</button>` : ''}</div>`}
  </form>`;
};

// ======================= Trang 3 – Người dùng & doanh nghiệp + hỗ trợ =======================
LOAD['admin-companies'] = async () => {
  if (ui.acTab === 'support') D.as = await api('/api/admin/support?' + qs({ status: ui.asStatus, category: ui.asCat }));
  else D.ac = await api('/api/admin/companies?' + qs({ q: ui.acQ, status: ui.acStatus, plan: ui.acPlan, from: ui.acFrom, to: ui.acTo }));
};
Object.assign(A, {
  acOpen: run(async id => { const c = await api('/api/admin/companies/' + id); ui.modal = { kind: 'adm-company', title: `${c.code} · ${c.name}`, sub: 'Chi tiết doanh nghiệp', data: c }; }),
  acLock: run(async (id, locked) => {
    const reason = locked ? prompt('Lý do khóa tài khoản (bắt buộc)?') : prompt('Ghi chú mở khóa (tùy chọn)?') ;
    if (reason === null) return;
    await post(`/api/admin/companies/${id}/lock`, { locked, reason: reason || null });
    if (ui.modal && ui.modal.kind === 'adm-company') ui.modal.data = await api('/api/admin/companies/' + id);
    return locked ? 'Đã tạm khóa tài khoản doanh nghiệp' : 'Đã mở khóa tài khoản';
  }),
  acPlan: run(async id => {
    const f = $('#acp-form');
    await put(`/api/admin/companies/${id}/plan`, { plan: f.plan.value, expires: f.expires.value || null });
    ui.modal.data = await api('/api/admin/companies/' + id);
    return 'Đã cập nhật gói dịch vụ';
  }),
  asOpen(id) { const s = D.as.find(x => x.id === id); A.openModal('adm-support', `Yêu cầu #${s.id} · ${s.title}`, `${s.companyCode} · ${s.company} · ${s.categoryName}`, s); },
  asSave: run(async () => {
    const s = ui.modal.data, f = $('#asp-form');
    const body = { status: f.status.value, response: f.response.value.trim() || null, department: f.department.value.trim() || null };
    if (body.department === (s.department || null)) delete body.department;
    await put('/api/admin/support/' + s.id, body);
    ui.modal = null;
    return 'Đã cập nhật yêu cầu hỗ trợ';
  }),
});
VIEWS['admin-companies'] = () => {
  const tabs = `<div class="tabs"><button class="${ui.acTab === 'companies' ? 'on' : ''}" onclick="A.set('acTab','companies')">Danh sách doanh nghiệp</button><button class="${ui.acTab === 'support' ? 'on' : ''}" onclick="A.set('acTab','support')">Yêu cầu hỗ trợ</button></div>`;
  if (ui.acTab === 'support') {
    const list = D.as;
    return `${tabs}<section class="card"><div class="card-h"><div class="title">${ic('life-buoy')}<h2>Yêu cầu hỗ trợ (${list.length})</h2></div>
      <div class="row wrap"><select class="input input-sm" aria-label="Lọc trạng thái" onchange="A.set('asStatus',this.value)"><option value="">Tất cả trạng thái</option>${Object.entries(SUP_ST).map(([k, v]) => `<option value="${k}" ${ui.asStatus === k ? 'selected' : ''}>${v[1]}</option>`).join('')}</select>
        <select class="input input-sm" aria-label="Lọc nhóm" onchange="A.set('asCat',this.value)"><option value="">Tất cả nhóm</option>${Object.entries(SUP_CAT).map(([k, v]) => `<option value="${k}" ${ui.asCat === k ? 'selected' : ''}>${v}</option>`).join('')}</select></div></div>
      <div class="table-wrap"><table class="t"><tr><th>#</th><th>Doanh nghiệp</th><th>Nhóm</th><th>Nội dung</th><th>Trạng thái</th><th>Ngày gửi</th><th></th></tr>
      ${list.map(s => `<tr><td class="muted">${s.id}</td><td class="small"><b>${esc(s.companyCode)}</b> ${esc(s.company)}</td><td><span class="badge grey">${esc(s.categoryName)}</span></td><td><div class="small bold">${esc(s.title)}</div><div class="xs muted">${esc(s.content)}</div>${s.response ? `<div class="xs" style="margin-top:4px">↳ ${esc(s.response)}</div>` : ''}</td>
        <td>${supSt(s.status)}${s.department ? `<div class="xs muted">${esc(s.department)}</div>` : ''}</td><td class="xs muted nowrap">${dt(s.createdAt)}</td><td><button class="btn btn-soft btn-sm" aria-label="Xử lý yêu cầu ${s.id}" onclick="A.asOpen(${s.id})">Xử lý</button></td></tr>`).join('') || '<tr><td colspan="7" class="empty">Không có yêu cầu</td></tr>'}
      </table></div>
      <div class="table-wrap" style="margin-top:12px"><table class="t"><tr><th>Nhóm yêu cầu</th><th>Ví dụ</th></tr><tr><td>Tài khoản</td><td class="small">Không đăng nhập được, quên mật khẩu.</td></tr><tr><td>Dữ liệu</td><td class="small">Không tải được file, lỗi dữ liệu SKU.</td></tr><tr><td>Tính toán</td><td class="small">Kết quả tính phí không chính xác.</td></tr><tr><td>Chính sách</td><td class="small">Thông tin chính sách chưa được cập nhật.</td></tr><tr><td>Tính năng</td><td class="small">Đề xuất bổ sung chức năng mới.</td></tr></table></div>
      <p class="xs muted" style="margin-top:8px">Admin tiếp nhận, phản hồi, chuyển bộ phận phụ trách và cập nhật trạng thái; không mặc định có quyền sửa dữ liệu kinh doanh, file tải lên, SKU hay mật khẩu của người dùng.</p></section>`;
  }
  const list = D.ac;
  return `${tabs}<section class="card"><div class="card-h"><div class="title">${ic('building')}<h2>Danh sách doanh nghiệp (${list.length})</h2></div></div>
    <div class="grid g5" style="margin-bottom:12px">
      <div class="field"><label for="ac-q">Tìm theo tên doanh nghiệp hoặc email</label><input class="input" id="ac-q" value="${esc(ui.acQ)}" placeholder="VD: Công ty A, admin@a.com" onchange="A.set('acQ',this.value)"></div>
      <div class="field"><label for="ac-status">Trạng thái tài khoản</label><select class="input" id="ac-status" onchange="A.set('acStatus',this.value)"><option value="">Tất cả</option><option value="active" ${ui.acStatus === 'active' ? 'selected' : ''}>Hoạt động</option><option value="locked" ${ui.acStatus === 'locked' ? 'selected' : ''}>Tạm khóa</option></select></div>
      <div class="field"><label for="ac-plan">Gói dịch vụ</label><select class="input" id="ac-plan" onchange="A.set('acPlan',this.value)"><option value="">Tất cả</option>${['Free', 'Basic', 'Pro', 'Enterprise'].map(p => `<option ${ui.acPlan === p ? 'selected' : ''}>${p}</option>`).join('')}</select></div>
      <div class="field"><label for="ac-from">Đăng ký từ</label><input class="input" type="date" id="ac-from" value="${ui.acFrom}" onchange="A.set('acFrom',this.value)"></div>
      <div class="field"><label for="ac-to">đến</label><input class="input" type="date" id="ac-to" value="${ui.acTo}" onchange="A.set('acTo',this.value)"></div></div>
    <div class="table-wrap"><table class="t"><tr><th>Mã DN</th><th>Tên doanh nghiệp</th><th>Email đăng ký</th><th>Ngày tạo</th><th>Gói</th><th>Trạng thái</th><th>Thao tác</th></tr>
    ${list.map(c => `<tr><td class="bold">${esc(c.code)}</td><td class="small">${esc(c.name)}</td><td class="small">${esc(c.email)}</td><td class="small nowrap">${fdate(c.createdAt)}</td><td><span class="badge grey">${esc(c.plan)}</span>${c.planExpires ? `<div class="xs muted">đến ${fdate(c.planExpires)}</div>` : ''}</td>
      <td>${c.status === 'locked' ? '<span class="badge bad">Tạm khóa</span>' : '<span class="badge ok">Hoạt động</span>'}</td>
      <td class="nowrap"><button class="icon-btn" title="Xem chi tiết" aria-label="Chi tiết ${esc(c.code)}" onclick="A.acOpen(${c.id})">${ic('eye')}</button>
        <button class="icon-btn" title="${c.status === 'locked' ? 'Mở khóa' : 'Khóa'}" aria-label="${c.status === 'locked' ? 'Mở khóa' : 'Khóa'} ${esc(c.code)}" onclick="A.acLock(${c.id},${c.status !== 'locked'})">${ic(c.status === 'locked' ? 'lock-open' : 'lock')}</button></td></tr>`).join('') || '<tr><td colspan="7" class="empty">Không có doanh nghiệp phù hợp</td></tr>'}
    </table></div></section>`;
};
MODALS['adm-company'] = m => {
  const c = m.data;
  const row = (l, v) => `<div class="row between small" style="padding:6px 0;border-bottom:1px solid var(--line)"><span class="muted">${l}</span><b style="text-align:right">${v}</b></div>`;
  return `<div class="stack">
    <div class="grid g2c"><div>${row('Mã doanh nghiệp', esc(c.code))}${row('Tên doanh nghiệp', esc(c.name))}${row('Loại hình', esc(c.businessType || '—'))}${row('Mã số thuế', esc(c.taxCode || '—'))}${row('Người đại diện', esc(c.representative || '—'))}</div>
      <div>${row('Email đăng ký', esc(c.email || '—'))}${row('SĐT / email liên hệ', esc([c.phone, c.contactEmail].filter(Boolean).join(' · ') || '—'))}${row('Ngày tạo tài khoản', dt(c.createdAt))}${row('Số người dùng · gian hàng', `${c.userCount} · ${c.shopCount}`)}${row('Trạng thái', c.status === 'locked' ? '<span class="badge bad">Tạm khóa</span>' : '<span class="badge ok">Hoạt động</span>')}</div></div>
    <form id="acp-form" class="card flat row wrap" style="align-items:end" onsubmit="event.preventDefault();A.acPlan(${c.id})"><div class="field"><label for="acp-plan">Gói dịch vụ</label><select class="input" id="acp-plan" name="plan">${['Free', 'Basic', 'Pro', 'Enterprise'].map(p => `<option ${c.plan === p ? 'selected' : ''}>${p}</option>`).join('')}</select></div>
      <div class="field"><label for="acp-exp">Thời hạn sử dụng</label><input class="input" id="acp-exp" name="expires" type="date" value="${c.planExpires || ''}"></div><button class="btn btn-primary btn-sm">${ic('save')} Lưu gói</button>
      <button type="button" class="btn ${c.status === 'locked' ? 'btn-ok' : 'btn-danger'} btn-sm" onclick="A.acLock(${c.id},${c.status !== 'locked'})">${ic(c.status === 'locked' ? 'lock-open' : 'lock')} ${c.status === 'locked' ? 'Mở khóa tài khoản' : 'Khóa tài khoản'}</button></form>
    <div><h3>Lịch sử yêu cầu hỗ trợ (${c.support.length})</h3><div class="stack-sm" style="margin-top:8px">${c.support.map(s => `<div class="small"><b>${esc(s.title)}</b> ${supSt(s.status)} <span class="xs muted">${esc(s.categoryName)} · ${dt(s.createdAt)}</span>${s.response ? `<div class="xs">↳ ${esc(s.response)}</div>` : ''}</div>`).join('') || '<div class="xs muted">Chưa có yêu cầu</div>'}</div></div>
    <div><h3>Lịch sử xử lý</h3><div class="timeline" style="margin-top:8px">${c.history.map(l => `<div class="tl"><span class="dot">${ic('circle-dot')}</span><div><div class="small bold">${esc(l.action)}</div><div class="xs muted">${esc(l.actorName)} · ${dt(l.createdAt)}${l.reason ? ' · ' + esc(l.reason) : ''}</div></div></div>`).join('') || '<div class="xs muted">Chưa có thao tác</div>'}</div></div>
  </div>`;
};
MODALS['adm-support'] = m => {
  const s = m.data;
  return `<form id="asp-form" class="stack" onsubmit="event.preventDefault();A.asSave()"><div class="card flat small">${esc(s.content)}</div>
    <div class="grid g2c"><div class="field"><label for="asp-status">Trạng thái</label><select class="input" id="asp-status" name="status">${Object.entries(SUP_ST).map(([k, v]) => `<option value="${k}" ${s.status === k ? 'selected' : ''}>${v[1]}</option>`).join('')}</select></div>
      <div class="field"><label for="asp-dep">Chuyển bộ phận phụ trách</label><input class="input" id="asp-dep" name="department" value="${esc(s.department || '')}" placeholder="VD: Kỹ thuật dữ liệu"></div></div>
    <div class="field"><label for="asp-resp">Phản hồi người dùng</label><textarea class="input" id="asp-resp" name="response" rows="3" autofocus>${esc(s.response || '')}</textarea></div>
    <div class="row" style="justify-content:flex-end"><button type="button" class="btn btn-ghost" onclick="A.closeModal()">Hủy</button><button class="btn btn-primary">${ic('send')} Lưu & phản hồi</button></div></form>`;
};

// ======================= Trang 4 – Nhật ký hoạt động =======================
LOAD['admin-logs'] = async () => { D.al = await api('/api/admin/logs?' + qs({ actor: ui.alActor, action: ui.alAction, module: ui.alModule, status: ui.alStatus, from: ui.alFrom, to: ui.alTo })); };
Object.assign(A, { alOpen: run(async id => { const l = await api('/api/admin/logs/' + id); ui.modal = { kind: 'adm-log', title: l.action, sub: `${l.actorName} · ${dt(l.createdAt)}`, data: l }; }) });
VIEWS['admin-logs'] = () => {
  const d = D.al;
  const sel = (id, k, label, opts) => `<div class="field"><label for="${id}">${label}</label><select class="input" id="${id}" onchange="A.set('${k}',this.value)"><option value="">Tất cả</option>${opts.map(([v, l]) => `<option value="${esc(v)}" ${ui[k] === v ? 'selected' : ''}>${esc(l)}</option>`).join('')}</select></div>`;
  return `<section class="card"><div class="card-h"><div class="title">${ic('scroll-text')}<h2>Danh sách hoạt động (${d.items.length})</h2></div></div>
    <div class="grid g6" style="margin-bottom:12px">
      ${sel('al-actor', 'alActor', 'Người thực hiện', d.actors.map(a => [a, a]))}${sel('al-action', 'alAction', 'Loại hoạt động', d.actions.map(a => [a, a]))}
      ${sel('al-module', 'alModule', 'Phân hệ thao tác', Object.entries(MODULES))}${sel('al-status', 'alStatus', 'Trạng thái thao tác', [['success', 'Thành công'], ['failed', 'Thất bại']])}
      <div class="field"><label for="al-from">Từ ngày</label><input class="input" type="date" id="al-from" value="${ui.alFrom}" onchange="A.set('alFrom',this.value)"></div>
      <div class="field"><label for="al-to">Đến ngày</label><input class="input" type="date" id="al-to" value="${ui.alTo}" onchange="A.set('alTo',this.value)"></div></div>
    <div class="table-wrap"><table class="t"><tr><th>Thời gian</th><th>Người thực hiện</th><th>Hoạt động</th><th>Phân hệ</th><th>Đối tượng</th><th>Trạng thái</th><th></th></tr>
    ${d.items.map(l => `<tr><td class="small nowrap">${dt(l.createdAt)}</td><td class="small">${esc(l.actorName)}</td><td class="small bold">${esc(l.action)}</td><td><span class="badge grey">${esc(MODULES[l.module] || l.module)}</span></td><td class="small">${esc(l.target)}</td>
      <td>${l.status === 'success' ? '<span class="badge ok">Thành công</span>' : '<span class="badge bad">Thất bại</span>'}</td><td><button class="icon-btn" aria-label="Chi tiết nhật ký ${l.id}" onclick="A.alOpen(${l.id})">${ic('eye')}</button></td></tr>`).join('') || '<tr><td colspan="7" class="empty">Chưa có hoạt động</td></tr>'}
    </table></div></section>`;
};
MODALS['adm-log'] = m => {
  const l = m.data, pretty = s => { if (!s) return '—'; try { return JSON.stringify(JSON.parse(s), null, 2); } catch (e) { return s; } };
  const row = (k, v) => `<div class="row between small" style="padding:6px 0;border-bottom:1px solid var(--line)"><span class="muted">${k}</span><b>${v}</b></div>`;
  return `<div class="stack">${row('Người thực hiện', esc(l.actorName))}${row('Thời gian thao tác', dt(l.createdAt))}${row('Loại thao tác', esc(l.action))}${row('Phân hệ liên quan', esc(MODULES[l.module] || l.module))}${row('Đối tượng', esc(l.target))}
    ${row('Kết quả thực hiện', l.status === 'success' ? '<span class="badge ok">Thành công</span>' : '<span class="badge bad">Thất bại</span>')}${row('Lý do thay đổi', esc(l.reason || '—'))}
    <div class="grid g2c"><div><div class="xs muted">Dữ liệu trước khi thay đổi</div><pre class="json">${esc(pretty(l.before))}</pre></div><div><div class="xs muted">Dữ liệu sau khi thay đổi</div><pre class="json">${esc(pretty(l.after))}</pre></div></div></div>`;
};

// ======================= Người dùng – Yêu cầu hỗ trợ =======================
LOAD.support = async () => { D.sup = await api('/api/support'); };
Object.assign(A, {
  supSend: run(async () => {
    const f = $('#sup-form');
    if (!f.title.value.trim() || !f.content.value.trim()) throw new Error('Nhập tiêu đề và nội dung yêu cầu');
    await post('/api/support', { category: f.category.value, title: f.title.value.trim(), content: f.content.value.trim() });
    return 'Đã gửi yêu cầu hỗ trợ tới PLATFORM-SHOCK AI';
  }),
});
VIEWS.support = () => `<div class="grid g2" style="align-items:start">
  <form id="sup-form" class="card stack" onsubmit="event.preventDefault();A.supSend()"><h2>Gửi yêu cầu mới</h2>
    <div class="field"><label for="sup-cat">Nhóm yêu cầu</label><select class="input" id="sup-cat" name="category">${Object.entries(SUP_CAT).map(([k, v]) => `<option value="${k}">${v}</option>`).join('')}</select></div>
    <div class="field"><label for="sup-title">Tiêu đề</label><input class="input" id="sup-title" name="title" maxlength="200" placeholder="VD: Không tải được file dữ liệu"></div>
    <div class="field"><label for="sup-content">Nội dung</label><textarea class="input" id="sup-content" name="content" rows="5" maxlength="5000" placeholder="Mô tả vấn đề hoặc đề xuất của bạn"></textarea></div>
    <div><button class="btn btn-primary">${ic('send')} Gửi yêu cầu</button></div></form>
  <section class="card"><h2 style="margin-bottom:12px">Yêu cầu của bạn (${D.sup.length})</h2><div class="stack-sm">${D.sup.map(s => `<div class="notif"><div style="flex:1;min-width:0"><div class="row between wrap"><b class="small">${esc(s.title)}</b>${supSt(s.status)}</div>
    <div class="xs muted">${esc(s.categoryName)} · ${dt(s.createdAt)}</div><p class="small" style="margin-top:4px">${esc(s.content)}</p>${s.response ? `<div class="hint ok" style="margin-top:8px;padding:10px 12px">${ic('message-square-reply')}<span class="small">${esc(s.response)}</span></div>` : ''}</div></div>`).join('') || '<div class="empty">Chưa có yêu cầu nào</div>'}</div></section></div>`;
