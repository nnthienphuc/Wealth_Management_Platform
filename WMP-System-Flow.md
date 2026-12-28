# Luồng hoạt động của Wealth Management Platform

Tài liệu này đối chiếu luồng production đang dùng với mã nguồn. Các tên API trong tài liệu đều có tiền tố `/api/v2`.

## 1. Toàn hệ thống

```mermaid
flowchart LR
    U[Người dùng] --> FE[React và Vite trên Vercel<br/>app.nnthienphuc.com]
    FE -->|Đăng nhập Google| G[Google Identity Services]
    G -->|Google ID token| FE
    FE <-->|JSON và JWT WMP| API[ASP.NET Core API trên Render]
    API <-->|EF Core| DB[(Azure SQL<br/>PORTFOLIO_TRACKER_DB)]
    API -->|Ảnh ghi chú| B[Azure Blob Storage]
    API -->|Email chào mừng| R[Resend]
    R --> U
    W[Worker giá chạy trong API] -->|Lấy giá| V[VPS Securities]
    W -->|Lấy giá| C[Binance]
    W -->|Cập nhật MarketPrice| DB
    FE -->|Write a message| P[Portfolio<br/>nnthienphuc.com/#contact]
```

**Luồng request trong app.** Một trang React gọi `axiosInstance`, hàm này gắn `Authorization: Bearer <JWT WMP>`. API kiểm tra JWT trước khi chạy controller. Controller gọi service xử lý nghiệp vụ, service dùng EF Core trực tiếp hoặc qua `UnitOfWork` để đọc và ghi Azure SQL. Kết quả trả về frontend dưới dạng JSON. `InvestorId` lấy từ phiên đã xác thực và được dùng trong các truy vấn danh mục cá nhân.

Điểm vào mã nguồn: [App.jsx](PersonalPortfolioTrackerFE/src/App.jsx), [axiosInstance.js](PersonalPortfolioTrackerFE/src/utils/axiosInstance.js), [Program.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Program.cs), [PortfolioTrackerContext.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Data/PortfolioTrackerContext.cs), [UnitOfWork.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Data/Repositories/UnitOfWork.cs).

## 2. Từ Google đến Dashboard

```mermaid
flowchart TD
    A[Landing page và popup đăng nhập] --> B[Google trả ID token]
    B --> C[POST /Auth/google-login]
    C --> D[API xác minh Google ID token<br/>Tìm hoặc tạo investor]
    D --> E{Investor đã bật MFA?}
    E -->|Chưa bật hoặc tài khoản mới| H[Hoàn tất đăng nhập và cấp JWT WMP]
    E -->|Đã bật| F[API cấp challenge có hạn 5 phút<br/>Popup hiện ô nhập mã 6 số]
    F --> G[POST /Auth/verify-mfa<br/>challenge và mã Authenticator]
    G -->|Mã hợp lệ| H
    G -->|Mã sai hoặc đã dùng| I[Từ chối và ghi nhận lần thử]
    H --> J[Lưu phiên WMP và mở Dashboard]
    J --> K[GET /Dashboard với JWT WMP]
```

1. **Frontend.** [LandingPage.jsx](PersonalPortfolioTrackerFE/src/components/features/landing/LandingPage.jsx) mở popup qua `?signin=1`. [GoogleSignInDialog.jsx](PersonalPortfolioTrackerFE/src/components/features/auth/GoogleSignInDialog.jsx) nhận Google ID token và gọi API. Các URL login, đăng ký, kích hoạt và quên mật khẩu cũ chuyển về popup qua [App.jsx](PersonalPortfolioTrackerFE/src/App.jsx).
2. **Định danh.** [AuthController.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Controllers/AuthController.cs) nhận request. `GoogleLoginAsync` trong [AuthService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs#L46) xác minh token cho đúng Google Client ID và yêu cầu email đã xác minh. Backend ưu tiên tìm bằng `GoogleSubject`, tức `sub` trong token. Với investor cũ chưa liên kết, backend chỉ tự liên kết theo email Gmail hoặc Google Workspace đủ điều kiện. Investor mới được tạo với quyền `Investor` và dùng Dashboard riêng.
3. **Cấp phiên và gửi thư.** `CompleteSignInAsync` cập nhật trạng thái kích hoạt và `LastLoginAt`, gửi email chào mừng VI/EN nếu đây là lần kích hoạt đầu, rồi cấp JWT WMP. [EmailSenderService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/EmailService/EmailSenderService.cs) gửi qua Resend. [authSession.js](PersonalPortfolioTrackerFE/src/utils/authSession.js) lưu token và thông tin phiên trong `localStorage`.
4. **Kiểm tra phiên.** [Program.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Program.cs#L76) kiểm tra JWT và đối chiếu investor với database. Phiên phải có phiên bản MFA phù hợp, và tài khoản đã bật MFA cần có xác nhận TOTP trong JWT. Cùng bước này, API kiểm tra lại điều kiện cấp quyền của phiên Admin.

## 3. MFA nằm ở đâu và làm gì

```mermaid
flowchart TD
    S[Investor → Settings → Security] --> T[GET /Auth/mfa để đọc trạng thái]
    T --> E[Set up MFA và xác nhận tài khoản Google liên kết]
    E --> P[POST /Auth/mfa/setup]
    P --> Q[Tạo khóa TOTP và challenge<br/>Mã hóa khóa trước khi lưu Azure SQL]
    Q --> R[Frontend hiện QR<br/>Authenticator quét và tạo mã 6 số]
    R --> A[POST /Auth/mfa/enable với mã đầu tiên]
    A -->|Hợp lệ| O[MFA On và cấp JWT mới]
    T --> D[Turn off MFA và nhập mã mới]
    D --> X[POST /Auth/mfa/disable]
    X -->|Hợp lệ| F[MFA Off và cấp JWT mới]
```

- **Giao diện.** [SecuritySettingsPage.jsx](PersonalPortfolioTrackerFE/src/components/features/auth/SecuritySettingsPage.jsx) hiển thị trạng thái, gợi ý tài khoản Google đang dùng, dựng QR từ dữ liệu setup và gửi mã xác nhận. Microsoft Authenticator hoặc ứng dụng TOTP tương thích tự sinh mã. WMP kiểm tra trực tiếp mã đó trên API.
- **Bật và tắt.** `StartMfaSetupAsync` yêu cầu Google ID token mới của chính tài khoản liên kết. `VerifyMfaAsync` xác nhận mã khi bật hoặc khi đăng nhập. `DisableMfaAsync` yêu cầu mã mới để tắt. Bật hoặc tắt thành công sẽ đổi `MfaRevision`, khiến JWT của các phiên trước đó hết hiệu lực. [AuthService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs#L102)
- **Dữ liệu.** `MfaSecret` lưu khóa TOTP đã mã hóa bằng AES-GCM. `MfaLastStep` đánh dấu đã bật và lưu bước thời gian của mã đã dùng gần nhất. `MfaChallengeHash` và `MfaChallengeExpiresAt` giữ thông tin phiên xác minh ngắn hạn. `MfaAttempts` và `MfaLockedUntil` quản lý số lần sai và khóa tạm. `AuthVersion` hỗ trợ phát hiện cập nhật đồng thời. Các cột nằm trong `dbo.Investors`. [Migration EF](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Migrations/20261228044500_RequireGoogleAuthenticator.cs), [script Azure](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/RequireGoogleAuthenticator.sql)
- **Chống dùng lại mã.** API từ chối một bước thời gian đã xác nhận. Vì vậy khi vừa dùng mã để bật MFA rồi đăng xuất ngay, hãy lấy mã mới để đăng nhập. Sau 5 lần xác minh thất bại, API khóa tạm 5 phút. [CheckMfaCodeAsync](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs#L176)
- **Cấu hình production.** `Authentication__MfaEncryptionKey` nằm ở Environment của API trên Render. Giá trị này là khóa 32 byte mã hóa Base64, dùng để bảo vệ khóa TOTP trong Azure. Google-only với tài khoản chưa bật MFA không cần đọc khóa này. [CreateSecretProtector](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs#L263)

## 4. Danh mục, giao dịch và giá

| Tính năng | Luồng dữ liệu | Điểm vào mã nguồn |
| --- | --- | --- |
| Dashboard | Đọc tài khoản, holdings, giá gần nhất và giao dịch theo investor để tổng hợp tổng tài sản, tiền mặt, P&L và phân bổ. | [InvestorHomePage.jsx](PersonalPortfolioTrackerFE/src/components/features/portfolio/InvestorHomePage.jsx), [DashboardService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/DashboardService/DashboardService.cs) |
| Accounts | Người dùng quản lý tài khoản theo dõi như tiền mặt, ngân hàng và tài khoản đầu tư qua `/Accounts`. | [AccountPage.jsx](PersonalPortfolioTrackerFE/src/components/features/portfolio/AccountPage.jsx), [AccountService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AccountService/AccountService.cs) |
| My Holdings | Quản lý mã đang theo dõi trong từng tài khoản, xem tổng hợp, giá mục tiêu và ghi chú. Màn hình upload ảnh ghi chú qua `/UploadImage/ticker-note-image`. API trả URL Azure Blob để frontend dùng trong ghi chú. | [HoldingsPage.jsx](PersonalPortfolioTrackerFE/src/components/features/portfolio/HoldingsPage.jsx), [HoldingService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/HoldingService/HoldingService.cs), [UploadImageService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/UploadImageService/UploadImageService.cs) |
| Transactions | Ghi giao dịch vào WMP. Với BUY/SELL, service kiểm tra tài khoản và holdings rồi cập nhật vị thế, số dư và bản ghi giao dịch trong cùng transaction DB. | [TransactionPage.jsx](PersonalPortfolioTrackerFE/src/components/features/portfolio/TransactionPage.jsx), [TransactionService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/TransactionService/TransactionService.cs#L107) |
| Market Tickers | Frontend đọc giá từ API. Worker trên Render lấy giá cổ phiếu từ VPS và giá crypto từ Binance, cập nhật `Tickers.MarketPrice` trong Azure SQL, rồi đợi khoảng 2 phút trước vòng tiếp theo. | [TickerPage.jsx](PersonalPortfolioTrackerFE/src/components/features/portfolio/TickerPage.jsx), [TickerPriceUpdateWorker.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Workers/TickerPriceUpdateWorker.cs) |
| Admin | Chủ tài khoản có cờ `IsAdmin` và đúng email cùng Google `sub` mới nhận role `Admin`. Frontend ẩn trang quản trị và nút thao tác khỏi investor thường. API yêu cầu role `Admin` khi thêm, sửa hoặc xóa Ticker và Ticker Type. | [AdminRoute.jsx](PersonalPortfolioTrackerFE/src/components/shared/AdminRoute.jsx), [TickersController.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Controllers/TickersController.cs#L40), [TickerTypesController.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Controllers/TickerTypesController.cs#L36) |

## 5. Các thay đổi gần đây nằm ở đâu

| Thay đổi | Nơi cần mở khi muốn sửa tiếp |
| --- | --- |
| Landing responsive, VI/EN, Features, Get started, App preview, App information, Contact, liên kết Portfolio và QR Zalo | [LandingPage.jsx](PersonalPortfolioTrackerFE/src/components/features/landing/LandingPage.jsx). Nút Write a message mở form liên hệ trên Portfolio. |
| Google-only, popup đăng nhập, nội dung VI/EN của popup, Get help | [App.jsx](PersonalPortfolioTrackerFE/src/App.jsx), [main.jsx](PersonalPortfolioTrackerFE/src/main.jsx), [GoogleSignInDialog.jsx](PersonalPortfolioTrackerFE/src/components/features/auth/GoogleSignInDialog.jsx), [AuthController.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Controllers/AuthController.cs). |
| MFA tùy chọn và giới hạn Admin | [SecuritySettingsPage.jsx](PersonalPortfolioTrackerFE/src/components/features/auth/SecuritySettingsPage.jsx), [AuthService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs), [Program.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Program.cs), bảng `dbo.Investors`. |
| Welcome email song ngữ, giao diện email, chuyển sang Resend | `CreateWelcomeEmailTemplate` trong [AuthService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/AuthService/AuthService.cs#L353) và [EmailSenderService.cs](PersonalPortfolioTrackerAPI/PersonalPortfolioTracker/Services/EmailService/EmailSenderService.cs). |
| Domain `.com` | Domain frontend nằm ở Vercel, origin đăng nhập nằm trong Google Authorized JavaScript origins. `VITE_API_URL` trỏ frontend tới API, `Urls__FrontendBaseUrl` tạo liên kết trong email, `VITE_CONTACT_EMAIL` ghi đè email công khai trên landing khi cần. Chính sách CORS trong `Program.cs` hiện dùng `AllowAnyOrigin`. |

**Đã thấy trên production.** Tài khoản mới đăng nhập Google, hiện role `Investor` và nhận thư song ngữ trong Inbox ở lần thử đã ghi nhận. Tài khoản Admin bật MFA, đăng xuất, đăng nhập lại, qua bước nhập mã rồi vào Dashboard. Các lần gửi mã bị từ chối xuất hiện dưới dạng `403`, và lần xác thực thành công trả `200`.
