# AGENTS.md — Hướng dẫn cho agent phát triển tiếp repo này

File này dành cho **bất kỳ agent (AI) nào** tiếp tục phát triển, sửa lỗi
hoặc thêm tính năng cho repo `tft-auto-vn`. Đọc hết file này trước khi
sửa bất kỳ dòng code nào. Ngôn ngữ làm việc của repo là **tiếng Việt**
(tài liệu, log, giao diện); tên tướng/tộc/đồ/lõi trong code là **tiếng Anh**,
dữ liệu game gốc là **tiếng Trung** (không dịch — xem mục 3).

## 1. Repo này là gì

Bot TFT Set 19 tự chơi: **LLM_TFT** (model Qwen3 0.6B fine-tune, chạy
local bằng llama.cpp) làm "bộ não" quyết định, **JinChanChanTool**
(C# WinForms, OCR PaddleOCR + bấm chuột/phím thật) làm "tay".
Giao diện tiếng Việt, giấy phép **GPL-3.0**.

Luồng một cycle vòng đấu:

```
shop OCR (CardService) → số trong game (GameStateReader)
  → gộp state (executor bookkeeping + số mới + shop mới)
  → state_builder.py --en --ask → hỏi model qua llama-server
  → validator kiểm tra plan → PlanExecutor thực thi
  → (shop trống ở 2-1/3-2/4-2 → cycle chọn lõi thay vì cycle vòng đấu)
```

Chi tiết kiến trúc: `README.md` (mục "Cách hoạt động"), tài liệu từng
mảnh trong `tests/README_*.md`, nghiên cứu vòng lặp trong
`tests/RESEARCH_LOOP.md`.

## 2. Bản đồ repo

| Đường dẫn | Vai trò |
|---|---|
| `SourceCode/JinChanChanTool/Services/PlanExecutor.cs` | Thực thi plan bằng chuột/phím; giữ model nội bộ (bàn/hàng chờ/đồ chờ/vàng) |
| `SourceCode/JinChanChanTool/Services/GameStateReader.cs` | OCR 5 số + 3 tên lõi; phóng to 3×, chỉ lấy số, kiểm tra khoảng |
| `SourceCode/JinChanChanTool/Services/RoundLoopService.cs` | Vòng lặp: poll shop 5s, shop ổn định 2 lần + cách ≥15s mới chạy cycle; chọn lõi; giới hạn roll |
| `SourceCode/JinChanChanTool/Services/CardService.cs` | Đọc shop gốc của tool (đã thêm `OcrService`, `GetCurrentShopNames()`) |
| `SourceCode/JinChanChanTool/Services/QueuedOCRService.cs` | Wrapper PaddleOCR (không sửa trừ khi hiểu rõ) |
| `SourceCode/JinChanChanTool/Services/AutomaticSetCoordinates/AutomationService.cs` | Lấy hình chữ nhật ô bàn/hàng chờ/đồ/bán/lõi |
| `SourceCode/JinChanChanTool/DataClass/StaticData/TftExecutorCoordinateTemplates.cs` | Tọa độ ước lượng 1920×1080 |
| `SourceCode/JinChanChanTool/DataClass/AutomaticSettings.cs` | 5 ô số + 3 ô tên lõi (khai báo, ctor, Clone, Equals) |
| `SourceCode/JinChanChanTool/DataClass/ManualSettings.cs` | Ngôn ngữ mặc định `vi-VN` |
| `SourceCode/JinChanChanTool/Forms/NecessaryForm/MainForm.cs` | Nối executor/reader/loop; công tắc `capsuleSwitch_自动回合` ("Tự động chơi") |
| `SourceCode/JinChanChanTool/Forms/NecessaryForm/MainForm.Designer.cs` | Vị trí công tắc mới (hàng 2, bên phải ô chọn mùa) |
| `SourceCode/JinChanChanTool/Resources/Languages/{zh-CN,en-US,vi-VN}.json` | Chuỗi giao diện theo ngôn ngữ |
| `TFT/state_builder.py` | Dịch state → dựng prompt → hỏi model → kiểm tra plan (task plan + augment) |
| `TFT/set19_*.json`, `TFT/augment_name_map.json` | Bảng map tên Trung → Anh (tướng/tộc/đồ/lõi) |
| `tests/test_*.py` | Bản mirror Python của logic C# — test không cần game |
| `docs/` | Hướng dẫn build/sử dụng/tính năng/thiếu sót-roadmap |

## 3. Luật bất di bất dịch (phá là hỏng)

1. **Không dịch, không sửa tên game tiếng Trung** trong dữ liệu:
   `HeroData.json`, `Equipment.json`, các map `set19_*.json`,
   `augment_name_map.json`. OCR đọc tiếng Trung từ game; sửa key là
   hỏng khớp. Chỉ dịch chuỗi **hiển thị** (label, nút, log, tooltip).
2. **Đọc map, đừng đoán tên.** Map tướng JSON có dạng
   `{metadata, map, champions}`, mỗi tướng dùng key **`en`** (không có
   `name_en`). Map đồ dạng `{map: zh→{en,type,confidence},
   recipes: en→[comp,comp]}`. Đồ `暗行者之爪` chưa có tên Anh (`en=null`).
3. **Validator và executor phải cùng một luật.** Cả hai đều kiểm tra:
   mua đủ vàng, bán đúng hàng chờ, vào/ra đúng vị trí, carry/front
   phải ở trên bàn sau khi vào/ra, tối đa 3 đồ/tướng, đồ phải ghép
   được từ đồ chờ (trừ đồ có sẵn công thức), không trùng đồ. Đổi luật
   ở một bên thì đổi cả bên kia.
4. **Thứ tự thực thi không đổi:** bán → mua → ra sân → vào sân →
   hợp đồ → xếp hàng trước → nâng cấp/roll. Lý do: bán giải phóng
   chỗ/vàng, mua trước khi vào sân, ra sân trước để trống ô, hợp đồ
   sau khi vào sân, xếp hàng cuối, roll/cấp cuối vì roll đổi shop.
5. **Không thay đổi format prompt của model một cách tùy tiện.**
   Prompt tiếng Việt + tên tiếng Anh là đúng format model đã train.
   Sửa prompt → phải hỏi lại model thật với state mẫu và so kết quả
   với bản ghi cũ (`tests/` có sẵn các file kết quả mẫu).
6. **DryRun mặc định bật.** Mọi code mới động chuột/phím phải tôn
   trọng `PlanExecutor.Options.DryRun` (DryRun = chỉ log, không động
   chuột). Không bao giờ đổi mặc định thành live.
7. **Tọa độ là ước lượng, trừ ô vàng.** Toàn bộ tọa độ bàn/hàng chờ/
   thanh đồ/ô số/ô tên lõi đều là ước lượng 1920×1080, chưa đo trên
   máy thật. Chỉ ô vàng tính từ template `GoldAmount` có sẵn của tool
   là có căn cứ. Đừng ghi chú thích nào nói tọa độ "đã đo" khi chưa đo.
8. **Không commit file nhị phân:** `*.gguf`, `*.pdiparams`, `*.png`,
   `*.ico`, `*.pdf` trong `Resources/`, `bin/`, `obj/`, `GameStateDebug/`,
   `TFT/loop_*.json`, `TFT/executor_positions.json`. Xem `.gitignore`.
9. **Chỉ test trên tài khoản phụ.** Bot tự chơi vi phạm điều khoản
   Riot, nguy cơ ban vĩnh viễn. Không bao giờ hướng dẫn chạy trên tài
   khoản chính.
10. **Giữ GPL-3.0.** Mọi file code mới thuộc repo này đều theo GPL-3.0.
    Sửa đổi lớn thì cập nhật `NOTICE.md` (ghi công XJYdemons + 34306
    giữ nguyên).

## 4. Quy trình làm một tính năng mới / sửa một lỗi

Làm theo đúng thứ tự này (đây là quy trình đã dùng cho toàn bộ repo):

1. **Đọc code liên quan + test mirror cũ** trước khi sửa.
2. **Viết/sửa bản mirror Python trước** (`tests/test_*.py`): mô phỏng
   logic mới bằng Python, chạy `python3 tests/test_<tên>.py` tới khi PASS.
   Mirror không động chuột — chỉ kiểm tra logic/model.
3. **Sửa code C#** theo đúng logic đã test ở mirror.
4. **Biên dịch đối chiếu (stub compile):** vì project WinForms chỉ
   build thật trên Windows, trên Linux dùng dotnet SDK 8 để biên dịch
   file thật đối chiếu với stub (xem mục 5). **0 lỗi mới được coi là
   xong.** 42 warning CA1416 là bình thường trên Linux (API chỉ có
   trên Windows).
5. **Cập nhật tài liệu:** `docs/TINH-NANG.md` (tính năng + trạng thái
   test), `docs/PHAT-TRIEN-THEM.md` (bỏ mục đã làm khỏi roadmap),
   `README.md` (nếu đổi cách dùng), `NOTICE.md` (nếu sửa đổi lớn).
6. **Chạy lại cả 4 test mirror** (`test_executor`, `test_gamestate`,
   `test_roundloop`, `test_augment`) — tất cả phải PASS trước khi
   coi là xong.

### Sửa lỗi (fix) — thêm 2 bước

- Viết test tái hiện lỗi **trước** khi sửa (thêm case vào mirror tương
  ứng). Sửa xong test phải PASS, các test cũ vẫn PASS.
- Ghi rõ trong commit message: lỗi gì, tái hiện thế nào, sửa ở đâu.

## 5. Build và test khi không có Windows

Môi trường Linux (VM này) **không** build được project WinForms thật.
Cách đã dùng cả ngày 11/12/2026:

- **dotnet SDK 8** (bản local, không có trong repo): kiểm tra bằng
  `dotnet --version` (phải ra 8.0.x). Nếu chưa có thì cài SDK 8, nhớ
  đặt `TMPDIR` sang thư mục có đủ dung lượng (thư mục `/tmp` mặc định
  chỉ ~512 MB tmpfs, cài SDK sẽ hết chỗ).
- **Stub project:** tạo project console nhỏ, chép file C# thật cần
  kiểm tra vào đó + viết stub tối thiểu cho các dependency
  (WinForms, PaddleOCR, service interface...), rồi `dotnet build`.
  Chỉ kiểm tra **lỗi biên dịch**, không chạy được logic WinForms.
- **Test Python:** chạy trực tiếp, không cần game:
  `python3 tests/test_executor.py` (và 3 file còn lại). Tất cả phải
  in `ALL ... TESTS PASSED`.
- **Test hỏi model thật:** cần llama-server đang chạy
  (xem mục 6). Không có server thì chỉ test được phần không `--ask`.

Trên PC Windows, build thật là:

```powershell
cd SourceCode\JinChanChanTool
dotnet build -c Release
```

## 6. Test hỏi model thật (cần llama-server)

```bash
# 1. Chạy server (giữ cửa sổ mở), model 639 MB lấy qua Git LFS từ fork itslong1501/LLM_TFT
./llama-server -m <đường dẫn tft-qwen3-0.6b-q8_0.gguf> -c 2048 --jinja --port 8080 --host 127.0.0.1
# Kiểm tra: curl http://127.0.0.1:8080/health  → {"status":"ok"}

# 2. Test state builder (không cần game)
python3 TFT/state_builder.py <file state json> --en --ask --json --out /tmp/result.json
# 3. Test chọn lõi
python3 TFT/state_builder.py <file state json> --en --ask --json --out /tmp/aug.json \
  --task augment --augments <file json danh sách 3 tên lõi tiếng Trung>
```

Tham số model: temperature 0.2, max_tokens 260, endpoint
`POST /v1/chat/completions`. Model trả JSON trực tiếp, không có khối
`<think>`. Lưu ý điểm yếu đã đo: **đồ (F1 0.68), carry (0.74),
economy (lệch), kiến thức (hỏng)** — đừng dùng model để hỏi kiến thức,
và mọi item/carry đều phải qua validator.

## 7. Những cái bẫy đã gặp (đừng gặp lại)

- **Blue Buff cần 2 Tear.** Khi kiểm tra đồ ghép, nếu 2 thành phần
  giống nhau thì phải có **2 bản** trong đồ chờ mới được kéo. Lỗi cũ:
  kéo 1 Tear rồi mới phát hiện thiếu Tear thứ hai.
- **Akali có 2 biến thể 5 vàng** (K/DA và True Damage). Map gộp làm
  một với tộc hợp nhất; tính tộc chỉ là gần đúng. Chưa có cách phân
  biệt trong code.
- **Game tự gộp sao trên bàn, executor không mô hình hóa.**
  Executor chỉ mô hình gộp sao trên hàng chờ (3×1★→2★, 3×2★→3★,
  giữ ô trái nhất). Gộp sao trên bàn xảy ra trong game thật nhưng
  model nội bộ không biết → state lệch dần.
- **Ván đầu executor không biết tướng tự tay mua.** Model nội bộ
  bắt đầu trống; chỉ tướng do chính nó mua/đặt mới được ghi nhớ.
  Muốn đọc thật phải làm template matching (xem `docs/PHAT-TRIEN-THEM.md` mục 1).
- **OCR số không có whitelist.** PaddleOCR (Sdcb 3.0.1) không có
  API whitelist đã xác minh. Cách làm: phóng to crop 3×
  (`HighQualityBicubic`), OCR cấu hình mặc định, rồi trích số và
  kiểm tra khoảng bằng code C#. Đọc không ra → trả `null`, **không
  đoán số**.
- **Ô chữ nhật cấu hình dùng sentinel 10×10.** `Rectangle(0,0,10,10)`
  nghĩa là "chưa cấu hình" (theo quy ước ô tên shop gốc). Reader bỏ
  qua ô nào width ≤10 và height ≤10. Đừng đặt ô thật nhỏ hơn 10×10.
- **Shop trống cũng là tín hiệu.** Poll thấy shop trống thì reset
  đếm ổn định và chạy nhánh chọn lõi (chỉ khi đúng vòng 2-1/3-2/4-2).
  Vòng carousel (2-4/3-4...) cũng trống shop nhưng bị chặn bởi cổng vòng.
- **Roll cap chỉ tính roll thật.** Roll ở DryRun không tính; roll bị
  executor bỏ qua (vd: thiếu vàng) không tính. Hết lượt mà model vẫn
  bảo roll thì đổi action thành save, các bước khác vẫn chạy.
- **Tên biến tiếng Trung trong code gốc.** Một số log/interpolated
  string của tool gốc chứa tên biến tiếng Trung (vd `{未刷新累积次数}`).
  Đó là identifier C#, không dịch được bằng cách dịch chuỗi — muốn
  sạch thì đổi tên biến kèm mọi chỗ dùng.
- **Comment trong code gốc để nguyên.** Không dịch comment/doc comment
  tiếng Trung trong code (không phải giao diện).
- **Đừng đụng tới zapret2.** Lệnh cấm trong repo này không liên quan,
  nhưng nhắc để khỏi nhầm: mọi hướng dẫn về chiến lược zapret2 đều
  nằm ngoài phạm vi (đây là repo TFT, không phải repo router).

## 8. Thêm ngôn ngữ giao diện mới

Chuỗi giao diện sống ở 2 nơi: file JSON
`Resources/Languages/<mã>.json` (key tra cứu, vd `MainForm.Msg.保存成功`)
và literal trong code (`.Text = "..."`, log). Thêm ngôn ngữ mới thì:

1. Copy `en-US.json` thành `<mã>.json`, dịch toàn bộ value (giữ nguyên
   key, giữ nguyên placeholder `{0}`, `{1}`).
2. Cập nhật `$meta.languageCode` và `$meta.nativeName`.
3. Kiểm tra: đủ key (không thiếu/thừa/trùng), không placeholder lệch,
   không value rỗng. `ScanAvailableLanguages()` tự phát hiện file mới.
4. Ngôn ngữ mặc định đổi ở `DataClass/ManualSettings.cs`
   (`Language = "vi-VN"`).

## 9. Checklist trước khi xong một thay đổi

- [ ] Mirror Python tương ứng đã sửa + PASS.
- [ ] Cả 4 test mirror PASS.
- [ ] Stub compile C# 0 lỗi (hoặc `dotnet build` trên Windows thành công).
- [ ] Không sửa tên game tiếng Trung trong dữ liệu.
- [ ] DryRun vẫn mặc định bật; không có code mới nào động chuột khi DryRun.
- [ ] Validator và executor cùng luật (nếu đổi luật).
- [ ] Tài liệu đã cập nhật (`docs/TINH-NANG.md`, `docs/PHAT-TRIEN-THEM.md`,
      `README.md` nếu đổi cách dùng, `NOTICE.md` nếu sửa đổi lớn).
- [ ] Không commit file nhị phân (kiểm tra `.gitignore`).
- [ ] Commit message tiếng Việt, mô tả rõ: làm gì, test nào đã chạy,
      còn gì chưa test.

## 10. Khi bí

- Đọc `tests/RESEARCH_LOOP.md` (nghiên cứu vòng lặp, giới hạn đã biết).
- Đọc `docs/PHAT-TRIEN-THEM.md` (roadmap — việc nào nên làm trước).
- Đọc `docs/TINH-NANG.md` mục 10 "Chưa làm" (danh sách thiếu sót).
- Nếu không chắc một tọa độ/hành vi trên game thật thì ghi rõ
  "chưa xác minh" — đừng ghi như đã đo.
