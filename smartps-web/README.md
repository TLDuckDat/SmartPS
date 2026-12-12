# SmartPS Web – Cổng thông tin & Quản trị Bãi đỗ xe Thông minh

**SmartPS Web** là hệ thống web thuộc dự án **SmartPS**, hoạt động song song với ứng dụng Desktop (WPF) và dùng chung cơ sở dữ liệu SQL Server. Hệ thống phục vụ đồng thời 3 nhóm đối tượng: **khách vãng lai** (tra cứu công khai), **cư dân / khách hàng** (cổng tự phục vụ) và **ban quản trị / nhân viên** (vận hành, duyệt đơn, báo cáo và cấu hình hệ thống).

---

## 1. Kiến trúc & Công nghệ

Hệ thống web được tách thành 2 phần chính:

### Frontend (`smartps-web`)
- **Framework**: Angular 21 (Standalone Components, Lazy-loading theo từng khu vực)
- **Giao diện**: Angular Material, font `Be Vietnam Pro`
- **Quản lý trạng thái**: `@ngrx/signals`
- **Đa ngôn ngữ (i18n)**: Transloco — hỗ trợ **Tiếng Việt (`vi`)**, **English (`en`)** và **日本語 (`ja`)**
- **Thời gian thực (Realtime)**: `@microsoft/signalr` kết nối `/hubs/operations` để tự động cập nhật Dashboard, Sơ đồ bãi và Lượt gửi xe khi có xe vào/ra từ Desktop
- **API Client**: Tự động sinh từ OpenAPI (`ng-openapi-gen` vào `src/app/api/`, được `.gitignore` và tự động tạo lại khi chạy `npm ci` / `npm start` / `npm run build`)

### Backend (`SmartPS.Web.*`)
- **Framework**: ASP.NET Core (.NET 10) – Minimal APIs (`SmartPS.Web.Api`)
- **Kiến trúc phân lớp**:
  - `SmartPS.Core`: Lõi nghiệp vụ, Entity, `SmartPsDbContext` và Migrations dùng chung với bản Desktop
  - `SmartPS.Web.Application`: Xử lý nghiệp vụ theo tính năng (`Admin`, `Auth`, `Portal`, `Public`, `Registrations`)
  - `SmartPS.Web.Infrastructure`: Triển khai hạ tầng, truy cập dữ liệu và dịch vụ bên ngoài
  - `SmartPS.Web.Api`: Khai báo Endpoints, bảo mật, middleware, OpenAPI và các lệnh CLI vận hành
- **Cơ sở dữ liệu**: SQL Server / LocalDB qua Entity Framework Core 10
- **Ghi log**: Serilog

---

## 2. Các khu vực chức năng

### A. Khu vực Công khai (`/`)
Dành cho mọi người dùng không cần đăng nhập:
- **Trang chủ (`/`)**: Giới thiệu hệ thống bãi đỗ xe thông minh SmartPS và bảng giá công khai.
- **Tra cứu lượt gửi xe & vé tháng (`/lookup`)**: Tra cứu bằng mã vé + 4 ký tự cuối biển số.
- **Giới thiệu & thông tin**: Dịch vụ (`/services`), Giới thiệu (`/about`), Tin tức (`/news`), Tuyển dụng (`/careers`).
- **Pháp lý**: Chính sách quyền riêng tư (`/privacy`) và Điều khoản sử dụng (`/terms`).

### B. Cổng Khách hàng (`/portal`)
Dành cho cư dân và khách hàng có tài khoản (đăng nhập bằng **Email** tại `/login`, đăng ký mới tại `/register`, khôi phục mật khẩu tại `/forgot-password`). Mọi dữ liệu đều được máy chủ lọc chặt chẽ theo tài khoản đang đăng nhập:

| Đường dẫn | Chức năng |
|---|---|
| `/portal/dashboard` | Tổng quan tình trạng vé tháng, xe và hoạt động gần đây |
| `/portal/tickets` | Xem và quản lý danh sách vé tháng đang sở hữu |
| `/portal/registrations` | Theo dõi danh sách đơn đăng ký vé tháng đã gửi |
| `/portal/registrations/new` | Tạo mới đơn đăng ký vé tháng trực tuyến |
| `/portal/registrations/:requestCode` | Xem chi tiết tiến độ xử lý từng đơn đăng ký |
| `/portal/vehicles` | Quản lý danh sách phương tiện của bản thân |
| `/portal/sessions` | Xem lịch sử các lượt gửi xe vào/ra |
| `/portal/notifications` | Nhận thông báo từ hệ thống |
| `/portal/account` | Quản lý thông tin tài khoản cá nhân |

### C. Khu Quản trị (`/admin`)
Dành cho Admin, Manager và Nhân viên có quyền `Web.AdminPortal` (đăng nhập bằng **Tên đăng nhập** tại `/admin/login`). Mỗi phân khu được bảo vệ bởi phân quyền chi tiết ở cả giao diện và API:

| Nhóm | Đường dẫn | Chức năng |
|---|---|---|
| **Vận hành bãi xe** | `/admin/dashboard` | Bảng tổng quan hoạt động bãi xe |
| | `/admin/parking-map` | Theo dõi sơ đồ bãi đỗ xe |
| | `/admin/sessions` | Quản lý và tra cứu lượt gửi xe vào/ra |
| | `/admin/shifts` | Quản lý ca trực và đối soát |
| | `/admin/incidents` | Ghi nhận và xử lý sự cố |
| **Khách hàng & Vé** | `/admin/registrations` | Tiếp nhận, xem chi tiết và phê duyệt đơn đăng ký vé tháng |
| | `/admin/customers` | Quản lý hồ sơ khách hàng |
| | `/admin/households` | Quản lý hộ dân |
| | `/admin/tickets` | Quản lý vé tháng toàn hệ thống |
| | `/admin/blacklist` | Quản lý danh sách đen phương tiện |
| **Báo cáo & Kiểm toán** | `/admin/reports` | Thống kê, biểu đồ và báo cáo doanh thu/lưu lượng |
| | `/admin/audit` | Tra cứu nhật ký kiểm toán hệ thống |
| **Hệ thống** | `/admin/users` | Quản lý tài khoản nhân viên |
| | `/admin/customer-accounts` | Quản lý tài khoản cổng khách hàng |
| | `/admin/roles` | Cấu hình vai trò và phân quyền chi tiết |
| | `/admin/pricing` | Quản lý bảng giá gửi xe |
| | `/admin/settings` | Cấu hình hệ thống |
| | `/admin/account` | Hồ sơ cá nhân, mật khẩu và bảo mật MFA |

---

## 3. Bảo mật & Thanh toán

- **Tách biệt phiên đăng nhập**: Phiên của Khách hàng (`Customer`) và Nhân viên (`Staff` / `StaffPending`) hoàn toàn tách biệt.
- **Chuẩn hoá tài khoản/mật khẩu & độ dài tối thiểu 6 ký tự**: Tài khoản/email tự động bỏ khoảng trắng thừa và đưa về chữ thường; mật khẩu tự động cắt khoảng trắng đầu/cuối, gộp khoảng trắng thừa và chuyển về chữ thường (đồng bộ cả Web và Desktop, tự nâng cấp hash cũ khi đăng nhập). Mật khẩu yêu cầu tối thiểu **6 ký tự** và vẫn kiểm tra chống mật khẩu rò rỉ/phổ biến (HIBP).
- **Xác thực hai lớp (MFA/TOTP) bắt buộc cho quản trị**: Hoạt động theo chuẩn RFC 6238 offline (`Otp.NET` + `QRCoder`). Khi nhân viên đăng nhập web lần đầu tại `/admin/login`, hệ thống yêu cầu đổi mật khẩu tạm (nếu có), quét QR bằng Google Authenticator / Microsoft Authenticator và lưu bộ **10 mã khôi phục (Recovery codes)** với nút **Tải về file `.txt`** hoặc sao chép (hỗ trợ cả khi tạo lại mã ở `/admin/account`).
- **Chống tấn công web**:
  - Bảo vệ CSRF/XSRF qua token cookie (`XsrfTokens`).
  - Giới hạn tần suất request (`RateLimitPolicies`) riêng cho nhóm đăng nhập và toàn hệ thống.
  - Tự động gắn các HTTP Security Headers (`SecurityHeadersMiddleware`).
  - Hỗ trợ đọc IP thật khi triển khai sau Cloudflare (`BehindCloudflare`).
- **Bảo vệ dữ liệu nhạy cảm**: Số CCCD được mã hóa bằng cặp khóa riêng (`IdentityCardProtector`), hỗ trợ tạo khóa và sao lưu ngoại tuyến qua CLI.
- **Thanh toán VietQR (PayOS)**: Tích hợp tạo giao dịch và nhận webhook xác nhận thanh toán (`PaymentWebhookEndpoints`), có chế độ giả lập (`PayOS:UseMock = true`) để thử nghiệm nội bộ.

---

## 4. Hướng dẫn chạy nhanh (Môi trường phát triển)

### Yêu cầu
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Node.js (khuyến nghị `>= 24.0.0`, có thể chạy dev trên Node 22) và npm
- SQL Server / SQL Server LocalDB

### Khởi chạy Backend API (`https://localhost:7180`)
```powershell
# (Tuỳ chọn) Chạy migration & seed dữ liệu ban đầu
dotnet run --project SmartPS.Web.Api -- --migrate

# Khởi chạy API
dotnet run --project SmartPS.Web.Api --launch-profile https
```

### Khởi chạy Frontend Angular (`http://localhost:4200`)
```powershell
cd smartps-web
npm ci
npm start
```
Frontend dev server tự động proxy các request `/api` và WebSocket `/hubs` sang `https://localhost:7180` theo cấu hình trong `proxy.conf.json`. Thư mục `src/app/api/` được tự động sinh từ `openapi/smartps-api.json` qua hook `postinstall` / `prestart` / `prebuild` (có thể chạy thủ công bất cứ lúc nào bằng `npm run api:generate`).

### Tài khoản mặc định
- **Quản trị (`/admin/login`)**: `admin` / `Admin@123` *(yêu cầu bật MFA ở lần đăng nhập đầu tiên)*
- **Khách hàng (`/login`)**: Đăng ký mới tại `/register`

### Các lệnh CLI hỗ trợ của `SmartPS.Web.Api`
| Lệnh | Công dụng |
|---|---|
| `--migrate` | Áp dụng EF Core migrations, seed dữ liệu và mã hóa CCCD cũ |
| `--create-staff <username> <role>` | Tạo tài khoản nhân viên web mới kèm mật khẩu tạm dùng một lần |
| `--init-keys` | Khởi tạo bộ khóa mã hóa CCCD trên máy chủ |
| `--export-desktop-keys <file>` | Xuất gói khóa công khai cho máy trạm Desktop (cần biến môi trường `SMARTPS_KEYS_PASSWORD`) |
| `--backup-keys <file>` | Xuất gói sao lưu đầy đủ khóa mã hóa để lưu trữ ngoại tuyến |
