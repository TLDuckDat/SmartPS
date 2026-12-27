# SmartPS – Hệ thống quản lý bãi đỗ xe thông minh

SmartPS là hệ thống quản lý bãi đỗ xe thông minh gồm **ứng dụng desktop (WPF, .NET 10)** để vận hành tại cổng và **cổng web (ASP.NET Core 10 + Angular 21)** cho tra cứu công khai, cổng cư dân/khách hàng và khu quản trị từ xa — dùng chung một lõi nghiệp vụ và cơ sở dữ liệu SQL Server.

## Tính năng chính

| Nhóm | Mô tả |
|---|---|
| **Cổng vào/ra (Desktop)** | Soát vé xe vào, xe ra, tính cước, chặn xe trong danh sách đen, hiển thị nhãn cư dân, nhận diện biển số (OCR) có ngưỡng tin cậy `< 80%` (chặn tự mở cổng & lưu mẫu sửa biển số cục bộ) |
| **Bảng giá** | Tính cước theo chu kỳ 24h, ân hạn, phụ phí qua đêm, giá vượt định mức; lưu phiên bản bảng giá và bản chụp giá khi xe ra |
| **Thanh toán** | Tiền mặt và VietQR qua PayOS (có chế độ Mock để chạy thử), webhook xác nhận thanh toán |
| **Khách hàng & Vé tháng** | Hộ dân, khách hàng, phương tiện, vé tháng (cấp, gia hạn, đổi biển, khoá/huỷ), lịch sử vé, danh sách đen, import hộ dân và phương tiện |
| **Cổng khách hàng (Web)** | Tra cứu lượt gửi & vé tháng công khai, đăng ký tài khoản email OTP, liên kết hồ sơ bằng CCCD/biển số, đăng ký/gia hạn/đổi biển vé tháng trực tuyến kèm ảnh giấy đăng ký xe, theo dõi lịch sử & thông báo |
| **Khu quản trị (Web)** | Tổng quan bãi xe (có cảnh báo vé sắp hết hạn, xe gửi quá 48h, ca trực cần kiểm tra), sơ đồ bãi, đồng bộ thời gian thực Desktop → Web qua SignalR, duyệt đơn đăng ký vé tháng online, quản lý khách hàng/hộ dân/vé tháng/danh sách đen/ca trực/sự cố, báo cáo, nhật ký kiểm toán và phân quyền |
| **Ca trực & Giao dịch** | Mở/đóng ca, đối soát, điều chỉnh, duyệt ca; tra cứu giao dịch theo ngày, trạng thái, phương thức, ca |
| **Báo cáo** | Biểu đồ, KPI, xem trước, in và xuất Excel/CSV/PDF |
| **Bảo mật & Phân quyền** | Vai trò Admin, Manager, Operator, phân quyền chi tiết; nhật ký kiểm toán chống sửa/xoá có kiểm tra toàn vẹn; MFA (TOTP RFC 6238) bắt buộc cho quản trị web kèm tải file `.txt` mã khôi phục; mã hoá CCCD; mật khẩu tối thiểu 6 ký tự, chuẩn hoá chữ thường & loại bỏ khoảng trắng thừa đồng bộ Desktop và Web |
| **Khác** | Sự cố, cấu hình hệ thống, hồ sơ cá nhân, ghi nhớ đăng nhập (Windows DPAPI), đa ngôn ngữ (Tiếng Việt, English, 日本語) |

## Công nghệ

- **Desktop & Core:** .NET 10, WPF (MVVM), Entity Framework Core 10 + SQL Server (mặc định LocalDB), BCrypt.Net-Next, QRCoder, LiveCharts2
- **Web Backend:** ASP.NET Core 10 Minimal APIs (`SmartPS.Web.Api`), SignalR (`/hubs/operations`), Serilog, Scalar/OpenAPI, Otp.NET (TOTP), QuestPDF
- **Web Frontend:** Angular 21 (`smartps-web`), Angular Material, `@ngrx/signals`, `@microsoft/signalr`, Transloco (i18n `vi` / `en` / `ja`), `ng-openapi-gen`

## Yêu cầu

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server LocalDB (cài kèm Visual Studio, hoặc qua SQL Server Express), hoặc một SQL Server khác
- [Node.js](https://nodejs.org/) (khuyến nghị `>= 24.0.0`, có thể chạy dev trên Node 22) và npm *(nếu chạy cổng web)*

## Cài đặt và chạy

```bash
git clone https://github.com/TLDuckDat/SmartPS.git
cd SmartPS
dotnet restore
dotnet run --project SmartPS
```

Ở lần chạy đầu tiên, ứng dụng tự áp dụng migrations và chạy `seed_data.sql` để tạo quyền, vai trò, tài khoản mặc định và dữ liệu bãi xe. Chạy lại nhiều lần không bị trùng dữ liệu.

### Tài khoản mặc định

| Tên đăng nhập | Mật khẩu | Vai trò |
|---|---|---|
| `admin` | `Admin@123` | Admin |

Hãy đổi mật khẩu sau khi đăng nhập lần đầu.

## Cấu hình

Cấu hình chung nằm trong [SmartPS/appsettings.json](SmartPS/appsettings.json). Không sửa file này cho cấu hình riêng của máy bạn. Hãy tạo `SmartPS/appsettings.local.json` (đã được git bỏ qua) từ file mẫu [appsettings.local.json.example](SmartPS/appsettings.local.json.example). File local sẽ ghi đè lên `appsettings.json`.

Ví dụ dùng SQL Server Express và khoá PayOS thật:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=.\\SQLEXPRESS;Database=SmartPS;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "PayOS": {
    "UseMock": false,
    "ClientId": "...",
    "ApiKey": "...",
    "ChecksumKey": "..."
  }
}
```

| Khoá | Ý nghĩa |
|---|---|
| `ConnectionStrings:DefaultConnection` | Chuỗi kết nối SQL Server (mặc định `(localdb)\MSSQLLocalDB`, database `SmartPS`) |
| `PayOS:UseMock` | `true` để giả lập thanh toán, không gọi PayOS thật |
| `PayOS:ClientId`, `ApiKey`, `ChecksumKey` | Khoá PayOS, **không commit lên git** |
| `PaymentWebhook:Prefix` | Địa chỉ ứng dụng lắng nghe webhook thanh toán |

## Database và migrations

Dự án dùng công cụ `dotnet-ef` cục bộ (khai báo trong `SmartPS/dotnet-tools.json`).

`SmartPsDbContext` và migrations nằm ở project `SmartPS.Core`; ứng dụng WPF là startup project (đọc `appsettings*.json`).

```bash
cd SmartPS
dotnet tool restore

# Tạo migration mới sau khi đổi model (migration được tạo trong SmartPS.Core/Migrations)
dotnet ef migrations add TenMigration --project ../SmartPS.Core

# Áp dụng migrations thủ công (ứng dụng cũng tự áp dụng khi khởi động)
dotnet ef database update --project ../SmartPS.Core
```

Khi hai nhánh cùng thêm migration, sau khi merge hãy kiểm tra không còn thay đổi model chờ:

```bash
dotnet ef migrations has-pending-model-changes --project ../SmartPS.Core
```

## Cổng web (SmartPS.Web.Api + smartps-web)

Cổng web chạy song song bản desktop và dùng chung cơ sở dữ liệu SQL Server, hỗ trợ đồng bộ thời gian thực Desktop → Web Admin qua **SignalR** (chi tiết tính năng & đường dẫn xem thêm tại [smartps-web/README.md](smartps-web/README.md)).

### Chạy môi trường phát triển

```powershell
# (Tuỳ chọn) Áp dụng migrations, seed dữ liệu mặc định và mã hoá CCCD cũ
dotnet run --project SmartPS.Web.Api -- --migrate

# (Tuỳ chọn) Tạo tài khoản nhân viên quản trị web đầu tiên (in mật khẩu tạm chữ thường)
dotnet run --project SmartPS.Web.Api -- --create-staff admin.web Admin

# Khởi chạy Backend API (https://localhost:7180)
dotnet run --project SmartPS.Web.Api --launch-profile https

# Ở terminal khác: khởi chạy Frontend Angular (http://localhost:4200, proxy /api và /hubs sang :7180)
cd smartps-web
npm ci
npm start
```

> **Lưu ý về API client tự sinh (`smartps-web/src/app/api/`):** Thư mục này không được commit lên Git (đã đưa vào `.gitignore`) và sẽ được tự động sinh từ `smartps-web/openapi/smartps-api.json` khi bạn chạy `npm ci` / `npm install`, `npm start`, `npm run build` hoặc `npm run lint`. Nếu chỉ vừa `git pull` mà chưa chạy các lệnh trên, hãy chạy `npm run api:generate` trong thư mục `smartps-web`.

> Để chạy thử tách biệt hoàn toàn với DB chính, có thể đặt biến môi trường `$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=SmartPS_WebDev;Trusted_Connection=True;TrustServerCertificate=True"` trước khi chạy API.

### Nạp dữ liệu mẫu kiểm thử (tuỳ chọn)

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -d SmartPS -E -C -f 65001 -i SmartPS\sample_data.sql
dotnet run --project SmartPS.Web.Api -- --migrate   # mã hoá toàn bộ CCCD mẫu vừa nạp
```

### Quy ước tài khoản, mật khẩu & MFA trên Web
- **Chuẩn hoá tự động:** Tên đăng nhập/email tự động bỏ khoảng trắng thừa và chuyển chữ thường; mật khẩu tự động cắt khoảng trắng đầu/cuối, gộp khoảng trắng liên tiếp và chuyển chữ thường (đồng bộ cả Desktop và Web; tự động nâng cấp hash cũ ở lần đăng nhập kế tiếp).
- **Độ dài mật khẩu:** Tối thiểu **6 ký tự** (kèm kiểm tra mật khẩu phổ biến/rò rỉ).
- **Xác thực hai lớp (MFA/TOTP):** Bắt buộc với nhân viên đăng nhập `/admin/login`. Quét mã QR bằng Google/Microsoft Authenticator (chuẩn RFC 6238 offline), sau đó lưu bộ **10 mã khôi phục** bằng cách **tải file `.txt`** hoặc sao chép.

Lệnh CLI khác của `SmartPS.Web.Api`: `--init-keys` (tạo khoá mã hoá CCCD), `--export-desktop-keys <file>` / `--backup-keys <file>` (mật khẩu gói trong `SMARTPS_KEYS_PASSWORD`). Máy trạm desktop nhập khoá bằng `SmartPS.exe --import-keys <file>`.

## Cấu trúc thư mục

```
SmartPS/
├── SmartPS.Core/               # Lõi nghiệp vụ dùng chung desktop + web (net10.0, không phụ thuộc WPF)
│   ├── Constants/              # Hằng số quyền, action nhật ký
│   ├── Data/                   # DbContext, cấu hình entity, khởi tạo DB
│   ├── DTOs/                   # Đối tượng truyền dữ liệu
│   ├── Migrations/             # EF Core migrations
│   ├── Models/                 # Entity (Auth, Parking, Payment, Portal, Shifts, Audit, ...)
│   ├── Services/               # Nghiệp vụ & bảo mật (Auth, CredentialNormalizer, Pricing, Payment, Reports, ...)
│   └── seed_data.sql           # Dữ liệu khởi tạo mặc định
├── SmartPS/                    # Ứng dụng Desktop WPF
│   ├── Resources/Languages/    # Chuỗi đa ngôn ngữ (vi-VN, en-US, ja-JP)
│   ├── Services/               # Dịch vụ desktop (Dialog, Audio, OCR, Camera, DPAPI, ...)
│   ├── ViewModels/             # MVVM ViewModel
│   ├── Views/                  # Giao diện XAML
│   └── sample_data.sql         # Script nạp dữ liệu mẫu kiểm thử
├── SmartPS.Web.Api/            # ASP.NET Core 10 Minimal APIs, SignalR Hub, bảo mật, middleware, CLI
├── SmartPS.Web.Application/    # Nghiệp vụ cổng web (Auth, Portal, Registrations, Admin)
├── SmartPS.Web.Infrastructure/ # Hạ tầng web (TOTP, QRCoder, HIBP, Email, PDF, Upload)
├── smartps-web/                # Frontend Angular 21 (xem smartps-web/README.md)
├── scripts/                    # Script kiểm tra (verify.ps1), sao lưu và triển khai
└── SmartPS.slnx
```

## Quy ước làm việc với git

- Nhánh chính: `main` (chỉ chứa mã nguồn sản phẩm chính; bộ kiểm thử tự động được lưu trên nhánh `feature/web-portal`). Làm tính năng trên nhánh riêng: `feature/...`, `feat/...`, `fix/...`.
- Commit theo dạng Conventional Commits, ví dụ `feat(customers): ...`, `fix(pricing): ...`.
- Trước khi tạo pull request: `dotnet build SmartPS.slnx` không lỗi và `smartps-web` pass `npm run lint` + `npm run build`.
- Không commit `appsettings.local.json`, khoá PayOS, chuỗi kết nối máy cá nhân, file tài liệu nội bộ (`.pdf`, `.doc*`, `.md` ngoài `README.md`), khoá mã hoá (`.keys`) hay file mã khôi phục MFA.

## Vé tháng và xác minh xe ra bằng QR

WPF và Web phải dùng cùng cơ sở dữ liệu đã áp dụng migration `20261226154948_ExitAndMonthlyPolicy`. Cập nhật đồng bộ các máy trạm. Vào Cài đặt, nhập URL HTTPS của cổng khách mà điện thoại truy cập được, kiểm tra các tỷ lệ theo loại xe và cấu hình đầu đọc gửi Enter sau mã QR. Nếu bỏ trống địa chỉ Web, quầy sử dụng vé giấy.

Khách lượt quét mã nhận vé trên màn hình cổng, lưu PNG và xuất trình ảnh khi ra. Vé tháng dùng QR động trong mục xe đang gửi. Nhân viên kiểm tra mã ở cả chế độ tự động và thủ công. Khi có sự cố, khóa phiên và chuyển quản lý xác minh.

Ở làn ra có thể quét mã, dán mã hoặc bấm **Chọn ảnh QR** để chọn ảnh vé đã lưu. App hiện biển số của mã và so với xe đã chọn hoặc ảnh xe ra, không khớp thì không cho ra.

### Trang mã lấy xe để demo

Để thử làn ra mà không có máy quét, chạy từ thư mục gốc:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/demo-qr.ps1
```

Lệnh này mở app và trang `demo_qr/Ma_lay_xe.html`. Xe mới tự hiện trong trang sau vài giây, kèm nút chép mã và ảnh QR lưu trong `demo_qr/qr`. Khi chưa có cổng web, để trống địa chỉ Web trong Cài đặt hoặc chọn in vé QR giấy cho khách lượt.

- Mỗi máy có dữ liệu và mã riêng. Mã của máy này không dùng được trên máy khác, trừ khi dùng chung cơ sở dữ liệu.
- Xe đã vào bãi trước khi bật trang thì không có mã, vì hệ thống chỉ lưu dấu băm.
- Muốn bật khi chạy app theo cách khác hoặc chạy web, đặt `DemoCodes:Folder` là đường dẫn thư mục trong cấu hình.
- Trang chứa mã lấy xe dạng rõ. Tính năng mặc định tắt, chỉ dùng để demo, không bật ở bãi xe thật và không commit thư mục này.
