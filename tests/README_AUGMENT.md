# Hỗ trợ chọn lõi (Augment) — LLM_TFT + JinChanChanTool

Chọn lõi tự động: khi màn chọn lõi hiện lên (vòng 2-1, 3-2, 4-2), loop đọc
3 tên lõi bằng OCR, hỏi model chọn 1 trong 3, rồi bấm vào lá bài đó.
Model đã test thật với bộ 3 lõi trong README: trả `{"pick": 3}` (Cognitive
Overload) đúng định dạng, không lỗi.

## Luồng chạy

1. **Phát hiện:** shop trống (màn chọn lõi che mất shop) → loop đọc số vòng.
   Chỉ chạy khi vòng là 2-1 / 3-2 / 4-2 và vòng đó chưa chọn lần nào.
   Carousel (2-4, 3-4...) cũng làm shop trống nhưng không phải vòng lõi nên bỏ qua.
2. **OCR tên lõi:** `GameStateReader.ReadAugmentNamesAsync()` chụp 3 ô tên
   (xem `GameStateAugmentRectangle_1..3` trong `AutomaticSettings.cs`),
   phóng to 3×, OCR, chuẩn hoá dấu câu rồi đối chiếu `augment_name_map.json`.
   Cần cả 3 tên đều nằm trong map mới chạy tiếp; thiếu tên nào thì đợi poll sau
   (màn chọn lõi kéo dài ~30 giây, poll mỗi 5 giây nên có nhiều cơ hội).
3. **Hỏi model:** `state_builder.py loop_state.json --en --task augment
   --augments loop_augments.json --ask`, prompt đúng định dạng huấn luyện
   của model (README §3): dòng vòng + đội hình, rồi `1) Tên: mô tả.` cho
   3 lõi, kết thúc bằng `Chọn 1 lõi. Nghĩ ngắn rồi trả JSON: {"pick": 1|2|3}`.
   Không có tag `[MetaTFT: ...]` vì chưa scrape hạng S/A/B/C/D (README nói
   tag này không bắt buộc).
4. **Bấm:** `PlanExecutor.ClickAugmentAsync(pick)` bấm giữa lá bài đã chọn.
   Chọn lõi không hoàn tác được nên DryRun chỉ ghi log, không bấm thật.
   Đã chọn rồi thì ghi lại `_lastAugmentStage`, vòng sau không hỏi lại;
   sang ván mới (về 1-1) thì reset.

## File liên quan

| File | Đổi gì |
|---|---|
| `augment_name_map.json` (+ `build_augment_map.py`) | Map 337 lõi zh → {en, desc_en, tier}: topmeta.gg (en+zh, ghép theo thứ tự JSON-LD, đã kiểm chứng 5 cặp) + tft.ninja (mô tả + bậc bạc/vàng/lăng kính). 279 lõi có mô tả (high), 58 lõi chỉ có tên (medium). |
| `state_builder.py` | Thêm `--task augment` + `--augments <file>`: `translate_augments()`, `render_augment_prompt()`, kiểm tra `pick` 1..3. Lưu ý: docstring cũ ghi `--task economy|augment` nhưng economy chưa bao giờ làm — đã sửa lại, chỉ có plan và augment. |
| `Services/GameStateReader.cs` | Thêm `ReadAugmentNamesAsync()` + `AugmentReadResult` (tên, số tên khớp map, map đã load chưa, log) + `CleanAugmentName()` (chuẩn hoá : → ：, ! → ！, Ⅱ → II) + ctor nhận `augmentMapPath`. |
| `DataClass/AutomaticSettings.cs` | Thêm `GameStateAugmentRectangle_1..3` (khai báo, mặc định, Clone, Equals). |
| `DataClass/StaticData/TftExecutorCoordinateTemplates.cs` | Thêm `AugmentCard(index)` (1-3): tâm X -350/0/+350, Y -540, 300×420. |
| `Services/AutomaticSetCoordinates/AutomationService.cs` | Thêm `GetAugmentCardRectangle(index)`. |
| `Services/PlanExecutor.cs` | Thêm `ClickAugmentAsync(pick)` → bool (true = đã bấm thật). |
| `Services/RoundLoopService.cs` | Poll shop trống → `TryAugmentAsync()`; thêm `RunAugmentCycleAsync()`; tách `CheckPrerequisitesAsync()` dùng chung cho cả 2 loại cycle; `RunStateBuilderAsync()` thêm `extraArgs`. |
| `Forms/NecessaryForm/MainForm.cs` | Truyền đường dẫn `TFT/augment_name_map.json` cho GameStateReader. |
| `test_augment.py` | Mirror Python: clean tên, map, cổng vòng, prompt, pick. |

## Test đã chạy (2026-12-11)

- `test_augment.py`: PASS toàn bộ (clean tên, 3/3 khớp map, cổng vòng 2-1/3-2/4-2,
  chặn chọn lại cùng vòng, reset khi sang ván mới, prompt đúng định dạng README,
  lõi lạ vẫn giữ tên Trung + cảnh báo).
- `state_builder.py --task augment --ask` với bộ 3 lõi trong README
  (D个痛快！/变形重组器/认知过载, đội Pentakill Kayle Olaf, vòng 3-2):
  model trả `{"pick": 3}` — chọn Cognitive Overload, không lỗi. Lưu ý: test
  độc lập trước đây dùng "Cognitive Tax" (lõi yếu, đã bị thay bằng Cognitive
  Overload) nên model chọn 1; lần này lõi thứ 3 mạnh hơn hẳn nên model đổi
  sang 3 là hợp lý, không phải lỗi.
- Hồi quy: round plan `--en` không `--ask` vẫn cho prompt và `state_en`
  giống hệt kết quả đã lưu (`result-rebuilt.json`).
- `test_roundloop.py`, `test_gamestate.py`, `test_executor.py`: PASS.
- C# stub compile: **đã xong 2026-12-11 chiều** — đồng bộ file `RoundLoopService.cs`
  đã sửa vào `compile-check`, build lại: **0 lỗi**, 42 warning CA1416 (giống
  mọi lần, chỉ là cảnh báo build trên Linux). Không cần bấm "Build lại" nữa.
  `test_augment.py`, `test_roundloop.py`, `test_gamestate.py`,
  `test_executor.py` đều PASS sau đó.

## C# stub compile — 2 lỗi đã sửa, build lại đã PASS (2026-12-11 chiều)

1. `RoundLoopService.cs`: `TryGetValue<int>(out int pick)` trong chuỗi `||`
   làm compiler không chứng minh được `pick` đã gán. Đã viết lại dùng
   `JsonValue.TryGetValue` với `pick` khai báo trước.
2. Stub `AutomationService` trong `compile-check/stubs/Stubs.cs` thiếu
   `GetAugmentCardRectangle` (file thật đã có, stub chưa có). Đã thêm.

Build lại: `dotnet build ~/workspace/tmp-dotnet/compile-check/compile-check.csproj`
→ **0 lỗi**, 42 warning CA1416. Lưu ý: bản copy `RoundLoopService.cs` trong
`compile-check` từng còn code cũ, đã đồng bộ lại từ file thật trước khi build.

## Cần hiệu chỉnh trên máy thật (chưa đo được)

- **3 ô tên lõi** (`GameStateAugmentRectangle_1..3`, mặc định 490/840/1190,
  y 410, 240×32): chỉ là ước lượng vị trí tên trên lá bài ở 1920×1080.
  Bật loop lên, vào màn chọn lõi, xem ảnh `GameStateDebug/海克斯*.png`
  rồi chỉnh lại ô chữ nhật cho khớp chữ thật.
- **3 ô bấm lá bài** (`AugmentCard`, tâm X 610/960/1310, Y 540): cũng là
  ước lượng. Dùng `GetAllRectangles()` hoặc chạy DryRun rồi xem log tọa độ
  trước khi cho bấm thật.
- OCR tên lõi dài (vd "棱彩巡演：K/DA") dễ đọc sai dấu câu — `CleanAugmentName`
  đã chuẩn hoá các trường hợp thường gặp, tên nào vẫn không khớp map sẽ hiện
  trong log để bạn biết ô nào lệch.

## Giới hạn còn lại

- Model chỉ chọn theo tên + mô tả, không có hạng MetaTFT (S/A/B/C/D) vì
  chưa scrape. Muốn thêm thì lấy từ topmeta.gg tier list rồi nhét vào prompt
  dạng `[MetaTFT: chung S]` như ví dụ trong README.
- Không hỗ trợ task economy của model (roll/save theo kinh tế) — state_builder
  chưa từng làm phần này.
- PC vẫn cần: copy `augment_name_map.json` vào thư mục `TFT` cạnh exe cùng
  với `state_builder.py` và 2 map cũ; build toàn bộ project WinForms trên PC;
  chạy DryRun trước.

## Cảnh báo

Tự chơi bằng bot/script vi phạm điều khoản Riot, có nguy cơ ban vĩnh viễn.
Chỉ test trên tài khoản phụ, không bao giờ dùng tài khoản chính.
