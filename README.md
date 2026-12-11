# TFT Auto VN — Bot TFT tự chơi bằng LLM

> ⚠️ **Chỉ test trên tài khoản phụ, không bao giờ dùng tài khoản chính.**
> Bot tự chơi (script, tự bấm chuột) vi phạm điều khoản dịch vụ của Riot,
> có nguy cơ **ban vĩnh viễn** tài khoản. Tác giả và người đóng góp không
> chịu trách nhiệm nếu tài khoản của bạn bị xử phạt. Repo này phục vụ mục
> đích nghiên cứu, học tập và thử nghiệm trên tài khoản phụ.

Bot tự chơi Đấu Trường Chân Lý (TFT) **Set 19, patch 19.1** trên client PC:
"não" là model ngôn ngữ **LLM_TFT** (Qwen3-0.6B fine-tune cho TFT, chạy
local bằng llama.cpp), "tay" là tool **JinChanChanTool** (đọc màn hình bằng
OCR PaddleOCR, bấm chuột/phím thật trong game). Toàn bộ giao diện, tài liệu
và prompt đều bằng **tiếng Việt** (tên tướng, tộc/hệ, đồ và lõi giữ nguyên
tiếng Anh như trong client game).

## Tính năng

- **Đọc shop tự động** — OCR 5 lá bài trong shop (tên tiếng Trung → tên
  tiếng Anh) bằng PaddleOCR, có sửa lỗi OCR theo từ điển.
- **Đọc số trong game** — vàng, cấp, kinh nghiệm, máu, vòng đấu (dạng
  `4-3`) bằng OCR số, phóng to 3×, kiểm tra khoảng hợp lý; đọc không ra
  thì trả `null`, không đoán số.
- **Kế hoạch vòng đấu bằng LLM** — model đọc state (vòng, cấp, vàng, máu,
  đội hình, sàn, hàng chờ, đồ chờ, shop, tộc/hệ) rồi trả một object JSON:
  tiết kiệm/lên cấp/roll, mua, bán, vào sân, ra sân, carry, ghép đồ,
  hàng trước. Có **validator kiểm tra plan với state thật trước khi chạy**
  (bắt lỗi đồ không ghép được, trùng đồ, thiếu vàng, sai vị trí…).
- **Chọn lõi (augment) tự động** — ở vòng 2-1, 3-2, 4-2, loop phát hiện
  màn chọn lõi, OCR 3 tên lõi, hỏi model chọn 1 trong 3 rồi bấm lá bài.
- **Thực thi bằng chuột/phím thật** — bán, mua, xuống sân, lên sân, hợp
  đồ, xếp hàng trước, nâng cấp/roll, theo đúng thứ tự cố định; mỗi bước
  đều kiểm tra lại trong model nội bộ trước khi hành động.
- **Giới hạn roll mỗi vòng** — mặc định tối đa **3 lần/vòng**; hết lượt
  mà model vẫn bảo roll thì tự đổi thành tiết kiệm (mua/bán/lên sân vẫn
  chạy bình thường). Chỉ roll thật mới tính.
- **Chế độ DryRun** — mặc định **bật**: chỉ ghi log, không động chuột.
  Log đúng hết rồi mới tắt để chạy thật.
- **Công tắc trên giao diện** — bật công tắc **"Tự động chơi"** trên cửa
  sổ chính là vòng lặp chạy, tắt là dừng (dừng xong vòng đang chạy dở sẽ
  không động chuột nữa).
- **Bảng map tên Set 19 đã kiểm chứng** — 93 tướng, 47 tộc/hệ, 147 đồ
  kèm 55 công thức ghép, 337 lõi kèm mô tả; tên Trung → Anh, đối chiếu
  với dữ liệu gốc Riot Data Dragon 16.24.1 và tft.ninja patch 19.1.

Chi tiết từng tính năng và trạng thái kiểm chứng: xem
[`docs/TINH-NANG.md`](docs/TINH-NANG.md).

## Cách hoạt động (kiến trúc)

```
Game TFT (client PC, 1920×1080)
   │  chụp màn hình + OCR (PaddleOCR PP-OCRv5)
   ▼
┌─────────────────────────────── JinChanChanTool (C# WinForms) ───────────────────────────────┐
│  CardService ── đọc 5 tên bài shop          GameStateReader ── đọc vàng/cấp/XP/máu/vòng      │
│  PlanExecutor ── nhớ bàn/hàng chờ/đồ chờ (model nội bộ), bấm chuột/phím thật                 │
│  RoundLoopService ── vòng lặp: poll shop mỗi 5 giây, shop ổn định 2 lần + cách ≥15 giây     │
│                     mới chạy 1 cycle; shop trống ở vòng lõi → chạy cycle chọn lõi           │
└───────────────┬───────────────────────────────────────────────┬───────────────────────────────┘
                │ state JSON (tiếng Anh)                        │ plan JSON
                ▼                                               ▼
┌────────────────────────────── state_builder.py (Python) ────────────────────────────────────┐
│  Dịch state Trung → Anh (bảng map) → dựng prompt đúng format model đã train → hỏi model     │
│  qua llama-server → validator kiểm tra plan với state thật → trả plan về cho executor       │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
                ▲
                │ HTTP POST /v1/chat/completions (127.0.0.1:8080)
┌───────────────┴──────────────────────────────────────────────────────────────────────────────┐
│  llama-server (llama.cpp) + model tft-qwen3-0.6b-q8_0.gguf (Qwen3-0.6B, 610 MB)              │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

Một cycle vòng đấu chạy như sau:

1. Đọc số bằng `GameStateReader` (thiếu vàng/cấp/máu/vòng thì bỏ qua
   vòng này, đợi vòng sau).
2. Gộp state: lấy model của `PlanExecutor` làm nền (bàn/hàng chờ/đồ chờ),
   ghi đè vàng/cấp/máu/vòng/`board_max` bằng số mới đọc, thay shop bằng
   5 lá vừa OCR, comp lấy từ đội hình đang chọn.
3. Chạy `python state_builder.py loop_state.json --en --ask` (cờ `--en`:
   state đã là tiếng Anh nên bỏ qua bước dịch). Trước khi gọi, kiểm tra
   llama-server có đang nghe ở `127.0.0.1:8080` không; model quá 180 giây
   không trả thì kill process.
4. Đọc plan + cảnh báo validator trong `loop_result.json`, ghi plan riêng
   ra `loop_plan.json`, rồi gọi `PlanExecutor` chạy plan. Trước khi chạy
   có kiểm tra cancellation: bấm dừng thì tuyệt đối không động chuột nữa.

Một cycle chọn lõi chạy như sau: shop trống → đọc số vòng, nếu là 2-1 /
3-2 / 4-2 và vòng đó chưa chọn → OCR 3 tên lõi (cần cả 3 tên đều nằm
trong bảng map mới tiếp tục) → hỏi model bằng
`state_builder.py --task augment` → bấm lá bài model đã chọn. Mỗi vòng
chỉ chọn 1 lần; sang ván mới (về 1-1) thì reset.

## Cấu trúc repo

```
tft-auto-vn/
├── README.md                      Tài liệu này
├── AGENTS.md                      Hướng dẫn cho agent phát triển/sửa tiếp repo này
├── LICENSE                        GPL-3.0
├── SourceCode/
│   └── JinChanChanTool/           Mã nguồn tool (WinForms, .NET 8)
│       ├── Services/
│       │   ├── PlanExecutor.cs         Executor: thực thi plan bằng chuột/phím
│       │   ├── GameStateReader.cs      Đọc số + tên lõi bằng OCR
│       │   ├── RoundLoopService.cs     Vòng lặp tự động + giới hạn roll + chọn lõi
│       │   └── CardService.cs          Đọc shop (đã thêm GetCurrentShopNames, OcrService)
│       ├── DataClass/
│       │   ├── AutomaticSettings.cs    Thêm ô số + ô tên lõi
│       │   └── StaticData/
│       │       └── TftExecutorCoordinateTemplates.cs   Tọa độ bàn/hàng chờ/đồ/lõi
│       ├── Services/AutomaticSetCoordinates/
│       │   └── AutomationService.cs    Thêm hàm lấy ô bàn/hàng chờ/đồ/lõi
│       ├── Forms/NecessaryForm/
│       │   ├── MainForm.cs             Nối executor/reader/loop + công tắc "Tự động chơi"
│       │   └── MainForm.Designer.cs    Thêm công tắc "Tự động chơi"
│       └── Resources/                  Dữ liệu gốc của tool (xem HUONG-DAN-BUILD.md)
├── TFT/                           Thư mục đặt cạnh file exe sau khi build
│   ├── state_builder.py           Dịch state → hỏi model → kiểm tra plan
│   ├── set19_champion_name_map.json    93 tướng Trung → Anh
│   ├── set19_trait_name_map.json       47 tộc/hệ Trung → Anh
│   ├── set19_item_name_map.json        147 đồ + 55 công thức ghép
│   ├── augment_name_map.json           337 lõi Trung → Anh + mô tả
├── tests/                         Bản mirror Python để test logic (không cần game)
│   ├── test_executor.py / test_gamestate.py / test_roundloop.py / test_augment.py
│   └── README_*.md, RESEARCH_LOOP.md   Tài liệu kỹ thuật từng mảnh
└── docs/
    ├── HUONG-DAN-BUILD.md         Hướng dẫn build đầy đủ trên PC
    ├── HUONG-DAN-SU-DUNG.md       Hướng dẫn sử dụng + hiệu chỉnh tọa độ
    └── TINH-NANG.md               Danh sách tính năng + trạng thái kiểm chứng
    └── PHAT-TRIEN-THEM.md         Thiếu sót & hướng phát triển thêm (roadmap)
```

## Yêu cầu hệ thống

- Windows 10/11 64-bit, game TFT chạy ở **1920×1080**.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (để build
  app WinForms, target `net8.0-windows10.0.17763.0`).
- Python 3.12+ (chạy `state_builder.py`), cài thêm gói `requests`.
- Git + Git LFS (để lấy file model).
- llama.cpp bản Windows (để chạy `llama-server`).
- Tài khoản TFT **phụ** để test. Không dùng tài khoản chính.

## Cài đặt nhanh

Hướng dẫn đầy đủ từng bước: xem
[`docs/HUONG-DAN-BUILD.md`](docs/HUONG-DAN-BUILD.md). Tóm tắt:

```powershell
# 1. Clone repo này
git clone https://github.com/nguyenkhacvan/tft-auto-vn.git
cd tft-auto-vn

# 2. Build tool (lần đầu tải thư viện NuGet, cần mạng, chờ vài phút)
cd SourceCode\JinChanChanTool
dotnet build -c Release
# File chạy: bin\Release\net8.0-windows10.0.17763.0\JinChanChanTool.exe

# 3. Đặt thư mục TFT cạnh file exe (5 file: state_builder.py + 4 bảng map)

# 4. Lấy model (639 MB, kiểm tra SHA-256 sau khi tải)
git lfs install
git clone https://github.com/itslong1501/LLM_TFT.git
cd LLM_TFT
git lfs pull
# File: gguf\tft-qwen3-0.6b-q8_0.gguf

# 5. Chạy llama-server (giữ cửa sổ này mở)
llama-server -m <đường dẫn tới tft-qwen3-0.6b-q8_0.gguf> -c 2048 --jinja --port 8080 --host 127.0.0.1
# Kiểm tra: http://127.0.0.1:8080/health phải trả {"status":"ok"}
```

SHA-256 của file model (do tác giả LLM_TFT công bố, đã đối chiếu khớp):

```
3fdf0cc117b2644cb19e5b31a457c4eb8ce48571a06be2328fdb4266fa33dca1
```

## Sử dụng

Hướng dẫn chi tiết + hiệu chỉnh: xem
[`docs/HUONG-DAN-SU-DUNG.md`](docs/HUONG-DAN-SU-DUNG.md). Quy trình đúng:

1. Mở game TFT bằng **tài khoản phụ**, vào một trận, để game ở 1920×1080.
2. Chạy `JinChanChanTool.exe` (nếu tool không bấm được trong game thì
   chuột phải file exe → **Run as administrator**).
3. Bật công tắc **"Tự động chơi"** (hàng thứ hai, bên phải ô chọn mùa).
   Bật xong bạn sẽ thấy cả công tắc high light bật theo — là bình thường,
   vòng lặp cần OCR shop để chạy.
4. **DryRun đang bật mặc định**: tool chỉ ghi log, không bấm chuột thật.
   Chơi 1–2 vòng, xem log đọc đúng chưa rồi mới tắt DryRun.
5. **Hiệu chỉnh tọa độ trước khi chạy thật.** Tọa độ bàn cờ, hàng chờ,
   thanh đồ, ô số, ô tên lõi đều là ước lượng ở 1920×1080, chưa đo trên
   máy thật. Xem ảnh debug trong thư mục `GameStateDebug` cạnh file exe
   và dùng `GetAllRectangles()` để đối chiếu rồi sửa số.

## Xử lý sự cố

| Hiện tượng | Cách xử lý |
|---|---|
| `dotnet` không nhận lệnh | Chưa cài SDK, hoặc chưa mở lại terminal sau khi cài |
| Build lỗi thiếu package | Kiểm tra mạng, chạy lại `dotnet restore` |
| `python` không nhận lệnh | Cài lại Python, nhớ tick "Add python.exe to PATH" |
| Loop báo llama-server không chạy | Server chưa mở, hoặc sai port 8080 |
| Loop báo không tìm thấy `state_builder.py` | Thư mục `TFT` chưa đặt đúng cạnh file exe |
| OCR đọc sai tên tướng/lõi | Xem ảnh debug, chỉnh lại ô chữ nhật |
| Tool không bấm được trong game | Run as administrator |

Chi tiết đầy đủ trong `docs/HUONG-DAN-BUILD.md` và
`docs/HUONG-DAN-SU-DUNG.md`.

## Giới hạn đã biết

Đọc kỹ trước khi kỳ vọng bot chơi hay. Đây là đánh giá trung thực sau khi
test ngày 11/12/2026 (xem `docs/TINH-NANG.md`). Hướng khắc phục từng
mục, xếp theo ưu tiên: xem [`docs/PHAT-TRIEN-THEM.md`](docs/PHAT-TRIEN-THEM.md).

- **Model nhỏ (Qwen3-0.6B).** Điểm tác giả công bố (greedy decoding):
  round plan 0,888; mua F1 0,97; bán 1,00; vào sân 0,95; ra sân 0,94;
  hàng trước 0,98 — nhưng **carry đúng 74%, ghép đồ F1 0,68,
  economy đúng pro 70%, kiến thức 0,60**. Test độc lập của repo này:
  round plan khớp đáp án mẫu 6/8 trường; economy model chọn save trong
  khi đáp án mẫu là roll; hỏi kiến thức trả lời hỏng (lặp từ, không trả
  lời câu hỏi). **Không dùng model để hỏi kiến thức.**
- **Chưa đọc được bàn/hàng chờ/đồ thật.** Tướng trên bàn và hàng chờ chỉ
  hiện chân dung, không có tên chữ nên OCR không đọc được; đồ là icon
  nên OCR cũng không đọc được. Executor chỉ biết những gì chính nó đã
  mua/đặt (ghi nhớ nội bộ). Tướng bạn tự tay mua trước khi bật vòng lặp
  sẽ không có trong state. Muốn đọc thật phải làm template matching theo
  ảnh chân dung/icon (chưa làm).
- **Chưa đi carousel, chưa nhặt orb đồ** sau vòng quái.
- **Chưa hỗ trợ task economy** của model (roll/save theo kinh tế) —
  `state_builder.py` chỉ làm task plan và augment.
- **Tọa độ toàn bộ là ước lượng** 1920×1080, chưa đo trên máy thật:
  bàn cờ, hàng chờ, thanh đồ, 4/5 ô số, 3 ô tên lõi, 3 ô bấm lá bài.
  Chỉ có ô vàng là tính từ template `GoldAmount` có sẵn của tool.
- **Chưa chạy một ván thật nào** (kể cả DryRun trong game thật). Mọi
  test đến giờ là test mirror bằng Python, test hỏi model thật với state
  mẫu, và biên dịch C# đối chiếu stub. Chưa build cả project WinForms
  trên PC, chưa đo độ chính xác OCR trên màn hình game thật.
- **Chỉ đúng Set 19 patch 19.1.** Model nhỏ có thể tự mâu thuẫn giữa
  các vòng (đổi carry, bán tướng vừa mua) — code phía mình phải khóa
  carry và giữ người cầm đồ ổn định.
- Repo gốc LLM_TFT (`34306/LLM_TFT`) đã **404 từ ngày 11/12/2026** (đã
  kiểm tra 3 lần trong ngày). File model trong repo này lấy lại từ fork
  `itslong1501/LLM_TFT` qua Git LFS, SHA-256 khớp đúng mã tác giả công
  bố. Hai file còn lại của repo gốc (`hf/model.safetensors`,
  `lora/adapters.safetensors`) chưa tải/xác minh — chỉ cần khi train lại.

## Ghi công

- **JinChanChanTool** — tác giả **XJYdemons**,
  https://github.com/XJYdemons/JinChanChanTool, bản v7.8.0, giấy phép
  **GPL-3.0**. Repo này là bản phái sinh: giữ nguyên mã nguồn gốc, thêm
  `PlanExecutor`, `GameStateReader`, `RoundLoopService`, tọa độ executor,
  công tắc "Tự động chơi", bảng map tên và thư mục `TFT`.
- **LLM_TFT** — tác giả **34306**,
  https://github.com/34306/LLM_TFT (đã 404 từ 11/12/2026), giấy phép
  **Apache-2.0**. Model LoRA rank 8 trên Qwen3-0.6B, tiếng Việt, chuyên
  quyết định TFT Set 19 patch 19.1. File model lấy lại từ fork
  **itslong1501/LLM_TFT** qua Git LFS, SHA-256 khớp mã tác giả.
- Dữ liệu đối chiếu: Riot Data Dragon 16.24.1, tft.ninja (patch 19.1),
  topmeta.gg (bảng lõi).
- Công cụ: llama.cpp (`llama-server`), PaddleOCR PP-OCRv5
  (Sdcb.PaddleOCR 3.0.1).

## Giấy phép

**GPL-3.0** (theo giấy phép của JinChanChanTool — bản phái sinh phải giữ
cùng giấy phép). Xem file `LICENSE`.

Model LLM_TFT giữ giấy phép gốc **Apache-2.0** của tác giả 34306.
