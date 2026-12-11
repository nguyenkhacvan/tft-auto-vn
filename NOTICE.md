# NOTICE — Bản sửa đổi (Modified version)

Repo này là **bản sửa đổi** của dự án gốc:

- **JinChanChanTool** — tác giả **XJYdemons**,
  https://github.com/XJYdemons/JinChanChanTool
  (phiên bản gốc v7.8.0, giấy phép **GPL-3.0**).
- **LLM_TFT** — tác giả **34306** (model Qwen3 0.6B cho TFT Set 19,
  giấy phép Apache-2.0). Repo gốc đã trả 404 từ 11/12/2026; model được
  lấy lại từ fork `itslong1501/LLM_TFT`, SHA-256 khớp với mã tác giả
  công bố. Model **không** có trong repo này (xem `docs/HUONG-DAN-BUILD.md`).

## Những gì đã thay đổi so với bản gốc

1. **Việt hóa giao diện**: thêm file ngôn ngữ
   `SourceCode/JinChanChanTool/Resources/Languages/vi-VN.json`,
   dịch các chuỗi hiển thị trong cửa sổ chính, cài đặt, hướng dẫn
   khởi động và log; ngôn ngữ mặc định đổi thành tiếng Việt (`vi-VN`).
   Tên tướng/đồ/lõi tiếng Trung (dữ liệu game) được giữ nguyên vì OCR
   đọc tiếng Trung từ game.
2. **Tích hợp LLM_TFT làm "bộ não"** (thư mục `TFT/`):
   `state_builder.py` + 4 bảng map (93 tướng, 47 tộc/hệ, 147 đồ,
   337 lõi).
3. **Code C# mới** trong `SourceCode/JinChanChanTool/Services/`:
   `PlanExecutor.cs` (thực thi kế hoạch), `GameStateReader.cs`
   (OCR vàng/cấp/XP/máu/vòng đấu + tên lõi), `RoundLoopService.cs`
   (vòng lặp tự chơi), `TftExecutorCoordinateTemplates.cs` (tọa độ),
   cùng các sửa đổi ở `AutomationService.cs`, `CardService.cs`,
   `AutomaticSettings.cs`, `MainForm.cs`, `MainForm.Designer.cs`
   (công tắc "Tự động chơi", giới hạn roll 3 lần/vòng, chọn lõi ở
   2-1/3-2/4-2).
4. **Tài liệu tiếng Việt**: `README.md`, `docs/`, `tests/`
   (bản mirror Python + tài liệu kỹ thuật từng mảnh).

## Giấy phép

Toàn bộ repo này được phân phối theo **GPL-3.0** (file `LICENSE`),
kế thừa từ JinChanChanTool gốc. Bạn được tự do sử dụng, sửa đổi và
chia sẻ lại với cùng điều kiện GPL-3.0.

## Tài nguyên nhị phân không có trong repo

Vì giới hạn của công cụ đẩy file, repo này **không chứa** file nhị phân:

- 2 file model OCR `Resources/Models/*/inference.pdiparams` (~21 MB)
- 769 ảnh PNG tướng/đồ trong `Resources/HeroDatas/` (~12 MB)
- `Resources/icon.ico` và tài liệu hướng dẫn tiếng Trung gốc
  (`Resources/Help/*.pdf`, đã thay bằng tài liệu tiếng Việt)

Cách lấy: chạy `scripts/fetch-models.ps1` (tải 2 file model OCR từ
repo gốc), rồi copy toàn bộ thư mục `Resources` từ bản clone repo gốc
XJYdemons/JinChanChanTool vào
`SourceCode/JinChanChanTool/Resources/`. Chi tiết trong
`docs/HUONG-DAN-BUILD.md`.

## Cảnh báo

Bot tự chơi vi phạm điều khoản Riot, nguy cơ **ban vĩnh viễn**.
Chỉ thử nghiệm trên **tài khoản phụ**, không bao giờ dùng tài khoản chính.
