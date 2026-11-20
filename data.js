// Dữ liệu MÔ PHỎNG cho MVP (có gắn nhãn). Mọi con số chỉ mang tính minh họa.
const PLATFORMS = {
  SHO: { name: 'Shopee', short: 'SHO', color: '#ee4d2d' },
  TTK: { name: 'TikTok Shop', short: 'TTK', color: '#0f172a' },
  LAZ: { name: 'Lazada', short: 'LAZ', color: '#2563eb' },
};
const PKEYS = ['SHO', 'TTK', 'LAZ'];

// Biểu phí theo sàn. cur = đang áp dụng, next = chính sách mới (null nếu không đổi)
// commission theo ngành (NGA = Thời trang, NGB = Mỹ phẩm); các phí % tính trên giá bán; fixed = đồng/đơn
const POLICIES = {
  SHO: {
    cur:  { commission: { NGA: 0.10, NGB: 0.10 }, payment: 0.05, service: 0.03, fixed: 0 },
    next: { commission: { NGA: 0.12, NGB: 0.13 }, payment: 0.05, service: 0.03, fixed: 3000 },
    effective: '01/12/2026', announced: '05/11/2026',
    shipping: 'Hỗ trợ phí ship qua gói Freeship Xtra (6%, tối đa 50.000đ/sp)',
    returns: 'Trả hàng 15 ngày, người bán chịu phí ship hoàn nếu lỗi sản phẩm',
    promo: 'Flash Sale: giảm tối thiểu 10%, đánh giá shop ≥ 4.5',
    ads: 'Shopee Ads CPC, gói hỗ trợ người bán mới 3 tháng',
  },
  TTK: {
    cur:  { commission: { NGA: 0.08, NGB: 0.09 }, payment: 0.04, service: 0.03, fixed: 0 },
    next: { commission: { NGA: 0.08, NGB: 0.09 }, payment: 0.05, service: 0.03, fixed: 0 },
    effective: '15/12/2026', announced: '10/11/2026',
    shipping: 'Phí vận chuyển theo đối tác, chương trình Freeship 5%',
    returns: 'Trả hàng 7 ngày, phí hoàn theo nguyên nhân',
    promo: 'Flash Sale/Live: giảm tối thiểu 15%, phí chương trình 2%',
    ads: 'GMV Max, ngân sách tối thiểu 200.000đ/ngày',
  },
  LAZ: {
    cur:  { commission: { NGA: 0.09, NGB: 0.10 }, payment: 0.04, service: 0.03, fixed: 3000 },
    next: null,
    effective: '—', announced: '—',
    shipping: 'Freeship Max 5.5%, tối đa 40.000đ/sp',
    returns: 'Trả hàng 15 ngày (LazMall 30 ngày)',
    promo: 'Mega Sale: giảm tối thiểu 10%, cần tham gia LazFlash',
    ads: 'Sponsored Discovery CPC',
  },
};

// Hệ số chi phí quảng cáo theo sàn (TikTok thường tốn QC hơn)
const ADS_FACTOR = { SHO: 1, TTK: 1.6, LAZ: 0.8 };

const SKUS = [
  { sku: 'NGB-SRM-01', name: 'Sữa rửa mặt dịu nhẹ 150ml', ind: 'NGB', price: 200000, cost: 100000, pack: 5000, ship: 8000, ads: 12000, voucher: 6000, stock: 1200, sold: { SHO: 420, TTK: 380, LAZ: 160 }, ret: 0.03 },
  { sku: 'NGB-SER-02', name: 'Serum Vitamin C 30ml', ind: 'NGB', price: 320000, cost: 150000, pack: 6000, ship: 8000, ads: 22000, voucher: 10000, stock: 800, sold: { SHO: 260, TTK: 310, LAZ: 90 }, ret: 0.04 },
  { sku: 'NGB-KCN-03', name: 'Kem chống nắng SPF50', ind: 'NGB', price: 180000, cost: 95000, pack: 5000, ship: 8000, ads: 14000, voucher: 8000, stock: 1500, sold: { SHO: 510, TTK: 290, LAZ: 210 }, ret: 0.02 },
  { sku: 'NGB-SON-04', name: 'Son kem lì Velvet', ind: 'NGB', price: 120000, cost: 62000, pack: 4000, ship: 7000, ads: 10000, voucher: 5000, stock: 2000, sold: { SHO: 640, TTK: 720, LAZ: 150 }, ret: 0.05 },
  { sku: 'NGB-TON-05', name: 'Toner cân bằng 200ml', ind: 'NGB', price: 150000, cost: 98000, pack: 5000, ship: 8000, ads: 9000, voucher: 6000, stock: 600, sold: { SHO: 180, TTK: 90, LAZ: 70 }, ret: 0.03 },
  { sku: 'NGA-AOT-01', name: 'Áo thun cotton basic', ind: 'NGA', price: 159000, cost: 72000, pack: 3000, ship: 9000, ads: 11000, voucher: 6000, stock: 2500, sold: { SHO: 820, TTK: 950, LAZ: 260 }, ret: 0.06 },
  { sku: 'NGA-QJE-02', name: 'Quần jean ống suông', ind: 'NGA', price: 389000, cost: 190000, pack: 5000, ship: 12000, ads: 30000, voucher: 15000, stock: 700, sold: { SHO: 210, TTK: 180, LAZ: 95 }, ret: 0.08 },
  { sku: 'NGA-VAY-03', name: 'Váy hoa midi', ind: 'NGA', price: 299000, cost: 150000, pack: 5000, ship: 10000, ads: 26000, voucher: 12000, stock: 450, sold: { SHO: 160, TTK: 240, LAZ: 60 }, ret: 0.09 },
  { sku: 'NGA-SMI-04', name: 'Sơ mi linen nam', ind: 'NGA', price: 279000, cost: 130000, pack: 4000, ship: 10000, ads: 18000, voucher: 9000, stock: 900, sold: { SHO: 300, TTK: 150, LAZ: 140 }, ret: 0.05 },
  { sku: 'NGA-TUI-05', name: 'Túi tote canvas', ind: 'NGA', price: 99000, cost: 52000, pack: 3000, ship: 8000, ads: 9000, voucher: 4000, stock: 1100, sold: { SHO: 380, TTK: 410, LAZ: 120 }, ret: 0.04 },
];

// Doanh thu & lợi nhuận 6 tháng gần nhất (triệu đồng) – mô phỏng
const HISTORY = {
  months: ['T6', 'T7', 'T8', 'T9', 'T10', 'T11'],
  revenue: { SHO: [610, 645, 700, 690, 760, 802], TTK: [480, 560, 620, 700, 780, 845], LAZ: [240, 250, 238, 260, 275, 281] },
  profit: { SHO: [92, 97, 104, 99, 112, 116], TTK: [61, 70, 78, 86, 94, 99], LAZ: [38, 39, 36, 41, 43, 44] },
};

// Theo dõi hiệu quả (B14): dự báo vs thực tế, triệu đồng/tuần
const TRACKING = {
  weeks: ['Tuần 1', 'Tuần 2', 'Tuần 3', 'Tuần 4', 'Tuần 5', 'Tuần 6'],
  forecast: [58, 61, 63, 66, 68, 70],
  actual: [55, 60, 65, 64, 69, null],
};

const POLICY_DOCS = [
  { id: 'P-SHO-2611', plat: 'SHO', title: 'Điều chỉnh phí cố định ngành Mỹ phẩm & Thời trang', group: 'Phí cố định/hoa hồng', ind: 'NGA, NGB', effective: '01/12/2026', status: 'upcoming', change: 'Mỹ phẩm 10% → 13%, Thời trang 10% → 12%' },
  { id: 'P-SHO-2612', plat: 'SHO', title: 'Áp dụng phí hạ tầng 3.000đ/đơn', group: 'Phí dịch vụ', ind: 'Tất cả', effective: '01/12/2026', status: 'upcoming', change: '0đ → 3.000đ/đơn' },
  { id: 'P-TTK-2611', plat: 'TTK', title: 'Điều chỉnh phí xử lý giao dịch', group: 'Phí thanh toán', ind: 'Tất cả', effective: '15/12/2026', status: 'upcoming', change: '4% → 5%' },
  { id: 'P-SHO-2607', plat: 'SHO', title: 'Phí cố định ngành Mỹ phẩm (bản cũ gần nhất)', group: 'Phí cố định/hoa hồng', ind: 'NGB', effective: '01/07/2026', status: 'active', change: '8% → 10%' },
  { id: 'P-LAZ-2609', plat: 'LAZ', title: 'Chương trình Freeship Max', group: 'Vận chuyển', ind: 'Tất cả', effective: '01/09/2026', status: 'active', change: '5% → 5.5%' },
  { id: 'P-TTK-2604', plat: 'TTK', title: 'Phí xử lý giao dịch (đã thay thế)', group: 'Phí thanh toán', ind: 'Tất cả', effective: '01/04/2026', status: 'expired', change: '3% → 4%' },
];

const POLICY_GROUPS = ['Phí cố định/hoa hồng', 'Phí thanh toán', 'Phí dịch vụ & chương trình', 'Vận chuyển', 'Hoàn tiền & trả hàng', 'Điều kiện khuyến mãi', 'Quảng cáo & hỗ trợ'];
const INDUSTRIES = { NGA: 'Thời trang', NGB: 'Mỹ phẩm' };
