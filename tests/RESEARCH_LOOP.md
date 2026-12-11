# Research: nối vòng lặp tự động (bước 5) — thông tin thật đã kiểm chứng

Ngày: 2026-12-11. Nguồn: đọc code thật trong clone JinChanChanTool, đọc
(read-only, không chạy) clone khảo sát TFT-Hextech-Helper, README của fork
LLM_TFT. Không đoán, không dùng số ước tính ở phần "đã kiểm chứng".

## 1. Tool hôm nay đọc được gì từ game

**Chỉ đọc tên 5 lá bài trong shop.** Đó là toàn bộ. `CardService.cs`
chụp 5 vùng tên bài rồi đưa qua `QueuedOCRService` (PaddleOCR PP-OCRv5),
sau đó `CorrectionService` sửa tên sai thành tên đúng theo từ điển người
dùng tự sửa được. Không có code nào khác đọc game.

| Thứ cần cho state | Tool có đọc không? | Bằng chứng |
|---|---|---|
| Tên bài trong shop | Có | `CardService.CaptureAndSplit` + `RecognizeImages` |
| Vàng | Không | `GoldAmount` có trong cả 4 file template tọa độ nhưng **không có code nào gọi tới nó** |
| Cấp / XP | Không | Không có rectangle nào, không có code nào |
| Máu / chuỗi thắng-thua / vòng đấu | Không | Như trên |
| Tướng trên bàn / hàng chờ | Không | Như trên |
| Đồ đang chờ / đồ trên tướng | Không | Như trên |

## 2. Những gì dùng lại được (đã có sẵn trong tool)

- **Chụp vùng màn hình:** `ImageProcessingTool.AreaScreenshots(Rectangle)`
  + `CropBitmap` — chụp bất cứ vùng nào, dùng lại y nguyên cho vùng mới.
- **OCR:** `QueuedOCRService.RecognizeTextAsync(bitmap, batchSize, configure)`
  — tham số `configure` cho phép chỉnh cấu hình PaddleOCR theo từng lần gọi
  (ví dụ chỉ nhận chữ số cho ô vàng, ô máu, ô XP). Hiện chưa chỗ nào dùng
  whitelist số, nhưng API đã có sẵn.
- **Sửa tên OCR sai:** `CorrectionService.ConvertToRightResult(text, ...)`
  — đối chiếu với từ điển tên tướng, dùng lại được cho mọi chỗ OCR tên.
- **Mẫu cấu hình vùng chụp:** 5 vùng tên bài shop không hardcode mà lưu trong
  `AutomaticSettings.HeroNameScreenshotRectangle_1..5`, người dùng tự hiệu
  chỉnh trong Settings (mặc định là hình 10×10 ở góc 0,0 — tức là bắt buộc
  phải chỉnh mới dùng được). **Vùng mới phải theo đúng mẫu này**, không
  hardcode pixel như file tọa độ ước tính của executor.

## 3. Hai sự thật quyết định thiết kế vòng lặp

**a. Tướng trên bàn và hàng chờ không có tên chữ trên màn hình.**
Trong game, tướng ở bàn/hàng chờ chỉ hiện chân dung, không hiện tên — chỉ
có bài trong shop mới có tên chữ để OCR. Vì vậy OCR **không thể** nhận diện
bàn/hàng chờ. Cách duy nhất: executor tự ghi nhớ (nó biết mình đã mua con
nào, đặt con nào ở đâu — đây chính là lý do executor giữ bảng vị trí), hoặc
về sau làm template matching theo ảnh chân dung.

**b. Đồ là icon, không phải chữ.** Đồ chờ và đồ trên tướng đều là hình icon.
OCR không đọc được icon. Muốn đọc đồ thật thì phải template matching theo
ảnh icon (đây là cách Hextech Helper làm — xem dưới), hoặc executor tự ghi
nhớ đồ nó đã hợp (nó biết mình đã kéo散件 nào cho ai).

**c. Hextech Helper (đọc code khảo sát, không chạy):** đọc trạng thái game
bằng **template matching** (`src-backend/tft/recognition/TemplateMatcher.ts`,
`TemplateLoader.ts`, `ScreenCapture.ts`), không phải OCR vị trí. Điều này
khớp với (a) và (b): bot sống được ngoài đời đều phải match ảnh, không chỉ
OCR chữ.

**d. LLM_TFT không có vòng lặp.** README của fork chỉ nói: đưa state dạng
text vào, model trả một object JSON (plan / economy / augment / holder).
Không có code điều phối, không có khái niệm "vòng sau". Toàn bộ vòng lặp là
việc của mình.

## 4. Thiết kế vòng lặp (đề xuất, dựa trên các sự thật trên)

Một vòng, chạy mỗi khi shop đổi (xem 4e):

1. **Đọc shop** — dùng lại `CardService` như hiện tại (tên + giá: giá lấy
   từ map tướng theo tên).
2. **Đọc số** — `GameStateReader` mới: OCR ô vàng (`GoldAmount`, đã có
   sẵn tọa độ), ô cấp/XP, ô máu, ô vòng đấu — tất cả dùng whitelist chữ số.
   Vùng chụp mới thêm vào `AutomaticSettings` theo mẫu shop, người dùng
   hiệu chỉnh một lần trong Settings.
3. **Bàn / hàng chờ / đồ** — lấy từ **model của executor** (bảng vị trí +
   đồ nó đã hợp), không OCR. Sai lệch (ví dụ tướng chết trận không về bàn,
   đồ nhặt từ quả cầu) sẽ tự sửa ở vòng sau khi executor đối chiếu lại.
4. **Hỏi model** — state JSON → `state_builder.py` dịch + hỏi llama-server
   → `validate_plan` kiểm tra → executor chạy plan (DryRun trước khi bật
   thật, như hiện tại).
5. **Khi nào chạy một vòng?** Không có cách đáng tin để biết đang ở "giai
   đoạn chuẩn bị" hay đang đánh nhau (shop vẫn hiện cả lúc combat). Cách
   thực dụng: chạy theo timer (ví dụ mỗi 8 giây) nhưng **chỉ gọi model khi
   shop đã đổi so với vòng trước** — shop đổi nghĩa là sang vòng mới. Combat
   xong shop vẫn cũ thì không gọi lại, tránh mua trùng.

**Chạy model ở đâu:** v1 nhanh nhất là C# gọi `state_builder.py` qua
subprocess (cần Python + llama.cpp + file model trên PC của bạn). Về sau có
thể port phần dịch state + validate sang C# để bỏ phụ thuộc Python, nhưng
đó là việc lớn hơn, để sau.

## 5. Chưa biết / cần máy thật mới kiểm chứng được

- OCR số trên nền game thực tế chính xác tới đâu (chữ số nhỏ, nền đổi màu
  theo vòng). Chỉ có cách chụp màn hình thật rồi thử.
- Tọa độ chính xác của ô cấp/XP/máu/vòng đấu ở 1920×1080 (chưa đo, chưa có
  trong template nào của tool).
- Template matching chân dung tướng + icon đồ: chưa làm, là việc của vòng
  sau nếu muốn đọc bàn/đồ thật thay vì ghi nhớ.
- Cách phát hiện "giai đoạn chuẩn bị" chính xác hơn shop-đổi: chưa có,
  cần thử trên game thật.

## 6. GameStateReader — xong 11/12/2026 chiều

Theo đúng thiết kế ở mục 4: `Services/GameStateReader.cs` (mới) đọc vàng /
cấp / XP / máu / vòng đấu bằng OCR số — chụp vùng theo矩形 trong
`AutomaticSettings` (`GameState*Rectangle`, đã thêm 5 key + mặc định +
`Clone`/`Equals`), phóng to 3 lần, dùng chung engine OCR của CardService
(thêm property `CardService.OcrService`), chỉ lấy số + kiểm tra khoảng,
đọc không ra trả `null` + ghi log. `ToStateJson` xuất đúng字段 của
state builder (`gold/level/xp/xp_max/hp/stage "4-3"`). Đã nối vào MainForm
ngay sau `_cardService`.

- Ô vàng mặc định (1020, 880, 65, 30) tính từ template `GoldAmount` có sẵn;
  4 ô còn lại là ước tính theo layout TFT, chưa đo — hiệu chỉnh bằng ảnh
  debug `GameStateDebug/*.png` (mặc định bật lưu ảnh).
- Whitelist chữ số: đã tra tài liệu Sdcb.PaddleOCR 3.0.1, `PaddleOcrAll`
  không có API này (chỉ có `AllowRotateDetection`/`Enable180Classification`)
  nên không dùng;靠 phóng to + lấy số + kiểm tra khoảng.
- Kiểm chứng: C# build sạch 0 lỗi (đối chiếu stub; 42 warning CA1416 chỉ
  áp dụng khi build trên Linux, project thật target Windows nên không sao);
  `test_gamestate.py` PASS toàn bộ logic parse.
- Còn lại: chưa có chỗ nào gọi `ReadAsync()` (đợi RoundLoopService), chưa
  có giao diện Settings chọn 5矩形 (chỗ làm: `SettingForm.cs` ~2292),
  chưa đo độ chính xác OCR trên màn hình thật. Chi tiết: `README_GAMESTATE.md`.

## 7. RoundLoopService — xong 11/12/2026 chiều

Nối tất cả thành một vòng tự chạy: `Services/RoundLoopService.cs` (mới).
Mỗi 5 giây đọc shop một lần; shop ổn định 2 lần liên tiếp + chưa chạy rồi +
cách lần trước ≥ 15 giây mới chạy một cycle: GameStateReader đọc số →
gộp state (model executor làm底, số + shop mới +阵容 ghi đè) → gọi
`state_builder.py --en --ask` (cờ `--en` mới: bỏ qua bước dịch) → validator
kiểm tra → PlanExecutor chạy plan (DryRun mặc định bật). `Start()` chỉ mở
highlight OCR khi cả highlight lẫn auto-buy đều chưa chạy; `Stop()` kiểm
tra cancellation trước khi động chuột. Đã nối vào MainForm
(`_planExecutor` + `_roundLoopService`, hàm `StartRoundLoop()` /
`StopRoundLoop()`); nút bấm trên UI chưa có (thêm capsuleSwitch trong
Designer theo mẫu 3 switch hiện có, `MainForm.cs` ~1255).

- Kiểm chứng: `--en` chạy thật với model — prompt giống hệt bản ghi cũ,
  plan khớp 7/7 trường không phải đồ; `test_roundloop.py` PASS toàn bộ
  (ổn định 2 lần, không chạy lại shop cũ, gap 15 giây, thiếu số thì bỏ qua,
  gộp state đúng); C# build sạch 0 lỗi (đối chiếu stub).
- **Nút bấm trên UI xong 11/12 chiều:** thêm công tắc `capsuleSwitch_自动回合`
  (nhãn "自动回合") vào hàng thứ hai khu vực người dùng, bên phải ô chọn赛季
  (`MainForm.Designer.cs`: label + switch, vị trí (230,56)/(293,58), không
  chồng ô nào); handler `capsuleSwitch4_IsOnChanged` gọi Start/Stop theo
  trạng thái công tắc; service thêm event `IsRunningChanged` để
  `OnRoundLoopChanged` đồng bộ ngược, đúng mẫu 3 công tắc cũ. Kiểm chứng:
  hai file cân bằng ngoặc, property của switch mới giống hệt switch cũ,
  mọi tham chiếu đều trỏ đúng field; C# build lại vẫn 0 lỗi.
- **Giới hạn roll mỗi vòng xong 11/12 chiều:** `MaxRollsPerRound = 3`
  (0 = tắt), đếm theo vòng, hết lượt thì model nói roll cũng đổi thành save;
  chỉ roll thật mới tính (DryRun và roll bị bỏ qua không tính).
- **Hỗ trợ chọn lõi xong 11/12 chiều:** shop trống → kiểm tra vòng 2-1/3-2/4-2
  → OCR 3 tên lõi (`GameStateReader.ReadAugmentNamesAsync`, map 337 lõi
  zh→en + mô tả) → `state_builder.py --task augment` hỏi model →
  `PlanExecutor.ClickAugmentAsync(pick)` bấm lá bài; mỗi vòng chỉ chọn 1 lần,
  sang ván mới reset. Map: `augment_name_map.json` (topmeta.gg ghép theo thứ tự
  + tft.ninja mô tả, 279/337 có mô tả). C# stub compile: 2 lỗi đã sửa trong
  file (pick chưa gán chắc chắn; stub thiếu `GetAugmentCardRectangle`) nhưng
  chưa build lại được vì thẻ duyệt hết hạn. Chi tiết: `README_AUGMENT.md`.
- Còn lại: hiệu chỉnh tọa độ số/bàn cờ/lõi trên máy thật; vòng đầu bàn trống
  với tướng tự tay mua (cần template matching). Chi tiết: `README_ROUNDLOOP.md`.
