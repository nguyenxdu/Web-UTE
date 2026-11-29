/* PLATFORM-SHOCK AI – Mô phỏng lợi nhuận mỗi đơn (dùng helper của app.js / tools.js).
   Chọn sàn / loại cửa hàng / hộ cá nhân – công ty / danh mục; nhập đơn hàng, chi phí, phí thị trường.
   Mở từ trang Tính giá → nút Xác nhận lưu kết quả về Tính giá (SKU đã xác nhận – khóa). */
'use strict';

const FS_PCT = ['affiliatePct', 'returnRate', 'targetMargin', 'fixedPct', 'transPct', 'taxPct'];
LOAD.feesim = async () => {
  if (!ui.fs) {
    const c = ui.simCtx;
    const q = c ? `shopId=${c.shopId}&sku=${encodeURIComponent(c.sku)}&which=${c.which}` : 'platform=SHO&mall=false';
    const d = await api('/api/feesim/defaults?' + q);
    ui.fs = d.input; ui.fsCtx = d.context; ui.fsCats = d.categories;
  }
  D.fsr = await post('/api/feesim', ui.fs);
};

Object.assign(A, {
  fsSet(k, v) {
    if (typeof ui.fs[k] === 'boolean') ui.fs[k] = !!v;
    else if (FS_PCT.includes(k)) ui.fs[k] = (+v || 0) / 100;
    else ui.fs[k] = k === 'items' ? Math.max(1, Math.round(+v || 1)) : (+v || 0);
    rerender();
  },
  // Đổi sàn / loại cửa hàng / hộ – công ty / danh mục → nạp lại phí thị trường mặc định, giữ nguyên đơn hàng & chi phí
  fsMarket: run(async patch => {
    Object.assign(ui.fs, patch);
    const f = ui.fs;
    const d = await api(`/api/feesim/defaults?platform=${f.platform}&mall=${f.mall}&household=${f.household}&category=${encodeURIComponent(f.category)}`);
    Object.assign(ui.fs, { fixedPct: d.input.fixedPct, transPct: d.input.transPct, perOrderFee: d.input.perOrderFee, taxPct: d.input.taxPct, voucherXtra: f.platform === 'LAZ' ? false : f.voucherXtra });
  }),
  fsReset: run(() => A.fsMarket({})),
  fsNew() { ui.simCtx = null; ui.fs = null; ui.fsCtx = null; rerender(); },
  fsConfirm: run(async () => {
    const c = ui.fsCtx, r = D.fsr.result;
    await post('/api/pricing/from-sim', { shopId: c.shopId, sku: c.sku, which: c.which, profit: r.profit, price: ui.fs.price, simJson: JSON.stringify(ui.fs) });
    Object.assign(ui, { prPlat: ui.fs.platform, prShop: c.shopId, prWhich: c.which, prView: 1, simCtx: null, fs: null, fsCtx: null });
    go('#/pricing');
    toast(`Đã lưu mô phỏng cho ${c.sku} – trạng thái đã xác nhận`);
  }, false),
});

const FS_COLORS = { goods: '#94a3b8', fees: '#1e1b4b', marketing: '#f97316', other: '#cbd5e1', profit: '#10b981' };
VIEWS.feesim = () => {
  const f = ui.fs, r = D.fsr.result, cmp = D.fsr.compare, ctx = ui.fsCtx;
  const num = (k, label, unit, hint = '', step = 1000) => {
    const v = FS_PCT.includes(k) ? +(f[k] * 100).toFixed(2) : f[k];
    return `<div class="field"><label for="fs-${k}">${label}</label><div class="inunit"><input class="input" id="fs-${k}" type="number" step="${FS_PCT.includes(k) ? 0.1 : step}" min="0" value="${v}" onchange="A.fsSet('${k}',this.value)"><span>${unit}</span></div>${hint ? `<span class="xs muted">${hint}</span>` : ''}</div>`;
  };
  const seg = (on, label, call) => `<button class="seg ${on ? 'on' : ''}" onclick="${call}">${label}</button>`;
  const lines = [
    ['Doanh thu hàng hóa', r.revenue, 'head'], [`Phí cố định / hoa hồng (${pct(f.fixedPct)})`, -r.fixedFee], [`Phí giao dịch (${pct(f.transPct)})`, -r.transFee],
    ['Phí mỗi đơn hàng', -r.perOrderFee], [`Thuế khấu trừ (${pct(f.taxPct)})`, -r.tax], ...(f.voucherXtra ? [['Voucher Xtra', -r.voucherXtra]] : []),
    ['Thanh toán vào ví của bạn', r.wallet, 'head'], ['Chi phí hàng hóa', -r.goods], ['Bao bì', -r.packaging], [`Quảng cáo (ROAS ${f.roas})`, -r.ads],
    ...(r.affiliate ? [['Hoa hồng liên kết', -r.affiliate]] : []), ['Trả lại dự trữ', -r.returnReserve], ...(r.other ? [['Chi phí khác', -r.other]] : []),
    ['Lợi nhuận trên mỗi đơn hàng', r.profit, 'total'],
  ];
  const banner = ctx ? `<div class="hint" style="align-items:center;flex-wrap:wrap">${ic('flask-round')}<span style="flex:1;min-width:240px">Đang mô phỏng cho <b>${esc(ctx.name)}</b> (${esc(ctx.sku)}) – gian hàng <b>${esc(ctx.shopCode)}</b> · ${ctx.which === 'next' ? 'chính sách sắp diễn ra' : 'chính sách hiện tại'}. Chốt phương án bằng nút Xác nhận để lưu về trang Tính giá.</span>
      <button class="btn btn-ghost btn-sm" onclick="A.fsNew()">Mô phỏng tự do</button><button class="btn btn-primary btn-sm" onclick="A.fsConfirm()">${ic('lock')} Xác nhận mô phỏng này</button></div>` : '';
  return `${banner}
  <div class="grid sim2">
    <div class="stack">
      <section class="card stack-sm"><h3>Chợ</h3>
        <div class="segs">${PKEYS.map(p => seg(f.platform === p, `${PLAT_MARK(p)} ${pname(p)}`, `A.fsMarket({platform:'${p}'})`)).join('')}</div>
        <div class="segs">${seg(!f.mall, 'Cửa hàng tiêu chuẩn', 'A.fsMarket({mall:false})')}${seg(f.mall, f.platform === 'LAZ' ? 'LazMall' : 'Trung tâm thương mại (Mall)', 'A.fsMarket({mall:true})')}</div>
        <div class="segs">${seg(f.household, 'Hộ gia đình / cá nhân', 'A.fsMarket({household:true})')}${seg(!f.household, 'Công ty', 'A.fsMarket({household:false})')}</div>
        <div class="field"><label for="fs-cat">Danh mục sản phẩm</label><select class="input" id="fs-cat" onchange="A.fsMarket({category:this.value})">${(ui.fsCats || []).map(c => `<option ${c === f.category ? 'selected' : ''}>${esc(c)}</option>`).join('')}</select></div></section>
      <section class="card"><h3 style="margin-bottom:12px">Đặt hàng</h3><div class="grid g2c">
        ${num('price', 'Giá bán mỗi mặt hàng', 'VND', 'Sau khi giảm giá, bạn đã được hưởng chiết khấu.')}${num('items', 'Số mặt hàng mỗi đơn hàng', 'mục', '', 1)}
        ${num('sellerVoucher', 'Phiếu mua hàng theo đơn đặt hàng', 'VND')}${num('buyerShipping', 'Người mua thanh toán phí vận chuyển', 'VND', 'Chuyển cho đơn vị vận chuyển, chỉ dùng tính phí giao dịch.')}</div></section>
      <section class="card"><h3 style="margin-bottom:12px">Chi phí của bạn</h3><div class="grid g2c">
        ${num('cost', 'Giá vốn hàng bán trên mỗi mặt hàng', 'VND')}${num('packaging', 'Đóng gói theo đơn hàng', 'VND', '', 500)}
        ${num('roas', 'Lợi tức đầu tư quảng cáo (ROAS)', 'x', 'Doanh thu / chi phí quảng cáo. 0 nếu đơn hàng là kết quả tự nhiên.', 0.1)}${num('affiliatePct', 'Hoa hồng liên kết', '%')}
        ${num('returnRate', 'Tỷ lệ hàng trả lại / giao không thành công', '%')}${num('returnCost', 'Chi phí cho mỗi đơn hàng trả lại', 'VND', 'Vận chuyển hai chiều, đóng gói, hàng hư hỏng.')}
        ${num('otherCost', 'Các chi phí khác cho mỗi đơn hàng', 'VND', 'Nhân viên, kho hàng, quà tặng.', 500)}${num('targetMargin', 'Lãi mục tiêu', '%', 'Được dùng để gợi ý giá bán.')}</div></section>
      <section class="card"><div class="row between" style="margin-bottom:6px"><h3>Phí thị trường</h3><button class="btn btn-ghost btn-sm" onclick="A.fsReset()">${ic('rotate-ccw')} Đặt lại về mặc định</button></div>
        <p class="xs muted" style="margin-bottom:12px">Mức tham khảo theo danh mục cấp 1${ctx ? ' và chính sách của gian hàng' : ''}. Chỉnh phí cố định nếu danh mục cấp 3 của bạn khác.</p><div class="grid g2c">
        ${num('fixedPct', 'Phí cố định / hoa hồng', '%')}${num('transPct', 'Phí giao dịch', '%')}${num('perOrderFee', 'Phí mỗi đơn hàng', 'VND', 'Phí cơ sở hạ tầng / xử lý đơn hàng', 500)}${num('taxPct', 'Thuế khấu trừ bởi sàn giao dịch', '%', '1% VAT + 0,5% PIT cho hộ gia đình và cá nhân')}</div>
        ${f.platform !== 'LAZ' ? `<label class="check" style="margin-top:12px"><input type="checkbox" ${f.voucherXtra ? 'checked' : ''} onchange="A.fsSet('voucherXtra',this.checked)"> Tham gia Voucher Xtra (${f.platform === 'SHO' ? '5,5%' : '5%'}, tối đa 50.000đ/sp)</label>` : ''}</section>
    </div>
    <div class="stack sim-right">
      <section class="card"><div class="small muted">Lợi nhuận trên mỗi đơn hàng</div>
        <div class="row wrap" style="gap:12px;margin:4px 0"><div class="simbig ${r.profit < 0 ? 'neg' : 'pos'}">${fmtN(r.profit)} VND</div><span class="badge ${r.profit < 0 ? 'bad' : 'ok'}">Lợi nhuận ${pct(r.margin)}</span></div>
        <div class="xs muted">${pname(f.platform)} · ${f.mall ? 'Mall' : 'Cửa hàng tiêu chuẩn'} · Doanh thu hàng hóa ${fmtN(r.revenue)} VND</div>
        <div class="stackbar" style="height:14px;margin:14px 0 8px">${r.structure.map(s => `<i style="width:${s.share * 100}%;background:${FS_COLORS[s.key]}" title="${esc(s.label)} ${pct(s.share)}"></i>`).join('')}</div>
        <div class="row wrap xs" style="gap:10px">${r.structure.map(s => `<span class="row" style="gap:4px"><i class="dot" style="background:${FS_COLORS[s.key]}"></i>${esc(s.label)} ${pct(s.share, 0)}</span>`).join('')}</div>
        <table class="t simt" style="margin-top:12px">${lines.map(([l, v, cls]) => `<tr class="${cls || ''}"><td>${l}</td><td class="num">${v < 0 ? '−' : ''}${fmtN(Math.abs(v))} VND</td></tr>`).join('')}</table></section>
      <div class="grid g2c">
        <div class="card tile"><div class="xs muted">Phí và thuế của sàn giao dịch</div><b>${pct(r.platformFeePct)}</b><div class="xs muted">Doanh thu ${fmtN(r.platformFees)} VND</div></div>
        <div class="card tile"><div class="xs muted">ROAS hòa vốn</div><b>${r.roasBreakeven == null ? '—' : r.roasBreakeven.toFixed(2).replace('.', ',')}</b><div class="xs muted">Dưới mức này, quảng cáo sẽ bị lỗ.</div></div>
        <div class="card tile"><div class="xs muted">Mức chi tiêu quảng cáo tối đa cho mỗi đơn</div><b>${fmtN(r.maxAdsSpend)} VND</b><div class="xs muted">để hòa vốn</div></div>
        <div class="card tile"><div class="xs muted">Giá hòa vốn</div><b>${r.breakevenPrice == null ? '—' : fmtN(r.breakevenPrice) + ' VND'}</b><div class="xs muted">mỗi mục</div></div>
        <div class="card tile" style="grid-column:1/-1"><div class="xs muted">Giá bán với lợi nhuận ${pct(f.targetMargin, 0)}</div><b>${r.targetPrice == null ? '—' : fmtN(r.targetPrice) + ' VND'}</b><div class="xs muted">mỗi mục</div></div>
      </div>
      <section class="card"><h3>So sánh các sàn thương mại điện tử</h3><p class="xs muted" style="margin:4px 0 10px">Chi phí như nhau, phí mặc định của mỗi sàn giao dịch.</p>
        <table class="t"><tr><th>Chợ</th><th class="num">Phí</th><th class="num">Lợi nhuận / đơn hàng</th><th class="num">Lãi</th></tr>
        ${cmp.map(x => `<tr class="${x.current ? 'hl' : ''}"><td>${plat(x.platform)}</td><td class="num">${pct(x.feePct)}</td><td class="num ${x.profit < 0 ? 'neg' : 'pos'} bold">${fmtN(x.profit)} VND</td><td class="num">${pct(x.margin)}</td></tr>`).join('')}</table>
        <p class="xs muted" style="margin-top:8px">Sàn đang chọn dùng mức phí bạn đã nhập; các sàn khác dùng mức phí mặc định. Đây chỉ là ước tính tham khảo – phí thực tế phụ thuộc danh mục, chiến dịch và chính sách của sàn tại thời điểm bán.</p>
        ${ctx ? `<button class="btn btn-primary btn-block" style="margin-top:12px" onclick="A.fsConfirm()">${ic('lock')} Xác nhận & lưu về trang Tính giá</button>` : ''}</section>
    </div>
  </div>`;
};
