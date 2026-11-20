// Hằng số giao diện dùng chung. Mọi dữ liệu kinh doanh/chính sách lấy từ backend (/api/...).
const PLATFORMS = {
  SHO: { name: 'Shopee', short: 'SHO', color: '#ee4d2d' },
  TTK: { name: 'TikTok Shop', short: 'TTK', color: '#0f172a' },
  LAZ: { name: 'Lazada', short: 'LAZ', color: '#2563eb' },
};
const PKEYS = ['SHO', 'TTK', 'LAZ'];
const POLICY_GROUPS = ['Phí cố định/hoa hồng', 'Phí thanh toán', 'Phí dịch vụ & chương trình', 'Vận chuyển', 'Hoàn tiền & trả hàng', 'Điều kiện khuyến mãi', 'Quảng cáo & hỗ trợ'];
const FEE_TYPES = { commission: 'Phí cố định/hoa hồng', payment: 'Phí thanh toán', service: 'Phí dịch vụ', fixed: 'Phí cố định/đơn (đồng)' };
