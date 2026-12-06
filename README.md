# Taskpa - Smart Dock & Dynamic Island for Windows 11 / 10

**Taskpa** là ứng dụng desktop native cao cấp kết hợp những tinh hoa đẹp nhất của **Lumabar** (Smart Dock thay thế Taskbar với Widget động) và **Dynamic Edge** (Dynamic Island thu phóng thông minh trên Windows), mở khóa **100% tính năng Pro/trả phí**, và được tối ưu hóa bộ nhớ RAM sâu nhất hiện nay (**chỉ ~7.8 MB - 25 MB RAM** khi chạy ngầm).

---

## 🌟 Tính Năng Nổi Bật

### 1. 🏝️ Taskpa Dynamic Island (Đỉnh màn hình)
- **Hiệu ứng Morphing lò xo 60 FPS**: Tự động co giãn mượt mà theo trạng thái (Mini $\leftrightarrow$ Media $\leftrightarrow$ Hardware $\leftrightarrow$ Expanded Hub).
- **Trình phát nhạc sống động (Pro)**: Tự động bắt bài hát đang phát (Spotify, YouTube, Chrome, Apple Music), ảnh đĩa xoay, tên bài hát & ca sĩ, thanh sóng nhạc nhảy động (Audio Equalizer Waveform), nút Play/Pause/Next trực tiếp.
- **Giám sát phần cứng thời gian thực (Pro)**: Đo CPU % bằng API siêu nhẹ `GetSystemTimes` (gần 0% CPU overhead), RAM %, tốc độ mạng Download/Upload.
- **Productivity & Focus Hub (Pro)**: Tích hợp đồng hồ Pomodoro 25 phút đếm ngược và bảng ghi chú nhanh (Quick Scratchpad) tự lưu.
- **Không chiếm focus**: Sử dụng các cờ `WS_EX_TOOLWINDOW` và `WS_EX_NOACTIVATE`, bấm vào đảo động không bao giờ làm gián đoạn game hay công việc đang gõ phím.

### 2. 🚀 Taskpa Smart Dock (Đáy màn hình)
- **Thiết kế Liquid Glass / Acrylic mờ đục**: Kính mờ cao cấp theo chuẩn Windows 11 DWM, bo cong viền mềm mại, hiệu ứng phóng to icon khi rê chuột (Hover Magnification).
- **Khởi chạy ứng dụng nhanh**: Truy cập 1 chạm File Explorer, Terminal/PowerShell, Trình duyệt, Notepad, Task Manager, Thùng rác Recycle Bin.
- **Chuyển đổi cửa sổ đang chạy (Task Switcher)**: Tự động liệt kê các phần mềm đang mở để click chuyển qua lại mượt mà.
- **Ẩn/Hiện Taskbar gốc của Windows (Pro)**: Ẩn thanh Taskbar mặc định của Windows chỉ với 1 click để biến giao diện máy thành Mac/Dock hiện đại, và tự động khôi phục hoàn hảo khi thoát ứng dụng.
- **Tự động né Fullscreen**: Khi chơi game hoặc xem phim toàn màn hình, Dock tự động bước sang một bên để không che khuất nội dung.

### 3. 📋 Clipboard Shelf (Khay nhớ tạm thông minh)
- Lưu lịch sử clipboard không giới hạn.
- Tìm kiếm tức thì nội dung đã copy.
- Ghim mục quan trọng (Pin) lên đầu danh sách.
- 1 click dán nhanh vào clipboard hệ thống.

---

## ⚡ Phím Tắt Toàn Cục (Global Hotkeys)

| Phím tắt | Tác vụ |
| :--- | :--- |
| **`Win + Alt + T`** | Ẩn / Hiện thanh **Smart Dock** |
| **`Win + Alt + I`** | Mở rộng **Dynamic Island** (Bảng điều khiển trung tâm) |
| **`Win + Alt + V`** | Mở nhanh **Clipboard Shelf** |

---

## 🍃 Tối Ưu RAM Sâu (Ultra-Low Footprint)

- Không dùng Electron (vốn ngốn 300 - 500 MB RAM).
- Xây dựng hoàn toàn bằng **C# .NET 9 WPF Native + Direct3D + Win32 P/Invoke**.
- Bộ cơ chế `MemoryOptimizer` tự động giải phóng trang bộ nhớ không dùng (`EmptyWorkingSet` & `SetProcessWorkingSetSize`), đưa RAM thực tế chạy nền xuống **chỉ còn ~7.8 MB**!

---

## 🚀 Cách Chạy Ứng Dụng

- File thực thi chính: `d:\taskpa\publish\Taskpa.exe`
- Chạy ẩn hoàn toàn (không hiện cửa sổ cmd đen): Nhấp đúp vào [`d:\taskpa\Start-Taskpa.vbs`](file:///d:/taskpa/Start-Taskpa.vbs)
- Khay hệ thống: Chuột phải vào biểu tượng Taskpa dưới góc phải thanh taskbar để mở menu điều khiển (Hiện/Ẩn Island, Hiện/Ẩn Dock, Khôi phục Taskbar Windows, Giải phóng RAM, Thoát).

