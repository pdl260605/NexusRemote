# ⚡ NexusRemote — All-In-One Remote Desktop, ConPTY Terminal & Mesh VPN Manager

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Avalonia UI 12](https://img.shields.io/badge/Avalonia%20UI-12.1.3-8B44AC)](https://avaloniaui.net/)
[![Tests](https://img.shields.io/badge/Tests-72%2F72%20Passed-10B981)](#6-kiểm-thử-tự-động-unit--integration-tests)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20(Core%20Cross--Platform)-0078D6)](#)

**NexusRemote** là phần mềm điều khiển máy tính từ xa thế hệ mới viết bằng **C# / .NET 10** & **Avalonia UI**, đóng gói gọn gàng trong **1 tệp thực thi duy nhất (`NexusRemote.exe`)** theo kiến trúc **All-In-One** (tích hợp sẵn cả Client GUI, Agent chạy ngầm, Remote Terminal chuẩn VS Code và trình quản lý Mesh VPN P2P qua Internet).

---

## 🌟 1. Tính Năng Nổi Bật

### 🖥️ Điều Khiển Màn Hình Từ Xa (Remote Desktop)
* **Thu nhận màn hình thời gian thực**: Windows GDI `BitBlt` + vẽ kèm con trỏ chuột thực tế (`GetCursorInfo` / `DrawIconEx`) + nén JPEG đa luồng bằng **SkiaSharp**, hỗ trợ **PerMonitorV2 DPI Awareness**.
* **Điều khiển chuột & bàn phím chuẩn xác**: Sử dụng Win32 **`SendInput` API** (ABI chuẩn x64/x86) với tọa độ tuyệt đối `0..65535`, ánh xạ đầy đủ phím bấm (`AvaloniaKeyMapper`), `MapVirtualKey` scan code, `KEYEVENTF_EXTENDEDKEY`, và ánh xạ chính xác vùng hiển thị `Stretch="Uniform"` không lệch tọa độ.
* **Điều tiết băng thông thích ứng qua Internet (Adaptive Bandwidth Pacing)**: Tự đo thời gian truyền mỗi khung hình qua TCP; khi mạng Internet/DERP chậm tự động điều chỉnh chất lượng JPEG (`40%–95%`) và kết hợp **latest-frame coalescing** (`Interlocked.Exchange`) để hình ảnh luôn mượt và không bao giờ làm nghẽn thao tác chuột/phím.
* **Tiện ích phiên làm việc**: Bật/tắt quyền điều khiển (`Control ON / View Only`), đổi chất lượng trực tiếp (`Low / Balanced / High / Ultra`), gửi `Ctrl+Alt+Del`, đo FPS & Ping thời gian thực, thanh **Reconnect** khi rớt mạng.

### 💻 Interactive Terminal Chuẩn VS Code (Windows ConPTY)
* **Pseudo Console thực thụ**: Tích hợp trực tiếp **Windows ConPTY API** (`CreatePseudoConsole`, `ResizePseudoConsole`) duy trì phiên shell tương tác hoàn chỉnh (không phải request/response thô) — hỗ trợ **PSReadLine**, phím **Tab autocomplete**, lịch sử mũi tên, `Ctrl+C`, `Ctrl+V`, bôi đen copy/paste bằng chuột phải, phím cách (`Space`), `F1–F12`, `python`, `node`, `git`, `nano`, `vim`, `htop`.
* **Bộ đệm VT100 / xterm-256color chuẩn mực**: Tách biệt hoàn toàn vùng lịch sử cuộn **`_scrollback`** (tối đa 5.000 dòng) với lưới màn hình hoạt động **`_screen[Rows][Cols]`**, hỗ trợ **Alternate Screen Buffer** (`ESC[?1049h`/`l`), TrueColor 24-bit, Scroll Region (`DECSTBM`), chống vỡ/chèn chữ khi đầy màn hình và chống rách chuỗi ANSI giữa các gói TCP.
* **Đa Shell trên cùng 1 máy (Multi-Shell Sub-Tabs)**: Mở song song nhiều tab **+ PowerShell**, **+ CMD**, **+ WSL (Bash/Zsh)** trên cùng một máy từ xa.

### 🌐 Kết Nối Đa Chế Độ: Localhost, Mạng LAN & Xuyên Internet (Mesh VPN P2P)
* **Mạng nội bộ (Direct LAN Auto-Discovery)**: Sử dụng thuật toán **Directed Subnet Broadcast** ($\text{BroadcastIP} = \text{IP} \mid (\sim\text{SubnetMask})$) trên UDP `52101` quét qua mọi card mạng vật lý (Wi-Fi/Ethernet), khắc phục lỗi kẹt broadcast `255.255.255.255` trên máy có VMware / WSL2 / Docker / Hyper-V.
* **Xuyên Internet P2P tích hợp sẵn (Tailscale & ZeroTier)**:
  * Tự động nhận diện và hiển thị **`INTERNET IP (TAILSCALE / ZEROTIER)`** ngay trên thẻ **This Device**.
  * Cửa sổ **`🌐 Mesh VPN`** tích hợp **cài đặt 1-click Tailscale / ZeroTier**, đăng nhập (trình duyệt hoặc Auth Key), tham gia ZeroTier Network ID, **`📥 Sync Peers to Address Book`**, và công cụ chẩn đoán **`🔍 Test Connection`** (chạy `tailscale ping` + kiểm tra TCP `52100`).
  * Hỗ trợ **Dual-Stack IPv4 + IPv6** (`TcpListener.Create(52100)`), kết nối được cả `100.x.y.z`, `[fd7a:...]` và Tailscale MagicDNS.
* **Quản trị tường lửa thông minh**: Tự phát hiện luật chặn trên Windows Defender Firewall lúc khởi động, hiển thị cảnh báo đỏ và hỗ trợ **mở Firewall 1-click** (`TCP 52100`, `UDP 52101`) qua PowerShell Base64 elevated UAC.

### 📒 Quản Lý Đa Phiên, Sổ Địa Chỉ & Chế Độ Chạy Ngầm Không Người Trực
* **Address Book chuyên nghiệp**: Lưu danh sách máy đã kết nối (`devices.json` ghi nguyên tử), cập nhật trạng thái **`ONLINE` / `OFFLINE`** trực tiếp theo thời gian thực (`INotifyPropertyChanged`), lọc tìm kiếm tức thì theo tên/IP/ID/nhóm, hỗ trợ **Thêm (`➕`) / Sửa (`✏️`) / Xóa (`🗑️`)** và hộp thoại nhập mật khẩu thông minh kèm tùy chọn ghi nhớ mật khẩu.
* **Đa phiên dạng Tab**: Mở đồng thời nhiều tab Remote Desktop và Remote Terminal tới nhiều máy tính khác nhau trong cùng một cửa sổ giao diện **Pro Dark** hiện đại.
* **Chế độ chạy ngầm Unattended (`--background`)**: Chạy ẩn hoàn toàn không cửa sổ ngay trong **User Desktop Session (Session 1)** thông qua Windows Task Scheduler (`⚡ Service`) — vừa chạy ngầm 24/7 không cần mở app, vừa tránh lỗi cô lập **Windows Session 0** để điều khiển được cả **Remote Desktop** lẫn **Remote Terminal**.

---

## 🏗️ 2. Kiến Trúc Tổng Thể

```text
┌─────────────────────────────────────────────────────────────────────────┐
│                     NexusRemote Client (Avalonia UI 12)                 │
│  ┌─────────────────────┐  ┌──────────────────────────────────────────┐  │
│  │  This Device Card   │  │ Multi-Session Tabs (Desktop + Terminal)  │  │
│  │  • Device ID & Pwd  │  │  • RemoteDesktopView (SendInput + FPS)   │  │
│  │  • LAN IP & Mesh IP │  │  • RemoteTerminalView (ConPTY Emulator)  │  │
│  │  • Firewall & Svc   │  │    └─ AnsiTerminalBuffer (Scroll+Grid)   │  │
│  ├─────────────────────┤  └───────────────────┬──────────────────────┘  │
│  │  Address Book       │                      │ AgentConnectionClient   │
│  │  • Live Status      │                      │ (SemaphoreSlim Lock,    │
│  │  • Search / Edit    │                      │  NoDelay, 12s Timeout)  │
│  └─────────────────────┘                      ▼                         │
└───────────────────────────────────────────────┼─────────────────────────┘
                         TCP Dual-Stack :52100  │  NXR1 Binary Framing
                    (Direct LAN / Tailscale WireGuard / ZeroTier P2P)
                                                ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                NexusRemote Agent (Embedded / --background)              │
│  ┌──────────────────┐   ┌─────────────────────┐   ┌──────────────────┐  │
│  │ LanDiscovery     │   │ ClientSessionHandler│   │ MeshVpnService   │  │
│  │ UDP :52101       │   │ • SHA-256 Auth      │   │ • Tailscale CLI  │  │
│  │ Directed Subnet  │   │ • Adaptive Pacing   │   │ • ZeroTier CLI   │  │
│  └──────────────────┘   └──────────┬──────────┘   └──────────────────┘  │
│                         ┌──────────┴──────────┐                         │
│                         ▼                     ▼                         │
│             ┌────────────────────┐  ┌────────────────────┐              │
│             │ Desktop Subsystem  │  │ Terminal Subsystem │              │
│             │ • GDI BitBlt+Cursor│  │ • Windows ConPTY   │              │
│             │ • SkiaSharp JPEG   │  │ • Multi-Shell      │              │
│             │ • Win32 SendInput  │  │   PS / CMD / WSL   │              │
│             └────────────────────┘  └────────────────────┘              │
└─────────────────────────────────────────────────────────────────────────┘
```

### Giao thức truyền thông nhị phân NXR1
Mọi gói tin qua luồng TCP đều được đóng khung với **Header cố định 10 bytes (Big-Endian)**:
* `Byte 0..3`: Chuỗi định danh Magic `NXR1` (`0x4E 0x58 0x52 0x31`)
* `Byte 4..5`: `PacketType` (`ushort` — `AuthRequest=1`, `AuthResponse=2`, `HeartbeatPing=3`, `HeartbeatPong=4`, `ScreenFrame=10`, `QualityChangeRequest=12`, `InputEvent=20`, `TerminalInit=30`, `TerminalInput=31`, `TerminalOutput=32`, `TerminalResize=33`, `TerminalExit=34`, `Disconnect=99`)
* `Byte 6..9`: `PayloadLength` (`int`, giới hạn an toàn tối đa 32 MB)

Riêng `ScreenFrame` sử dụng bố cục nhị phân trực tiếp (25 bytes metadata + mảng byte JPEG) để giảm tối đa chi phí tuần tự hóa.

---

## 📁 3. Cấu Trúc Thư Mục Dự Án

```text
NexusRemote/
├── NexusRemote.slnx                   # Solution tổng hợp (.NET 10)
├── build-single-file.ps1              # Kịch bản đóng gói 1 file duy nhất win-x64
├── setup-nexusremote.bat              # Trình cài đặt All-In-One (App + Firewall + Mesh VPN)
├── install-nexusremote.ps1            # Script cài đặt tự động PowerShell
├── allow-firewall.bat                 # Script mở Firewall 1-click (TCP 52100 / UDP 52101)
├── publish/                           # Thư mục phát hành sẵn sàng sử dụng
│   ├── NexusRemote.exe                # Ứng dụng tự chứa duy nhất (~51 MB)
│   ├── setup-nexusremote.bat
│   ├── install-nexusremote.ps1
│   └── allow-firewall.bat
├── src/
│   ├── NexusRemote.Core/              # Thư viện lõi (Protocol NXR1, Security, Network, Agent, Capture, Input, ConPTY)
│   ├── NexusRemote.Client/            # Ứng dụng Desktop Avalonia UI (Views, ViewModels, Controls, Services)
│   ├── NexusRemote.Agent/             # Host Agent headless cho server
│   └── NexusRemote.Server/            # Khung Signaling & WebSocket Relay Server mở rộng
└── tests/
    └── NexusRemote.Tests/             # 72 bài kiểm thử tự động xUnit
```

---

## 🚀 4. Hướng Dẫn Cài Đặt & Sử Dụng Nhanh

### Cách 1: Cài đặt trọn gói All-In-One (Khuyên dùng cho máy mới)
Copy thư mục `publish/` sang máy cần cài và nhấp đúp:
```bat
publish\setup-nexusremote.bat
```
Trình cài đặt sẽ tự động: cài `NexusRemote.exe` vào `C:\Program Files\NexusRemote`, tạo shortcut Desktop/Start Menu, mở tường lửa Windows Defender (`TCP 52100` & `UDP 52101`), và cài sẵn **Tailscale Mesh VPN P2P** để điều khiển xuyên Internet.

*(Tùy chọn dòng lệnh nâng cao với PowerShell)*:
```powershell
# Cài kèm Tailscale + đăng nhập tự động bằng Auth Key + chạy ngầm Unattended
.\install-nexusremote.ps1 -Vpn Tailscale -TailscaleAuthKey "tskey-auth-..." -InstallService

# Hoặc cài kèm ZeroTier + tự tham gia mạng ZeroTier
.\install-nexusremote.ps1 -Vpn ZeroTier -ZeroTierNetworkId "8056c2e21c000001" -InstallService
```

### Cách 2: Chạy trực tiếp không cần cài đặt (Portable)
Nhấp đúp trực tiếp: **`publish\NexusRemote.exe`**

1. **Kết nối trong mạng LAN**:
   * Trên máy Agent: nếu có banner cảnh báo đỏ **`⚠️ Firewall đang chặn port 52100!`**, bấm **`Mở ngay`** (hoặc chạy `allow-firewall.bat` với quyền Administrator).
   * Trên máy Client: bấm **`📡 Scan LAN`** để máy kia tự hiện trong **Address Book**, hoặc nhập trực tiếp **LAN IP** / **Device ID** + **Password** vào thanh Quick Connect rồi bấm **`🖥️ Desktop`** hoặc **`💻 Terminal`**.
2. **Kết nối qua Internet (Tailscale / ZeroTier Mesh VPN)**:
   * Trên cả 2 máy: bấm **`🌐 Mesh VPN`** $\rightarrow$ cài & đăng nhập **cùng 1 tài khoản Tailscale** (hoặc cùng 1 ZeroTier Network ID).
   * Trên máy Client: bấm **`📥 Sync Peers to Address Book`** (hoặc nhập IP `100.x.y.z` vào thanh Quick Connect) rồi bấm **Desktop** hoặc **Terminal**. Dùng nút **`🔍 Test Connection`** trong cửa sổ Mesh VPN nếu cần chẩn đoán kết nối.
3. **Bật chế độ chạy ngầm không cần mở giao diện**:
   * Bấm nút **`⚡ Service`** trên thẻ **This Device** (hoặc chạy `NexusRemote.exe --install-service`). Ứng dụng đăng ký tác vụ chạy nền `--background` ngay trong User Session (Session 1) để kết nối được cả Desktop lẫn Terminal bất cứ lúc nào.

---

## 🛠️ 5. Hướng Dẫn Biên Dịch Từ Mã Nguồn

Yêu cầu môi trường: **.NET 10.0 SDK** trên Windows 10/11 (x64).

```powershell
# 1. Biên dịch toàn bộ solution
dotnet build

# 2. Chạy toàn bộ 72 bài kiểm thử tự động
dotnet test

# 3. Đóng gói lại bản phát hành Single-File Release vào thư mục publish/
powershell -ExecutionPolicy Bypass -File .\build-single-file.ps1
```

---

## ✅ 6. Kiểm Thử Tự Động (Unit & Integration Tests)

Dự án đi kèm bộ kiểm thử tự động **xUnit** gồm **72/72 test cases đạt 100%**, bao phủ:
* **Giao thức NXR1 (`PacketCodecTests`, `ReleaseHardeningTests`)**: Header 10 bytes Big-Endian, nhị phân `ScreenFrame`, `TerminalExit`, `QualityChangeRequest`, kiểm tra Magic Header.
* **Bảo mật (`CryptoServiceTests`)**: Băm SHA-256 cố định thời gian, mã hóa/giải mã AES-GCM-256, phát hiện giả mạo Tag 128-bit, sinh Device ID và mật khẩu CSPRNG.
* **Remote Desktop (`ReleaseHardeningTests`)**: Kích thước cấu trúc ABI Win32 `SendInput` (40B x64), ánh xạ 19 nhóm phím `AvaloniaKeyMapper`, chụp JPEG Windows GDI thực tế, stress-test **100 gói chuột/phím ghi đồng thời qua TCP** không hỏng luồng.
* **Remote Terminal (`AnsiTerminalBufferTests`, `ConPtyDebugTests`, `ReleaseHardeningTests`)**: Giữ khoảng trắng giữa các đoạn màu ANSI, nối chuỗi ESC cắt đôi giữa gói TCP, an toàn đa luồng, tách biệt scrollback 25 dòng + `ESC[r;cH` không ghi đè, Alternate Screen Buffer (`?1049h`/`l`), và gõ lệnh có phím cách đầu-cuối qua ConPTY thực tế.
* **Mạng LAN, Mesh VPN & Address Book (`NetworkHelperTests`, `LanDiscoveryTests`, `MeshVpnTests`, `DeviceStoreTests`, `DeviceRegistryTests`)**: Tính mặt nạ CIDR & Directed Subnet Broadcast, tự phát hiện Agent UDP `52101`, kiểm chứng dải IP Tailscale RFC 6598 (`100.64.0.0/10`), phân tích JSON `tailscale status`, kiểm tra ZeroTier Network ID và cập nhật `INotifyPropertyChanged` của `RemoteDevice`.

---

## 📄 7. Tài Liệu Báo Cáo Đề Án

Báo cáo đề án tốt nghiệp đại học đầy đủ (định dạng Microsoft Word `.docx`) được xuất bản tại:
* `BaoCao_DeAn_NexusRemote.docx`
