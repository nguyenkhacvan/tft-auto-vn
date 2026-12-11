# Hướng dẫn build — TFT Auto VN

> ⚠️ **Chỉ test trên tài khoản phụ, không bao giờ dùng tài khoản chính.**
> Bot tự chơi vi phạm điều khoản dịch vụ của Riot, có nguy cơ **ban vĩnh
> viễn** tài khoản.

Tài liệu này hướng dẫn build toàn bộ project trên PC Windows, từ lúc chưa
có gì đến lúc chạy được vòng lặp tự động. Nếu chỉ muốn chạy thử nhanh thì
xem mục "Cài đặt nhanh" trong `README.md`.

## 0. Cần có gì

| Thứ | Để làm gì | Lấy ở đâu |
|---|---|---|
| Windows 10/11 64-bit | Chạy game + tool | Máy của bạn |
| .NET 8 SDK | Build app WinForms | https://dotnet.microsoft.com/download/dotnet/8.0 |
| Python 3.12+ | Chạy `state_builder.py` | https://www.python.org/downloads/ |
| Git + Git LFS | Clone repo + lấy file model | https://git-scm.com/ |
| llama.cpp bản Windows | Chạy `llama-server` | https://github.com/ggml-org/llama.cpp/releases |
| Tài khoản TFT phụ | Test, không dùng tài khoản chính | — |

Game chạy ở **1920×1080** (toàn bộ tọa độ mặc định trong repo đều tính
theo độ phân giải này).

## 1. Cài .NET 8 SDK

1. Mở https://dotnet.microsoft.com/download/dotnet/8.0
2. Tải **.NET 8.0 SDK** bản Windows x64, chạy file .exe, bấm Next cho xong.
3. Mở cửa sổ PowerShell/Terminal **mới**, gõ:
   ```powershell
   dotnet --version
   ```
   Phải hiện `8.0.xxx`. Nếu báo không tìm thấy lệnh thì đóng mở lại
   terminal.

## 2. Clone repo này

```powershell
git clone https://github.com/nguyenkhacvan/tft-auto-vn.git
cd tft-auto-vn
```

Cấu trúc sau khi clone:

```
tft-auto-vn/
├── SourceCode/JinChanChanTool/    Mã nguồn tool (WinForms, .NET 8)
├── TFT/                           state_builder.py + 4 bảng map + test mirror
└── docs/                          Tài liệu (build, sử dụng, tính năng)
```

## 3. Copy tài nguyên từ repo gốc JinChanChanTool

Repo này **chỉ chứa mã nguồn, không chứa file nhị phân**. Sau khi clone,
copy thêm từ repo gốc
https://github.com/XJYdemons/JinChanChanTool (bản v7.8.0):

1. Thư mục `Resources` của tool gốc (dữ liệu tướng/đồ/đội hình, ảnh):
   `SourceCode/JinChanChanTool/Resources/` — trong đó quan trọng nhất là
   `Resources/HeroDatas/S19_云顶/HeroData.json`,
   `Resources/HeroDatas/S19_云顶/Equipment.json` và
   `Resources/HeroDatas/S19_云顶/LineUpCodeDictionary.json`
   (bảng map tên trong repo này dựng từ chính các file đó).
2. Các file nhị phân/ảnh khác của tool gốc (nếu có thư mục `Models` hoặc
   tài nguyên đi kèm bản release) — copy vào đúng vị trí tương ứng trong
   `SourceCode/JinChanChanTool/`.

Nếu thiếu `Resources`, tool vẫn build được nhưng sẽ không có dữ liệu tướng
và đội hình để chạy.

## 4. Build tool

```powershell
cd SourceCode\JinChanChanTool
dotnet build -c Release
```

- Lần build đầu sẽ tải các thư viện NuGet (Sdcb.PaddleOCR 3.0.1,
  Sdcb.PaddleInference 3.0.1…), cần mạng, chờ vài phút.
- Thành công sẽ hiện `Build succeeded. 0 Error(s)`.
- File chạy ở:
  `SourceCode\JinChanChanTool\bin\Release\net8.0-windows10.0.17763.0\JinChanChanTool.exe`
  (target framework `net8.0-windows10.0.17763.0`).

Lưu ý: các file C# mới trong repo này từng được biên dịch đối chiếu stub
bằng .NET SDK 8.0 trên Linux với kết quả **0 lỗi** (42 warning CA1416 chỉ
là cảnh báo "API System.Drawing chỉ hỗ trợ Windows" khi build trên Linux,
project thật target `net8.0-windows` nên không áp dụng). Build trên PC
Windows là bước xác nhận cuối cùng cho cả project WinForms.

## 5. Đặt thư mục TFT cạnh file exe

Copy toàn bộ thư mục `TFT/` trong repo vào cạnh file exe:

```
JinChanChanTool.exe
TFT/
  state_builder.py
  set19_champion_name_map.json    93 tướng Trung → Anh
  set19_trait_name_map.json       47 tộc/hệ Trung → Anh
  set19_item_name_map.json        147 đồ + 55 công thức ghép
  augment_name_map.json           337 lõi Trung → Anh + mô tả
```

Vòng lặp sẽ tự sinh thêm trong thư mục này mỗi vòng:
`loop_state.json`, `loop_result.json`, `loop_plan.json`,
`loop_augments.json`, `loop_augment_result.json`, và
`executor_positions.json` (sau lần chạy thật đầu tiên).

## 6. Cài Python

1. Tải Python 3.12 tại https://www.python.org/downloads/
2. Lúc cài **tick chọn "Add python.exe to PATH"**.
3. Mở terminal mới, chạy:
   ```powershell
   pip install requests
   ```
4. Kiểm tra:
   ```powershell
   python --version
   ```
   Phải hiện 3.12.x. `state_builder.py` dùng gói `requests` để gọi
   llama-server.

## 7. Lấy file model (.gguf)

Repo gốc LLM_TFT (`34306/LLM_TFT`) đã **404 từ ngày 11/12/2026**. File
model lấy lại từ fork `itslong1501/LLM_TFT` qua Git LFS, SHA-256 đã đối
chiếu khớp mã tác giả công bố.

```powershell
git lfs install
git clone https://github.com/itslong1501/LLM_TFT.git
cd LLM_TFT
git lfs pull
```

File cần: `gguf\tft-qwen3-0.6b-q8_0.gguf` — **639.447.008 byte
(610 MB)**, model Qwen3-0.6B fine-tune (LoRA rank 8) cho TFT Set 19,
định dạng Q8_0, dùng cho llama.cpp.

Kiểm tra SHA-256 (mở PowerShell):

```powershell
certutil -hashfile gguf\tft-qwen3-0.6b-q8_0.gguf SHA256
```

Phải ra đúng:

```
3fdf0cc117b2644cb19e5b31a457c4eb8ce48571a06be2328fdb4266fa33dca1
```

Nếu khác mã này thì **không dùng** — đó không phải file model tác giả
đã công bố.

## 8. Chạy llama-server

1. Tải llama.cpp bản Windows tại
   https://github.com/ggml-org/llama.cpp/releases — chọn file zip
   **win-cpu-x64** của một bản mới (ví dụ b12977 trở lên), giải nén.
   (Bản test trong repo dùng llama-server build 12977.)
2. Chạy server (giữ cửa sổ này mở suốt lúc chơi):
   ```powershell
   llama-server -m <đường dẫn tới tft-qwen3-0.6b-q8_0.gguf> -c 2048 --jinja --port 8080 --host 127.0.0.1
   ```
   Lưu ý: lệnh trong README gốc của LLM_TFT có thêm `-ngl 99`, nhưng cờ
   đó chỉ dùng khi có GPU — trên CPU thì **bỏ** `-ngl 99`.
3. Kiểm tra: mở trình duyệt vào http://127.0.0.1:8080/health — phải
   thấy `{"status":"ok"}`.

Tham số model khi gọi: temperature 0.2, max_tokens 260, qua
`POST /v1/chat/completions` (đã cài sẵn trong `state_builder.py`).

## 9. Chạy thử lần đầu — DryRun trước

Xem chi tiết trong [`HUONG-DAN-SU-DUNG.md`](HUONG-DAN-SU-DUNG.md).
Tóm tắt:

1. Mở game TFT bằng **tài khoản phụ**, vào một trận, để game ở 1920×1080.
2. Chạy `JinChanChanTool.exe`. Nếu tool không bấm được trong game thì
   chuột phải file exe → **Run as administrator** rồi thử lại.
3. Bật công tắc **"Tự động chơi"** (hàng thứ hai, bên phải ô chọn mùa).
4. **DryRun đang bật mặc định**: tool chỉ ghi log, không bấm chuột thật.
   Chơi 1–2 vòng, xem log đọc đúng chưa rồi mới tắt DryRun.
5. Hiệu chỉnh tọa độ bằng ảnh debug trong thư mục `GameStateDebug`
   cạnh file exe trước khi chạy thật.

## 10. Lỗi thường gặp

| Hiện tượng | Cách xử lý |
|---|---|
| `dotnet` không nhận lệnh | Chưa cài SDK, hoặc chưa mở lại terminal sau khi cài |
| Build lỗi thiếu package | Kiểm tra mạng, chạy lại `dotnet restore` |
| Build lỗi thiếu `Resources` | Chưa copy thư mục Resources từ repo gốc (mục 3) |
| `python` không nhận lệnh | Cài lại Python, nhớ tick "Add python.exe to PATH" |
| `ModuleNotFoundError: requests` | Chạy `pip install requests` |
| `git lfs pull` không tải được file .gguf | Chưa chạy `git lfs install`, hoặc mạng chặn LFS — thử lại, kiểm tra dung lượng file phải là 639.447.008 byte |
| SHA-256 file .gguf không khớp | Không dùng file đó; tải lại từ fork itslong1501/LLM_TFT |
| Loop báo llama-server không chạy | Server chưa mở, hoặc sai port 8080 — kiểm tra `http://127.0.0.1:8080/health` |
| Loop báo không tìm thấy `state_builder.py` | Thư mục `TFT` chưa đặt đúng cạnh file exe |
| OCR đọc sai tên tướng/lõi | Xem ảnh debug, chỉnh lại ô chữ nhật (xem HUONG-DAN-SU-DUNG.md) |
| Tool không bấm được trong game | Run as administrator |

## 11. Nhắc lại

- Chỉ test tài khoản phụ, không dùng tài khoản chính.
- Tọa độ bàn cờ, hàng chờ, thanh đồ, ô số, ô tên lõi đều là ước lượng
  1920×1080, phải hiệu chỉnh trên máy thật trước khi chạy live.
- Chọn lõi chỉ chạy ở vòng 2-1, 3-2, 4-2; mỗi vòng chọn 1 lần.
- Roll tối đa 3 lần/vòng (mặc định, sửa trong `RoundLoopService.Options`).
