# Aurequo

## 1.0.2

### English

- Aurequo now requires Windows 11 build 22000 or later. The x64 release uses Native AOT, with compatible handling of JSON settings and Codex TOML files.
- MCP Servers now shows known package versions at startup without requiring **Check updates**. Known versions remain visible if you clear the results or an update check fails.
- The system tray now uses a native Windows 11 menu with icons for MCP Servers, Agent Skills, Rescan Configs, Settings, and Exit. Fixed an issue that prevented the right-click menu from opening in the x64 release.
- MCP Servers and Agent Skills now scroll like Settings. Filters adapt to the new window width with less jumping when you maximize or restore the window.
- MCP Servers, Agent Skills, and the tray Quick Switcher now load rows as you scroll. MCP and skill lists reuse unchanged rows and build right-click menus only when opened.
- Settings sections, the color picker, and the notification panel now load when opened. Lists and Settings align to pixel boundaries at different display scales.
- Workspace settings now show which folders are enabled for scanning and where skills are installed. You can also copy a folder’s path.
- Workspace settings now include Vietnamese scan details and screen reader labels for each folder’s scan switch and actions.
- The Skills page shows a loading indicator during the first scan.
- After the startup scan, notifications can show updates for individual skills before you open Skills.
- Fixed an issue where editing an MCP server in Codex’s inline `mcp_servers` table could change other entries.
- Microsoft Store now manages Aurequo updates. The Store version no longer checks GitHub for app updates.
- Launching Aurequo with `--route settings` now prints the startup message even when Start minimized is enabled.

### Tiếng Việt

- Aurequo nay yêu cầu Windows 11 bản dựng 22000 trở lên. Bản phát hành x64 dùng Native AOT và hỗ trợ xử lý tệp cài đặt JSON cũng như tệp TOML của Codex trên nền tảng này.
- Trang MCP Servers hiển thị phiên bản gói đã xác định được ngay khi khởi động, không cần bấm **Check updates**. Thông tin phiên bản vẫn hiển thị khi bạn xóa kết quả kiểm tra hoặc khi kiểm tra thất bại.
- Menu chuột phải ở khay hệ thống dùng giao diện Windows 11 với biểu tượng cho từng lệnh: mở MCP Servers, mở Agent Skills, quét lại cấu hình, mở Cài đặt và thoát. Đã sửa lỗi không mở được menu này trên bản phát hành x64.
- MCP Servers và Agent Skills cuộn giống trang Cài đặt. Khi phóng to hoặc thu nhỏ cửa sổ, các bộ lọc điều chỉnh theo chiều rộng mới, giúp giảm hiện tượng nhảy bố cục.
- MCP Servers, Agent Skills và Quick Switcher ở khay hệ thống nay tải các dòng khi bạn cuộn. Danh sách MCP và skill dùng lại các dòng không thay đổi và chỉ tạo menu chuột phải khi bạn mở.
- Các mục có thể mở rộng trong Cài đặt, bộ chọn màu và bảng thông báo chỉ tải khi bạn mở. Danh sách và trang Cài đặt căn theo điểm ảnh ở các mức thu phóng màn hình khác nhau.
- Phần cài đặt không gian làm việc hiển thị các thư mục đã bật quét và nơi cài đặt skill. Bạn cũng có thể sao chép đường dẫn thư mục.
- Phần cài đặt không gian làm việc bổ sung thông tin quét bằng tiếng Việt và nhãn cho trình đọc màn hình ở nút bật/tắt quét và menu thao tác của từng thư mục.
- Trang Skills hiển thị trạng thái đang tải trong lần quét đầu tiên.
- Sau khi quét lúc khởi động, Aurequo có thể thông báo bản cập nhật cho từng skill ngay cả khi bạn chưa mở trang Skills.
- Đã sửa lỗi có thể làm thay đổi các mục khác khi chỉnh sửa máy chủ MCP trong bảng `mcp_servers` viết trên một dòng của Codex.
- Microsoft Store quản lý các bản cập nhật Aurequo. Bản cài từ Store không còn kiểm tra cập nhật ứng dụng trên GitHub.
- Khi chạy Aurequo với `--route settings`, cửa sổ dòng lệnh nay hiển thị thông báo khởi động ngay cả khi đã bật chế độ khởi động thu nhỏ.
