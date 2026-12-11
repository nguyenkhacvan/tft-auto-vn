# Danh sách tính năng + trạng thái kiểm chứng

Ngày cập nhật: 11/12/2026. Mọi kết quả test dưới đây đều đã chạy thật
ngày 11/12/2026 (trong sandbox hoặc hỏi model thật); phần nào chưa test
thì ghi rõ là **chưa test**. Không có con số nào ước tính mà không ghi chú.

## 1. State builder — dịch state, hỏi model, kiểm tra plan

File: `TFT/state_builder.py` (+ `state_example.json`).

- Nhận state game bằng tên tiếng Trung (đúng như JinChanChanTool
  OCR/dùng trong `HeroData.json` và `Equipment.json`), dịch sang tiếng
  Anh bằng 3 bảng map đã kiểm chứng, dựng đoạn text state đúng format
  model đã train (prompt tiếng Việt, tên tướng/tộc/đồ/lõi tiếng Anh).
- Hỏi model qua llama-server (`POST /v1/chat/completions`, temperature
  0.2, max_tokens 260), parse JSON trong phần sau `</think>`.
- **Validator kiểm tra plan với state thật trước khi thực thi**: mua
  phải có trong shop + đủ vàng; bán phải ở hàng chờ; vào sân phải ở
  hàng chờ (hoặc vừa mua); ra sân phải đang trên sàn; carry và hàng
  trước phải có trên sàn sau khi vào/ra; không vượt số tướng tối đa;
  action save/level/roll phải đủ vàng; đồ ghép phải đủ đồ lẻ trong đồ
  chờ (trừ dần theo từng món), không trùng đồ tướng đã có, không quá
  3 đồ/tướng; đồ Radiant/huy hiệu không công thức thì cảnh báo.
  Validator chỉ kiểm tra **tính hợp lệ**, không chấm **độ hay**.
- Cờ `--en`: state đã là tiếng Anh thì bỏ qua bước dịch (vòng lặp dùng).
- Task augment: `--task augment --augments <file>` — xem mục 7.

**Test thật đã chạy (11/12/2026):**

- Text state dựng ra gần như giống hệt ví dụ trong README của tác giả
  (chỉ khác: builder liệt kê đủ cả Slayer 1 và True Damage 1 mà ví dụ
  gốc bỏ sót, và viết "Hand of Justice"/"Tear of the Goddess" theo đúng
  tên chuẩn).
- Hỏi model trên state mẫu: plan khớp đáp án mẫu **6/8 trường** (save,
  mua Neeko, bán Swain+Yone, K'Sante+Qiyana vào, Viego ra, carry Ekko;
  lệch: đồ Evelynn và hàng trước thiếu K'Sante).
- **Validator bắt được toàn bộ lỗi ở phần đồ** (đúng chỗ model yếu
  nhất): Ekko đã có Evenshroud + Spirit Visage rồi mà model lại ghép
  thêm; Giant's Belt (đồ lẻ) lọt vào ô đồ hoàn chỉnh; cả 3 món cho
  Evelynn đều không ghép được từ đồ chờ. Chạy 2 lần cùng một state,
  phần đồ model bịa khác nhau mỗi lần — nên **không bao giờ thực thi
  trường `items` khi chưa qua validator**.
- Dựng lại map đồ trưa 11/12 rồi test lại (`result-rebuilt.json`):
  state và prompt giống hệt lần trước; plan khớp 6/8 trường như cũ,
  validator bắt đủ 6 lỗi đồ.
- Hồi quy `--en` không `--ask`: prompt và `state_en` giống hệt kết quả
  đã lưu (`result-rebuilt.json`).

**Giới hạn:** Akali gộp 2 bản nên tộc đếm là hợp của cả hai (K/DA +
True Damage + Freestyle), cần xem tộc trên bàn để biết bản nào. Tên đồ
Ornn artifact/support item mức low/medium vẫn dịch nhưng có cảnh báo.
Builder nhận state từ file JSON — phần nối với output OCR là do vòng
lặp làm, không phải builder.

## 2. Bảng map tên Set 19 (Trung → Anh)

| Bảng | Số lượng | Nguồn và kiểm chứng |
|---|---|---|
| Tướng `set19_champion_name_map.json` | 93 tên | Tên Trung từ `HeroData.json` của JinChanChanTool v7.8.0 (`S19_云顶`); tên Anh đối chiếu Riot Data Dragon 15.24.1 (86/93 khớp trực tiếp) + roster patch 19.1 từ tft.ninja (94 unit). Nhóm vàng 15/18/16/22/18/4. Ngoại lệ: Akali gộp 2 bản (K/DA + True Damage). |
| Tộc/hệ `set19_trait_name_map.json` | 47 mục | Kiểm chứng bằng cách nối tên tướng đã xác minh với bảng tiếng Anh từ file game patch 19.1 (tft.ninja): **93/93 tướng khớp chính xác**. |
| Đồ `set19_item_name_map.json` | 147 đồ, 55 công thức | Tên đối chiếu Riot Data Dragon 16.24.1; công thức kiểm chứng từng món trên trang chi tiết tft.ninja (52/52 món có công thức + 3 vương miện đều khớp). Mức tin cậy: 66 high, 80 medium, 0 low, 1 unverified (暗行者之爪 — không có tên Anh trong cả Data Dragon lẫn tft.ninja). |
| Lõi `augment_name_map.json` | 337 lõi | topmeta.gg (bản en + zh, ghép theo thứ tự JSON-LD, đã kiểm chứng 5 cặp tên thật) + tft.ninja (mô tả + bậc bạc/vàng/lăng kính). 279 lõi có mô tả (high), 58 lõi chỉ có tên (medium). |

Lưu ý: file map đồ từng bị ghi đè nhầm trưa 11/12 bằng một bản dựng dở
(chỉ 82/147 món, sai format) rồi được dựng lại bằng `rebuild_item_map.py`
và kiểm chứng đầy đủ — xem `README_STATE_BUILDER.md`.

## 3. Executor — thực thi plan bằng chuột/phím

File: `Services/PlanExecutor.cs` (~1100 dòng),
`DataClass/StaticData/TftExecutorCoordinateTemplates.cs`,
`Services/AutomaticSetCoordinates/AutomationService.cs` (thêm hàm).

- Thứ tự cố định: **bán → mua → xuống sân → lên sân → hợp đồ → xếp
  hàng trước → nâng cấp/refresh**.
- Bán: kéo từ hàng chờ tới khu vực shop. Hoàn tiền theo luật game:
  1★ = giá gốc, 2★ = 3× giá − 1, 3★ = 9× giá − 1.
- Mua: click đúng ô shop (đủ vàng + hàng chờ còn chỗ mới mua). Mua xong
  hàng chờ đủ 3 con giống nhau thì tự gộp sao (3×1★ → 2★) như game.
- Xuống sân: kéo từ bàn cờ về hàng chờ còn trống. Lên sân: tướng hàng
  trước đứng hàng 1 (trái → phải), carry đứng hàng 4 giữa, còn lại đứng
  hàng 2. Kéo vào ô đã có tướng thì đổi chỗ như game.
- Hợp đồ: chỉ hợp đồ hoàn chỉnh, và chỉ khi cả 2 đồ lẻ đều đang ở thanh
  đồ mới bắt đầu kéo (tránh kéo dở một nửa rồi mới biết thiếu). Đồ đã
  có rồi, đồ lẻ, huy hiệu/đồ Radiant đều bỏ qua và ghi log.
- Hàng trước: chỉ dời tướng chưa đứng hàng 1, tới ô trống ngoài cùng
  bên trái của hàng 1.
- Nâng cấp 4 vàng, roll 2 vàng, roll xong thì shop coi như đổi mới.
- **DryRun mặc định bật.** Mỗi bước đều kiểm tra lại trong model nội bộ
  trước khi hành động (tướng có đúng ở vị trí đó không, vàng có đủ
  không, ô có trống không); không hợp lệ thì bỏ qua + ghi log, không
  bấm bừa. Hủy bất cứ lúc nào bằng CancellationToken; chuột không bao
  giờ kẹt ở trạng thái nhấn (khối `finally` luôn nhả chuột).
- Vị trí bàn cờ tự giữ theo thứ tự: `executor_positions.json` → vị trí
  đội hình đã xếp sẵn trong tool → không tìm thấy thì bỏ qua + ghi log.
  Mặc định `LineupRow1IsFront = false` (`gameRow = 5 − editorRow`).

**Test thật đã chạy (11/12/2026, trong sandbox, không cần game):**

- C# biên dịch đối chiếu stub (.NET SDK 8.0): `PlanExecutor.cs` +
  `TftExecutorCoordinateTemplates.cs` build sạch **0 warning 0 error**;
  file `AutomationService.cs` đã sửa cũng build sạch cùng
  `CoordinateCalculationService.cs` và các template thật.
- `test_executor.py` chạy 3 kịch bản, đều **PASS**:
  1. Plan thật từ `result-rebuilt.json`: 6 lỗi đồ đều bị chặn đúng như
     validator; vàng 44 → 50 (bán Swain +3, Yone +4, mua Neeko −1),
     bàn đủ 7/7. Test này bắt được một bug đếm trùng nguyên liệu
     (Blue Buff cần 2 giọt nước mắt nhưng chỉ có 1 — bản C# đầu tiên
     cũng mắc, đã sửa cả hai bên).
  2. Plan sạch: Sterak's Gage hợp thành công (kiếm + đai đều có), Ekko
     lên hàng trước, 0 bước bị bỏ qua.
  3. Edge: thiếu vàng thì bỏ qua từng món, không mua quá số vàng có;
     roll xóa shop.

**Chưa test:** build cả project WinForms trên PC; tọa độ bàn/hàng chờ/
thanh đồ chưa đo trên máy thật; hợp sao trên bàn chưa mô phỏng (chỉ có
hợp sao ở hàng chờ); tên trùng nhau trên bàn thì tìm con đầu tiên.

## 4. GameStateReader — đọc số trong game

File: `Services/GameStateReader.cs`, `DataClass/AutomaticSettings.cs`
(thêm 5 ô), `Services/CardService.cs` (thêm property `OcrService`).

- Đọc vàng, cấp, XP, máu, vòng đấu (dạng `"4-3"`) bằng OCR số: chụp ô
  theo hình chữ nhật trong `AutomaticSettings`, phóng to 3×, dùng chung
  engine `QueuedOCRService` của CardService (không new thêm engine),
  chỉ lấy phần số rồi kiểm tra khoảng (vàng 0–999, cấp 1–11, XP 0–200,
  máu 0–100, vòng 1–9). Đọc không ra thì trả `null`, không đoán số.
- Về whitelist chữ số: đã tra tài liệu chính thức Sdcb.PaddleOCR 3.0.1
  — `PaddleOcrAll` chỉ có `AllowRotateDetection` /
  `Enable180Classification`, **không có API whitelist**, nên không dùng
  whitelist mà dùng "phóng to + chỉ lấy số + kiểm tra khoảng".
- `ToStateJson` xuất đúng tên trường của state builder
  (`gold/level/xp/xp_max/hp/stage "4-3"`); trường nào `null` thì không
  xuất hiện.
- Mặc định bật `DumpDebugImages = true`: ảnh chụp từng ô lưu vào
  `GameStateDebug/<tên>_<giờ>.png` cạnh file exe để hiệu chỉnh.

**Test thật đã chạy (11/12/2026, trong sandbox, không cần game):**

- C# biên dịch đối chiếu stub: **0 lỗi** (42 warning CA1416 — chỉ là
  cảnh báo "API System.Drawing chỉ hỗ trợ Windows" khi build trên
  Linux, project thật target `net8.0-windows` nên không áp dụng).
- `test_gamestate.py` **PASS** toàn bộ: vàng/cấp/máu (số lẻ, chữ thừa,
  quá khoảng), XP/vòng (dạng "24/32", "4-3", thiếu số, 3 số, quá
  khoảng), quy tắc "10×10 là chưa cấu hình", `ToStateJson` chỉ xuất
  trường đã biết (round gộp vào stage, không xuất riêng).

**Chưa test:** độ chính xác OCR số trên màn hình game thật; 4/5 ô
(vàng tính từ template `GoldAmount` có sẵn) là ước tính, chưa đo;
chưa có giao diện Settings để chọn 5 ô này bằng chuột.

## 5. RoundLoopService — vòng lặp tự động

File: `Services/RoundLoopService.cs`, `Services/CardService.cs`
(thêm `GetCurrentShopNames()`), `Forms/NecessaryForm/MainForm.cs`
(`StartRoundLoop()` / `StopRoundLoop()`).

- Poll shop mỗi 5 giây; chỉ khi **shop liên tiếp 2 lần giống hệt nhau**
  (chống OCR rung và đọc rách) + shop đó chưa chạy rồi + lần chạy trước
  đã cách ít nhất 15 giây mới chạy một cycle.
- Một cycle: đọc số → gộp state (model executor làm nền, số + shop mới
  + đội hình ghi đè) → `state_builder.py --en --ask` → validator kiểm
  tra → executor chạy plan (DryRun mặc định bật).
- Trước khi gọi model: kiểm tra llama-server có nghe ở
  `127.0.0.1:8080` không (TCP connect 2 giây); model quá 180 giây không
  trả thì kill process.
- An toàn: lỗi ở bước nào thì dừng ở bước đó, ghi log, vòng sau thử
  lại; cùng một lý do bỏ qua chỉ log một lần; `Start()` chỉ mở high
  light OCR khi cả high light lẫn auto-buy đều chưa chạy; `Stop()`
  kiểm tra cancellation trước khi động chuột.

**Test thật đã chạy (11/12/2026):**

- `state_builder.py --en` kiểm chứng thật với model: prompt giống hệt
  bản ghi cũ (so ký tự), plan khớp **7/7 trường không phải đồ**,
  validator vẫn bắt đủ lỗi đồ của lần chạy mới (5 cảnh báo, đồ khác
  nhau do model lấy mẫu ở temperature 0.2).
- `test_roundloop.py` **PASS** toàn bộ: shop phải ổn định 2 lần mới
  chạy, shop đã chạy rồi không chạy lại, gap 15 giây chặn chạy liền,
  thiếu số thì bỏ qua, gộp state đúng.
- C# biên dịch đối chiếu stub: **0 lỗi** (42 warning CA1416 như trên).

**Giới hạn:** vòng đầu tiên bàn/hàng chờ trong model của executor đang
trống (nó chỉ biết những gì nó tự mua/tự đặt); tướng bạn tự tay mua
trước khi bật vòng lặp sẽ không có trong state — executor sẽ bỏ qua
bước đó và ghi log. Muốn đọc bàn thật thì phải làm template matching
chân dung (chưa làm).

## 6. Công tắc "Tự động chơi" trên giao diện

File: `Forms/NecessaryForm/MainForm.Designer.cs`,
`Forms/NecessaryForm/MainForm.cs` (`capsuleSwitch_自动回合`,
handler `capsuleSwitch4_IsOnChanged`, `OnRoundLoopChanged`).

- Công tắc mới ở hàng thứ hai trong khu vực người dùng, bên phải ô
  chọn mùa, nhãn **"Tự động chơi"**. Bật lên gọi
  `RoundLoopService.Start()`, tắt gọi `Stop()`.
- Đồng bộ 2 chiều theo đúng mẫu 3 công tắc cũ (high light, tự mua bài,
  tự refresh shop): service đổi trạng thái cũng tự gạt công tắc về đúng
  vị trí (`IsRunningChanged` + `OnRoundLoopChanged`, có cờ
  `_isSyncingRoundLoop` chống gọi ngược).
- Bật công tắc "Tự động chơi" sẽ thấy cả công tắc high light bật theo
  nếu cả high light lẫn auto-buy đều chưa chạy — là bình thường (xem
  mục 5).

**Test thật đã chạy (11/12/2026):** kiểm tra bằng grep — mọi tham chiếu
đều trỏ đúng field, hai file cân bằng ngoặc, property của công tắc mới
giống hệt công tắc cũ; C# build lại vẫn 0 lỗi (đối chiếu stub).
**Chưa test:** build cả project WinForms trên PC, bấm công tắc thật
trong game.

## 7. Giới hạn roll mỗi vòng

File: `Services/RoundLoopService.cs` (`Options.MaxRollsPerRound`,
mặc định 3), `Services/PlanExecutor.cs` (`ExecuteResult.Rolled`,
`IsDryRun`).

- Mỗi vòng đấu (khóa `stage-round`, ví dụ `4-3`) chỉ được roll tối đa
  3 lần; sang vòng mới bộ đếm tự về 0. Đặt `MaxRollsPerRound = 0` là
  không giới hạn.
- Chỉ roll thật mới tính: đếm sau khi chạy plan xong, dựa vào
  `ExecuteResult.Rolled` — chỉ khi executor thật sự bấm nút refresh
  mới tính. Vàng không đủ nên executor bỏ qua roll thì không tính.
  Roll trong DryRun không tính.
- Hết lượt mà model vẫn bảo roll: vòng lặp đổi action thành `save`
  trước khi chạy plan — mua/bán/lên sân/hợp đồ/xếp hàng trước vẫn chạy
  bình thường, chỉ không bấm refresh.

**Test thật đã chạy (11/12/2026):** `test_roundloop.py` **PASS** toàn
bộ phần roll cap: đủ 3 lần thì action roll bị đổi thành save (save/
level không bị đổi), đổi vòng thì bộ đếm về 0, roll trong DryRun và
roll bị bỏ qua vì thiếu vàng đều không tính, `MaxRollsPerRound = 0`
thì không bao giờ chặn. C# stub compile 0 lỗi.

## 8. Chọn lõi (augment) tự động

File: `Services/GameStateReader.cs` (`ReadAugmentNamesAsync`),
`Services/PlanExecutor.cs` (`ClickAugmentAsync`),
`Services/RoundLoopService.cs` (`TryAugmentAsync`,
`RunAugmentCycleAsync`), `TFT/augment_name_map.json`,
`TFT/state_builder.py` (`--task augment`).

- Phát hiện: shop trống (màn chọn lõi che mất shop) → đọc số vòng.
  Chỉ chạy khi vòng là **2-1 / 3-2 / 4-2** và vòng đó chưa chọn lần
  nào. Carousel (2-4, 3-4…) cũng làm shop trống nhưng không phải vòng
  lõi nên bỏ qua.
- OCR 3 tên lõi (phóng to 3×, chuẩn hoá dấu câu, đối chiếu
  `augment_name_map.json`). Cần **cả 3 tên đều nằm trong map** mới chạy
  tiếp; thiếu tên nào thì đợi poll sau (màn chọn lõi kéo dài ~30 giây,
  poll mỗi 5 giây nên có nhiều cơ hội).
- Hỏi model bằng `state_builder.py --task augment`, prompt đúng định
  dạng huấn luyện của model: dòng vòng + đội hình, rồi
  `1) Tên: mô tả.` cho 3 lõi, kết thúc bằng
  `Chọn 1 lõi. Nghĩ ngắn rồi trả JSON: {"pick": 1|2|3}`. Không có tag
  `[MetaTFT: ...]` vì chưa scrape hạng S/A/B/C/D (README của model nói
  tag này không bắt buộc).
- Bấm lá bài đã chọn bằng `ClickAugmentAsync(pick)`. Chọn lõi không
  hoàn tác được nên DryRun chỉ ghi log, không bấm thật. Mỗi vòng chỉ
  chọn 1 lần; sang ván mới (về 1-1) thì reset.

**Test thật đã chạy (11/12/2026):**

- `test_augment.py` **PASS** toàn bộ (clean tên, 3/3 khớp map, cổng
  vòng 2-1/3-2/4-2, chặn chọn lại cùng vòng, reset khi sang ván mới,
  prompt đúng định dạng README, lõi lạ vẫn giữ tên Trung + cảnh báo).
- `state_builder.py --task augment --ask` với bộ 3 lõi trong README
  (D个痛快！/变形重组器/认知过载, đội Pentakill Kayle Olaf, vòng 3-2):
  model trả `{"pick": 3}` — chọn Cognitive Overload, không lỗi.
  (Test độc lập trước đây dùng "Cognitive Tax" — lõi yếu, đã bị thay
  bằng Cognitive Overload — nên model chọn 1; lần này lõi thứ 3 mạnh
  hơn hẳn nên model đổi sang 3 là hợp lý, không phải lỗi.)
- Hồi quy: round plan `--en` không `--ask` vẫn cho prompt và `state_en`
  giống hệt kết quả đã lưu.
- C# stub compile: lần build đầu báo 2 lỗi (biến `pick` chưa gán chắc
  chắn; stub thiếu `GetAugmentCardRectangle`), đã sửa trong file rồi
  build lại: **0 lỗi**, 42 warning CA1416 như mọi lần.

**Chưa test:** 3 ô tên lõi + 3 ô bấm lá bài là ước tính 1920×1080,
chưa hiệu chỉnh trên máy thật; model chỉ chọn theo tên + mô tả, không
có hạng MetaTFT.

## 9. Model LLM_TFT — điểm mạnh / điểm yếu đã đo

Model: LoRA rank 8 trên Qwen3-0.6B, tiếng Việt, chuyên quyết định TFT
Set 19 patch 19.1. File `tft-qwen3-0.6b-q8_0.gguf` (Q8_0, 610 MB /
639.447.008 byte), SHA-256
`3fdf0cc117b2644cb19e5b31a457c4eb8ce48571a06be2328fdb4266fa33dca1`
(khớp mã tác giả). Chạy bằng llama-server, temperature 0.2,
max_tokens 260. Tốc độ tác giả đo trên A18 Pro: 40–50 token/giây khi
chạy riêng, 20–30 token/giây khi game đang chạy; test trong sandbox
trên CPU đạt ~7–15 token/giây.

**Điểm tác giả công bố (greedy decoding, tập test riêng):**

| Phần | Điểm |
|---|---|
| Round plan trung bình | 0,888 |
| Mua (F1) | 0,97 |
| Bán (F1) | 1,00 |
| Vào sân (F1) | 0,95 |
| Ra sân (F1) | 0,94 |
| Hàng trước (F1) | 0,98 |
| Carry đúng | 0,74 |
| Ghép đồ (F1) | 0,68 |
| Economy (so với pro) | ~0,70 |
| Kiến thức | 0,60 |

**Test độc lập của repo này (11/12/2026, 4 ví dụ trong README tác giả):**

- Round plan: JSON parse được, khớp đáp án mẫu **6/8 trường**.
- Economy: model chọn save, đáp án mẫu là roll (vòng 4-6, 2 vàng,
  máu 28) — lệch nhãn mẫu; economy là mảng yếu của model.
- Augment: chọn 1 (Rolling For Days), khớp đáp án mẫu.
- Kiến thức: **hỏng.** Hỏi "Build đồ cho Ahri thế nào?" model trả
  "Ahri là tướng 4 vàng, 4 vàng, 4 vàng. Chưa phải lúc tiêu vàng, giữ
  sảnh, lên 3 sao." — lặp từ, không trả lời câu hỏi. **Không dùng model
  để hỏi kiến thức.**

## 10. Chưa làm (tổng hợp)

- Chưa build cả project WinForms trên PC; chưa chạy một ván thật nào
  (kể cả DryRun trong game thật); chưa đo độ chính xác OCR trên màn
  hình game thật.
- Chưa đọc được bàn/hàng chờ/đồ thật (cần template matching chân dung
  tướng + icon đồ).
- Chưa đi carousel, chưa nhặt orb đồ sau vòng quái.
- Chưa hỗ trợ task economy của model (`state_builder.py` chỉ làm task
  plan và augment).
- Chưa có giao diện Settings để chọn 5 ô số + 3 ô tên lõi bằng chuột
  (tạm sửa trực tiếp trong code).
- Tọa độ toàn bộ là ước lượng 1920×1080, chưa đo trên máy thật (trừ ô
  vàng tính từ template `GoldAmount` có sẵn).
- Model chỉ đúng Set 19 patch 19.1; có thể tự mâu thuẫn giữa các vòng.
