# NexusRemote - Ứng Dụng All-In-One Remote Desktop & Interactive Terminal (C# .NET)

**NexusRemote** là phần mềm điều khiển máy tính từ xa và quản lý phiên tập trung mã nguồn mở hiện đại, được xây dựng theo kiến trúc **All-In-One (1 file thực thi duy nhất `NexusRemote.exe`)** tương tự như AnyDesk / RustDesk, tích hợp **Interactive Terminal đạt trải nghiệm như VS Code Integrated Terminal**.

---

## Tính Năng Terminal Tương Tự VS Code Integrated Terminal

1. **PTY / Pseudo Console Thực Thụ (Windows ConPTY API & Linux PTY)**:
   - Thay vì cơ chế request/response dòng lệnh truyền thống, Agent khởi tạo một **Windows Pseudo Console (ConPTY)** chính thức từ hệ điều hành.
   - Duy trì một interactive shell session thực sự: hỗ trợ **PSReadLine**, **Tab Autocomplete**, màu sắc syntax highlighting, progress bar, `python -i`, `node`, `git commit` interactive, `nano`, `vim`.

2. **Terminal UI Dạng Terminal Emulator (Gõ trực tiếp vào màn hình)**:
   - **Bỏ ô input rời**: Người dùng click vào màn hình Terminal đen và gõ trực tiếp như trong VS Code / Windows Terminal.
   - Bắt và truyền tức thời từng phím bấm: chữ cái, phím `Tab` (tự động hoàn thành lệnh/đường dẫn), phím mũi tên `Up / Down` (duyệt lịch sử lệnh), `Backspace`, `Enter`, `Ctrl+C` (ngắt tiến trình), `Ctrl+L` (xoá màn hình).
   - Bộ phân tích cú pháp mã màu **ANSI / VT100 (xterm-256color)** và hiển thị con trỏ `█` nhấp nháy thời gian thực.
   - Tự động đo kích cỡ (Columns x Rows) khi phóng to/thu nhỏ và gửi lệnh resize về ConPTY của Agent.

3. **Quản Lý Nhiều Phiên Terminal (Multi-Terminal Sessions)**:
   - Hỗ trợ mở cùng lúc nhiều tab Terminal trên **cùng một remote machine** (nút `+ New Shell`: mở thêm `PowerShell #1`, `PowerShell #2`, `Bash`).
   - Có thể mở và duy trì đồng thời các phiên terminal tới **nhiều remote machine khác nhau**.
   - Dễ dàng chuyển đổi, đổi tên, đóng hoặc huỷ (kill) từng phiên terminal độc lập.

---

## Kiến Trúc Tổng Thể

```
┌────────────────────────────────────────────────────────┐
│               NexusRemote Client (UI)                  │
│                                                        │
│  ┌──────────────────────────────────────────────────┐  │
│  │  Multi-Terminal Tabs: [Terminal 1] [Terminal 2] +│  │
│  ├──────────────────────────────────────────────────┤  │
│  │  Terminal Emulator Canvas (ANSI / VT100 Renderer)│  │
│  │  PS C:\Users\User> dir                           │  │
│  │  (Gõ phím trực tiếp, tab autocomplete, màu sắc)  │  │
│  └──────────────────────────┬───────────────────────┘  │
│                             │ Raw Key Bytes (a, \t, \r, \x1b[A)
│                             ▼
│                   TerminalSessionClient                │
│                             │ NXR1 Network Packet
└─────────────────────────────┼──────────────────────────┘
                              │ TCP / P2P Stream
                              ▼
┌────────────────────────────────────────────────────────┐
│               NexusRemote Agent (Daemon)               │
│                                                        │
│                   Network Listener                     │
│                             │
│                             ▼
│                TerminalSessionManager                  │
│             (Quản lý nhiều phiên Shell)                │
│                             │
│                             ▼
│               ConPTY (Windows Pseudo Console)          │
│               / Linux forkpty PTY Interop              │
│                             │
│                             ▼
│            PowerShell.exe / Cmd.exe / /bin/bash        │
└────────────────────────────────────────────────────────┘
```

---

## Hướng Dẫn Sử Dụng Nhanh

### 1. Chạy Ứng Dụng Hoàn Chỉnh (Đã Build Sẵn)
Mở thư mục `publish/` và click đúp:
👉 `publish\NexusRemote.exe`

- Máy tính của bạn sẽ tự động hiển thị **Your ID**, **LAN IP Address**, và **Mật khẩu** ở card **"This Device (Máy này)"** bên trái và sẵn sàng nhận kết nối.
- Bấm nút **"Copy"** cạnh LAN IP hoặc ID để gửi cho máy khác.
- Nếu gặp thông báo chặn mạng hoặc không kết nối được từ máy khác: bấm nút **"🛡️ Firewall"** trên giao diện (hoặc chạy file `allow-firewall.bat` với quyền Administrator) để mở port TCP 52100 & UDP 52101.
- Ở thanh Quick Connect trên cùng: Nhập **LAN IP** (ví dụ `192.168.1.15` hoặc `172.18.36.77`) hoặc **Device ID** (`NXR-xxx-xxx`), bấm **"🖥️ Desktop"** hoặc **"💻 Terminal"** để kết nối ngay lập tức!
- Hoặc bấm **"📡 Scan LAN"** để tự động quét tìm tất cả máy tính đang bật NexusRemote trong mạng nội bộ.

### 2. Kết Nối Trong Mạng LAN & Cấu Hình Tường Lửa (Firewall)
1. **Tường lửa Windows Defender**:
   - Khi chạy app lần đầu, Windows có thể tạo luật Block. Bạn chỉ cần bấm nút **"🛡️ Firewall"** trong app hoặc chạy `publish\allow-firewall.bat` (Run as Administrator) để xóa luật block và mở port **TCP 52100** & **UDP 52101**.
2. **Hỗ trợ Multi-Adapter Subnet Broadcast**:
   - Tự động nhận diện tất cả card mạng vật lý (Wi-Fi, Ethernet) lẫn card ảo (VMware, Docker, Hyper-V, WSL).
   - Tự động tính toán địa chỉ subnet broadcast chính xác (ví dụ `172.18.63.255`, `192.168.1.255`) thay vì chỉ gửi broadcast chung `255.255.255.255`, đảm bảo gói tin tìm kiếm không bị kẹt ở card ảo.
3. **Smart Quick Connect**:
   - Hỗ trợ cả định dạng `IP`, `IP:Port` (ví dụ `192.168.1.50:52100`), lẫn `Device ID` (`NXR-123-456`). Khi nhập Device ID, app sẽ tự động tra cứu trong sổ địa chỉ hoặc quét nhanh qua LAN để tìm ra IP của máy đích.

### 3. Đóng Gói Lại (Khi Có Thay Đổi Mã Nguồn)
Chạy kịch bản:
```powershell
.\build-single-file.ps1
```

### 4. Chạy Toàn Bộ Unit Tests
```powershell
dotnet test
```
*(32/32 bài kiểm thử tự động đều vượt qua 100%)*.
