/* PLATFORM-SHOCK AI – Công cụ Tính giá & Mô phỏng lợi nhuận mỗi đơn (dùng helper của app.js). */
'use strict';

Object.assign(ui, { prPlat: 'SHO', prShop: null, prWhich: 'next', prInd: 'ALL', prView: 1, prSel: [], simCtx: null });

// =====================================================================
// TÍNH GIÁ: Bước 1 chọn sàn → Bước 2 gian hàng → Bước 3 ngành & chính sách → Bước 4 bảng SKU
// =====================================================================
LOAD.pricing = async () => {
  await refreshCompany();
  D.prCtx = await api('/api/pricing/context?platform=' + ui.prPlat);
  const shops = D.prCtx.shops;
  if (!shops.some(s => s.id === ui.prShop)) { ui.prShop = shops.length ? shops[0].id : null; ui.prInd = 'ALL'; }
  if (!D.prCtx.upcoming && ui.prWhich === 'next') ui.prWhich = 'cur';
  D.pr = ui.prShop ? await api(`/api/pricing?shopId=${ui.prShop}&which=${ui.prWhich}&industry=${encodeURIComponent(ui.prInd)}`) : null;
  const codes = D.pr ? D.pr.rows.filter(r => !r.confirmed).map(r => r.sku) : [];
  ui.prSel = ui.prSel.filter(c => codes.includes(c));
};

Object.assign(A, {
  prPlat(p) { ui.prPlat = p; ui.prShop = null; ui.prSel = []; rerender(); },
  prShop(id) { ui.prShop = +id; ui.prInd = 'ALL'; ui.prSel = []; rerender(); },
  prWhich(w) { ui.prWhich = w; ui.prSel = []; rerender(); },
  prPick(sku, on) { ui.prSel = ui.prSel.filter(x => x !== sku); if (on) ui.prSel.push(sku); const n = $('#pr-n'); if (n) n.textContent = ui.prSel.length; },
  prPickAll(on) { ui.prSel = on ? D.pr.rows.filter(r => !r.confirmed).map(r => r.sku) : []; rerender(); },
  prOpt: run(async (sku, k, v) => {
    await put(`/api/pricing/${ui.prShop}/${encodeURIComponent(sku)}?which=${ui.prWhich}`, k === 'aff' ? { affiliatePct: (+v || 0) / 100 } : { voucherOn: v === 'yes' });
  }),
  prBulk: run(async () => {
    if (!ui.prSel.length) throw new Error('Chọn ít nhất một SKU chưa xác nhận');
    const aff = $('#pr-aff').value, vou = $('#pr-vou').value;
    if (aff === '' && vou === '') throw new Error('Nhập Affiliate hoặc chọn Voucher để sửa hàng loạt');
    const r = await post('/api/pricing/bulk', { shopId: ui.prShop, which: ui.prWhich, skus: ui.prSel, affiliatePct: aff === '' ? null : +aff / 100, voucherOn: vou === '' ? null : vou === 'yes' });
    return `Đã cập nhật ${r.updated} SKU${r.skipped ? ` · bỏ qua ${r.skipped} SKU đã xác nhận` : ''}`;
  }),
  prConfirm: run(async skus => {
    skus = skus || ui.prSel;
    if (!skus.length) throw new Error('Chọn SKU cần xác nhận');
    const r = await post('/api/pricing/confirm', { shopId: ui.prShop, which: ui.prWhich, skus });
    ui.prSel = [];
    return `Đã xác nhận ${r.confirmed} SKU – lợi nhuận sau thay đổi được lưu để đề xuất giá`;
  }),
  prUnlock: run(async sku => { await post('/api/pricing/unconfirm', { shopId: ui.prShop, which: ui.prWhich, skus: [sku] }); return 'Đã mở khóa ' + sku; }),
  prTarget: run(async (sku, v) => { await put(`/api/pricing/${ui.prShop}/${encodeURIComponent(sku)}/target?which=${ui.prWhich}`, { targetPct: (+v || 0) / 100 }); }),
  prSim(sku) { ui.simCtx = { shopId: ui.prShop, sku, which: ui.prWhich, platform: ui.prPlat }; ui.fs = null; go('#/feesim'); },
});

const PR_COLOR = { SHO: '#ee4d2d', TTK: '#0f172a', LAZ: '#2563eb' };
VIEWS.pricing = () => {
  const ctx = D.prCtx, d = D.pr;
  const step = (n, t, body) => `<div class="prstep"><div class="prstep-h"><span class="c">${n}</span><b>${t}</b></div>${body}</div>`;
  const plats = `<div class="grid g3">${PKEYS.map(p => `<button class="platbtn ${ui.prPlat === p ? 'on' : ''}" style="--pc:${PR_COLOR[p]}" onclick="A.prPlat('${p}')">${PLAT_MARK(p)} ${pname(p)}</button>`).join('')}</div>`;
  const shopSel = ctx.shops.length
    ? `<select class="input" id="pr-shop" onchange="A.prShop(this.value)">${ctx.shops.map(s => `<option value="${s.id}" ${s.id === ui.prShop ? 'selected' : ''}>${esc(s.code)} · ${esc(s.name)} (${SHOP_TYPE[s.type]})</option>`).join('')}</select>`
    : `<div class="hint warn">${ic('alert-triangle')}<span>Chưa có gian hàng ${pname(ui.prPlat)}. <a href="#/business">Thêm gian hàng</a>.</span></div>`;
  let body = `<section class="card stack">
    ${step(1, 'Chọn sàn', plats)}
    ${step(2, 'Chọn gian hàng', shopSel)}`;
  if (!d) return body + '</section>';
  const shopInds = d.shop.industries;
  body += step(3, 'Ngành hàng & chính sách', `<div class="grid g3" style="align-items:stretch">
      <div class="field"><label for="pr-ind">Ngành hàng</label><select class="input" id="pr-ind" onchange="A.set('prInd',this.value)"><option value="ALL">Tất cả ngành của shop</option>${shopInds.map(c => `<option value="${esc(c)}" ${ui.prInd === c ? 'selected' : ''}>${esc(indName(c))}</option>`).join('')}</select></div>
      <button class="polcard ${ui.prWhich === 'cur' ? 'on' : ''}" onclick="A.prWhich('cur')"><b>Chính sách hiện tại</b><span class="badge ok">Đang áp dụng</span></button>
      <button class="polcard ${ui.prWhich === 'next' ? 'on' : ''}" ${ctx.upcoming ? '' : 'disabled'} onclick="A.prWhich('next')"><b>Chính sách sắp diễn ra</b>${ctx.upcoming ? `<span class="badge ${ctx.upcoming.daysLeft <= 5 ? 'bad' : 'warn'}">Còn ${ctx.upcoming.daysLeft} ngày · ${fdate(ctx.upcoming.effective)}</span>` : '<span class="badge grey">Không có thay đổi</span>'}</button>
    </div>`) + '</section>';

  const tabs = `<div class="tabs"><button class="${ui.prView === 1 ? 'on' : ''}" onclick="A.set('prView',1)">Giao diện 1 – Tính phí & xác nhận SKU</button><button class="${ui.prView === 2 ? 'on' : ''}" onclick="A.set('prView',2)">Giao diện 2 – Đề xuất giá bán mới</button></div>`;
  const cols = d.columns;
  const info = `<details class="card flat"><summary class="bold small" style="cursor:pointer">${ic('info')} Bảng thông tin và nguồn dữ liệu – ${pname(d.shop.platform)}</summary>
    <div class="table-wrap" style="margin-top:10px"><table class="t"><tr><th>Tên trường</th><th>Nguồn dữ liệu / cách xử lý</th></tr>
      <tr><td>Tên sản phẩm / Mã SKU, Ngành hàng</td><td class="small">File import của gian hàng – tự động lấy</td></tr>
      <tr><td>Lợi nhuận hiện tại</td><td class="small">Giá bán − giá vốn − đóng gói − vận chuyển − quảng cáo − voucher − phí theo chính sách hiện hành</td></tr>
      ${cols.map(c => `<tr><td>${esc(c.label)}</td><td class="small">${esc(c.source)}</td></tr>`).join('')}
      <tr><td>Lợi nhuận sau thay đổi</td><td class="small">= LN hiện tại − tổng phí phát sinh thêm + tổng phí được giảm (hệ thống tự tính)</td></tr></table></div></details>`;

  if (ui.prView === 2) {
    const rows = d.rows.filter(r => r.confirmed);
    return body + `<section class="card"><div class="card-h"><div class="title">${ic('badge-dollar-sign')}<div><h2>Bước 4. Đề xuất giá bán mới (${rows.length} SKU đã xác nhận)</h2><p class="small muted">Dựa trên LN sau thay đổi chính sách, đặt mục tiêu tăng/giảm LN – hệ thống tính giá bán tương ứng.</p></div></div>${tabs}</div>
      <div class="table-wrap"><table class="t"><tr><th>SKU</th><th>Ngành</th><th class="num">LN hiện tại</th><th class="num">LN thay đổi</th><th class="num">Tỷ lệ mong muốn</th><th class="num">LN mục tiêu</th><th class="num">Giá hiện tại</th><th class="num">Giá bán đề xuất</th></tr>
      ${rows.map(r => `<tr><td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)}${r.source === 'sim' ? ' · <span class="badge">Từ mô phỏng</span>' : ''}</div></td><td class="small">${esc(indName(r.industry))}</td>
        <td class="num">${fmt(r.profitBefore)}</td><td class="num ${r.profitAfter < r.profitBefore ? 'neg' : ''}">${fmt(r.profitAfter)}</td>
        <td class="num"><input class="input input-sm" style="width:90px;text-align:right" type="number" step="0.5" value="${r.targetPct == null ? '' : +(r.targetPct * 100).toFixed(2)}" placeholder="+3" aria-label="Tỷ lệ mong muốn ${esc(r.sku)}" onchange="A.prTarget(${js(r.sku)},this.value)"> %</td>
        <td class="num">${r.targetProfit == null ? '—' : fmt(r.targetProfit)}</td><td class="num">${fmt(r.price)}</td>
        <td class="num">${r.suggestedPrice == null ? '<span class="muted">Nhập tỷ lệ</span>' : `<b>${fmt(r.suggestedPrice)}</b> <span class="xs ${r.suggestedPrice > r.price ? 'neg' : 'pos'}">(${r.suggestedPrice > r.price ? '+' : ''}${pct(r.suggestedPrice / r.price - 1)})</span>`}</td></tr>`).join('')
        || '<tr><td colspan="8" class="empty">Chưa có SKU đã xác nhận – xác nhận ở Giao diện 1</td></tr>'}</table></div>
      <div class="grid g2" style="margin-top:12px"><div class="hint">${ic('sigma')}<span><b>B1:</b> LN mục tiêu = LN thay đổi × (1 + tỷ lệ mong muốn). VD 40.000 × (1 + 3%) = 41.200đ.</span></div>
        <div class="hint">${ic('sigma')}<span><b>B2:</b> Giá đề xuất = (LN mục tiêu + tổng chi phí cố định) ÷ (1 − tổng tỷ lệ phí theo giá bán). Chi phí cố định: giá vốn, đóng gói, vận chuyển, QC, phí theo đơn.</span></div></div></section>`;
  }

  const feeCellPr = (r, c) => {
    const v = r.fees[c.key];
    if (c.kind !== 'option') return `<td class="num">${fmt(v)}</td>`;
    if (c.key === 'affiliate') return `<td class="num">${r.confirmed ? `${pct(r.affiliatePct)}<div class="xs muted">${fmt(v)}</div>` : `<input class="input input-sm" style="width:64px;text-align:right" type="number" min="0" max="50" step="0.5" value="${+(r.affiliatePct * 100).toFixed(2)}" aria-label="Affiliate ${esc(r.sku)}" onchange="A.prOpt(${js(r.sku)},'aff',this.value)">%<div class="xs muted">${fmt(v)}</div>`}</td>`;
    return `<td class="num">${r.confirmed ? (r.voucherOn ? 'Có' : 'Không') : `<select class="input input-sm" aria-label="Voucher ${esc(r.sku)}" onchange="A.prOpt(${js(r.sku)},'vou',this.value)"><option value="no">Không</option><option value="yes" ${r.voucherOn ? 'selected' : ''}>Có</option></select>`}<div class="xs muted">${fmt(v)}</div></td>`;
  };
  const unconfirmed = d.rows.filter(r => !r.confirmed).length;
  const hasOpt = cols.some(c => c.kind === 'option');
  return body + `<section class="card"><div class="card-h"><div class="title">${ic('table-2')}<div><h2>Bước 4. Bảng tổng hợp SKU (${d.totalSkus})</h2><p class="small muted">${esc(d.shop.code)} · ${ui.prWhich === 'next' ? `chính sách sắp diễn ra từ ${fdate(d.effective)}` : 'chính sách hiện tại'} · phí tính trên 1 đơn (1 sản phẩm)</p></div></div>${tabs}</div>
    ${info}
    <div class="row wrap bulkbar"><label class="check"><input type="checkbox" ${unconfirmed && ui.prSel.length === unconfirmed ? 'checked' : ''} onchange="A.prPickAll(this.checked)"> Chọn tất cả SKU chưa xác nhận</label>
      <span class="small muted">Đã chọn <b id="pr-n">${ui.prSel.length}</b></span>
      ${hasOpt ? `<span class="small">Sửa hàng loạt:</span><input class="input input-sm" id="pr-aff" type="number" min="0" max="50" step="0.5" placeholder="Affiliate %" style="width:110px" aria-label="Affiliate hàng loạt">
        <select class="input input-sm" id="pr-vou" aria-label="Voucher hàng loạt"><option value="">Voucher: giữ nguyên</option><option value="yes">Voucher: Có</option><option value="no">Voucher: Không</option></select>
        <button class="btn btn-soft btn-sm" onclick="A.prBulk()">${ic('wand-2')} Áp dụng cho SKU chưa xác nhận</button>` : ''}
      <button class="btn btn-primary btn-sm" onclick="A.prConfirm()">${ic('lock')} Xác nhận SKU đã chọn</button></div>
    <div class="table-wrap"><table class="t"><tr><th></th><th>SKU</th><th class="num">Giá bán</th><th class="num">LN hiện tại</th>${cols.map(c => `<th class="num">${esc(c.label)}</th>`).join('')}<th class="num">Tổng phí</th><th class="num">LN sau thay đổi</th><th>Trạng thái</th><th></th></tr>
    ${d.rows.map(r => `<tr class="${r.confirmed ? 'locked' : ''}"><td>${r.confirmed ? ic('lock') : `<input type="checkbox" aria-label="Chọn ${esc(r.sku)}" ${ui.prSel.includes(r.sku) ? 'checked' : ''} onchange="A.prPick(${js(r.sku)},this.checked)">`}</td>
      <td><div class="bold small">${esc(r.name)}</div><div class="xs muted">${esc(r.sku)} · ${esc(indName(r.industry))}</div></td><td class="num">${fmt(r.price)}</td><td class="num">${fmt(r.profitBefore)}</td>
      ${cols.map(c => feeCellPr(r, c)).join('')}<td class="num bold">${fmt(r.feesTotal)}</td>
      <td class="num"><b class="${r.profitAfter < 0 ? 'neg' : ''}">${fmt(r.profitAfter)}</b><div class="xs ${r.change < 0 ? 'neg' : r.change > 0 ? 'pos' : 'muted'}">${r.change > 0 ? '+' : ''}${fmt(r.change)}</div></td>
      <td>${r.confirmed ? `<span class="badge ok">Đã xác nhận</span>${r.source === 'sim' ? '<div class="xs muted">từ mô phỏng</div>' : ''}` : '<span class="badge grey">Chưa xác nhận</span>'}</td>
      <td class="nowrap">${r.confirmed ? `<button class="btn btn-ghost btn-sm" onclick="A.prUnlock(${js(r.sku)})">${ic('lock-open')} Mở khóa</button>`
        : `<button class="btn btn-ok btn-sm" aria-label="Xác nhận ${esc(r.sku)}" onclick="A.prConfirm([${js(r.sku)}])">${ic('check')}</button>${VIEWS.feesim ? ` <button class="btn btn-ghost btn-sm" aria-label="Mô phỏng ${esc(r.sku)}" onclick="A.prSim(${js(r.sku)})">${ic('flask-round')} Mô phỏng</button>` : ''}`}</td></tr>`).join('')
      || '<tr><td colspan="20" class="empty">Gian hàng chưa có SKU – tải dữ liệu ở trang Quản lý doanh nghiệp</td></tr>'}
    </table></div>
    <p class="xs muted" style="margin-top:8px">Tổng phí mới = ${cols.map(c => esc(c.label)).join(' + ')}. SKU đã xác nhận bị khóa: sửa hàng loạt không ảnh hưởng tới SKU này.</p></section>`;
};
