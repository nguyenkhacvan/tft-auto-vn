# GameStateReader — đọc số trong game: vàng, cấp, kinh nghiệm, máu, vòng đấu

Bước 5a trong vòng lặp tự động (sau executor). Đọc các con số mà plan cần
nhưng state JSON chưa có: vàng, cấp, XP, máu, vòng đấu (dạng "4-3").

## Nó đọc bằng gì

Đúng mẫu CardService đọc tên bài trong shop, không phát minh gì mới:

1. Lấy矩形 trong `AutomaticSettings` (`GameState*Rectangle`).
2. `ImageProcessingTool.AreaScreenshots(rect)` chụp vùng đó trên màn hình.
3. Phóng to 3 lần (số nhỏ OCR hay sai, phóng to rồi nhận chuẩn hơn).
4. Đưa qua **cùng một** `QueuedOCRService` của CardService
   (`CardService.OcrService`, không new thêm engine — model PaddleOCR nặng,
   load 2 lần vừa tốn RAM vừa chậm).
5. Chỉ lấy phần số trong text OCR ra, rồi kiểm tra trong khoảng hợp lý:
   vàng 0–999, cấp 1–11, XP 0–200, máu 0–100, vòng 1–9.
   Đọc không ra thì trả `null` cho字段 đó và ghi log, **không đoán số**.

Về whitelist chữ số: đã tra tài liệu chính thức của Sdcb.PaddleOCR 3.0.1 —
`PaddleOcrAll` chỉ có `AllowRotateDetection` / `Enable180Classification`,
**không có API whitelist**. Vì vậy không dùng whitelist, mà dùng
"phóng to + chỉ lấy số + kiểm tra khoảng" — đủ dùng, không phụ thuộc API
chưa kiểm chứng.

## File thay đổi

Trong clone JinChanChanTool:

- `Services/GameStateReader.cs` (mới) — reader + `Numbers` + `ToStateJson`.
- `DataClass/AutomaticSettings.cs` (thêm) — 5矩形 `GameState*Rectangle`
  (property + giá trị mặc định + `Clone()` + `Equals()`).
- `Services/CardService.cs` (thêm 1 property) — `OcrService` để dùng chung
  engine OCR.
- `Forms/NecessaryForm/MainForm.cs` (thêm) — field `_gameStateReader` +
  khởi tạo ngay sau `_cardService` (dòng ~287).

Ngoài clone, trong `~/workspace/tft-name-map/`:

- `test_gamestate.py` — bản mirror Python của đúng logic parse trong C#
  (không chụp màn hình, không OCR). Chạy `python3 test_gamestate.py`.
- `README_GAMESTATE.md` — file này.

## Giá trị mặc định của 5矩形 (1920×1080, tọa độ màn hình tuyệt đối)

| Trường | Mặc định | Nguồn |
|---|---|---|
| Vàng | (1020, 880, 65, 30) | Tính từ template `GoldAmount` có sẵn của tool (92.5, −185, 65×30 so với đáy-giữa màn hình) |
| Cấp | (198, 1010, 45, 30) | Ước tính theo layout TFT, **chưa đo trên máy thật** |
| Kinh nghiệm | (285, 1012, 55, 26) | Ước tính, **chưa đo** |
| Máu | (95, 1015, 55, 28) | Ước tính, **chưa đo** |
| Vòng đấu | (920, 5, 80, 28) | Ước tính, **chưa đo** |

Chỉ có ô vàng là tính từ số liệu có sẵn của tool; 4 ô còn lại bắt buộc phải
hiệu chỉnh trên máy thật (xem dưới). Đổi分辨率 thì cả 5 ô đều phải hiệu chỉnh
lại.

## Hiệu chỉnh trên máy thật (bắt buộc, trừ ô vàng)

Reader mặc định bật `DumpDebugImages = true`: mỗi lần đọc, ảnh chụp của từng
ô (đã phóng to) được lưu vào `GameStateDebug/<tên>_<giờ>.png` cạnh file exe.
Quy trình:

1. Mở game ở 1920×1080, vào một ván, gọi `ReadAsync()` một lần (hiện chưa
   có nút bấm — xem "Chưa làm" dưới; tạm thời gọi từ vòng lặp ở bước sau,
   hoặc gọi thử bằng đoạn code test trong MainForm).
2. Mở thư mục `GameStateDebug`, xem từng ảnh: đúng số cần đọc thì thôi,
   chụp lệch/chụp thiếu thì sửa矩形 tương ứng trong file设置 rồi đọc lại.
3. Khi 5 ảnh đều đúng số thì tắt `DumpDebugImages` đi cho đỡ rác ổ đĩa
   (đổi `Options` lúc khởi tạo trong MainForm).

Chưa có giao diện chọn矩形 trong Settings cho 5 ô mới (chỗ làm UI này là
`SettingForm.cs` quanh dòng 2292, nơi hiệu chỉnh 5矩形 tên bài shop — thêm
5 nút theo đúng mẫu đó). Tạm thời sửa trực tiếp trong file设置, giá trị cũ
vẫn đọc được bình thường (thiếu key mới thì lấy mặc định trong constructor).

## `ToStateJson` — nối với state builder

`GameStateReader.ToStateJson(numbers)` trả JSON chỉ gồm các字段 đã đọc được,
đúng tên字段 của `state_builder.py`:

```json
{"gold": 44, "level": 7, "xp": 24, "xp_max": 32, "hp": 87, "stage": "4-3"}
```

字段 nào là `null` thì không xuất hiện. Vòng lặp ở bước sau sẽ gộp JSON này
với shop (CardService), bàn/hàng chờ/đồ (model của PlanExecutor) thành state
đầy đủ rồi đưa cho state builder.

## Test đã chạy (trong sandbox, không cần game)

- **C# biên dịch:** `GameStateReader.cs` + `AutomaticSettings.cs` (đã sửa) +
  `ImageProcessingTool.cs` (thật) build sạch **0 lỗi** với .NET SDK 8.0
  (đối chiếu stub API chép từ code thật). Còn 42 warning CA1416 — chỉ là
  cảnh báo "API System.Drawing chỉ hỗ trợ Windows" khi build trên Linux,
  project thật target `net8.0-windows` nên không áp dụng. Chưa build cả
  project WinForms trên PC.
- **Logic parse:** `test_gamestate.py` PASS toàn bộ: vàng/cấp/máu (số lẻ,
  chữ thừa, quá khoảng), XP/vòng (dạng "24/32", "4-3", thiếu số, 3 số, quá
  khoảng), quy tắc "10×10 là chưa cấu hình", và `ToStateJson` chỉ xuất字段
  đã biết (round gộp vào stage, không xuất riêng).

## Chưa làm

- **Chưa có chỗ nào gọi `ReadAsync()`.** Reader đã nối sẵn vào MainForm,
  nhưng vòng lặp gọi nó (RoundLoopService) là bước tiếp theo.
- Chưa có giao diện Settings để chọn 5矩形 (xem "Hiệu chỉnh" trên).
- Chưa đo độ chính xác OCR số trên màn hình game thật — chỉ có cách thử
  trên máy của bạn với ảnh debug.
- Bàn/hàng chờ/đồ vẫn lấy từ model của executor, không OCR (lý do trong
  `RESEARCH_LOOP.md`).
