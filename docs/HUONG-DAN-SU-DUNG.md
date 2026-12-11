# Hướng dẫn sử dụng + hiệu chỉnh — TFT Auto VN

> ⚠️ **Chỉ test trên tài khoản phụ, không bao giờ dùng tài khoản chính.**
> Bot tự chơi vi phạm điều khoản dịch vụ của Riot, có nguy cơ **ban vĩnh
> viễn** tài khoản.

## 1. Bật vòng lặp tự động

1. Mở game TFT bằng **tài khoản phụ**, vào một trận, để game ở 1920×1080.
2. Chạy `JinChanChanTool.exe` (nếu tool không bấm được trong game thì
   chuột phải file exe → **Run as administrator**).
3. Đảm bảo llama-server đang chạy (xem `HUONG-DAN-BUILD.md` mục 8).
4. Bật công tắc **"Tự động chơi"** trên cửa sổ chính: hàng thứ hai trong
   khu vực người dùng, bên phải ô chọn mùa.
   - Bật lên là vòng lặp chạy, tắt đi là dừng. Dừng xong, vòng đang chạy
     dở sẽ không động chuột nữa (có kiểm tra cancellation trước khi chạy
     plan).
   - Bật công tắc "Tự động chơi" xong bạn sẽ thấy cả công tắc high light
     bật theo — là bình thường: vòng lặp cần OCR shop để chạy nên nó tự
     mở high light OCR nếu cả high light lẫn auto-buy đều chưa chạy.
     Nếu auto-buy đang chạy thì vòng lặp để yên, không đụng vào.
5. Muốn dừng hẳn: tắt công tắc "Tự động chơi" (hoặc đóng tool).

## 2. DryRun trước — bắt buộc

**DryRun đang bật mặc định** (`PlanExecutor.Options.DryRun = true`).
Ở chế độ này vòng lặp chạy đủ các bước (đọc shop, đọc số, hỏi model,
kiểm tra plan, mô phỏng thực thi) nhưng **không bấm chuột thật** và
không mất vàng thật.

Quy trình lần đầu:

1. Bật công tắc "Tự động chơi", chơi 1–2 vòng, xem log của tool.
2. Kiểm tra log đọc đúng chưa:
   - Tên 5 lá bài shop có đúng tên tướng trong game không?
   - Vàng, cấp, kinh nghiệm, máu, vòng đấu có đúng số trên màn hình không?
   - Plan model trả có hợp lý không (mua/bán/vào sân/ra sân)?
   - Có bước nào bị bỏ qua kèm lý do không?
3. Log đúng hết rồi mới tắt DryRun: mở `MainForm.cs`, tìm chỗ khởi tạo
   `PlanExecutor`, đổi `DryRun = true` thành `false`, build lại
   (`dotnet build -c Release`) rồi mới cho bấm thật — vẫn tài khoản phụ.

Lưu ý: roll trong DryRun chỉ là mô phỏng nên **không tính** vào giới hạn
roll của vòng đó. Test DryRun thoải mái rồi tắt DryRun trong cùng một vòng
vẫn còn đủ lượt roll.

## 3. Xem log

Log của vòng lặp và executor ghi ra cửa sổ output của tool (qua
`LogTool` / `OutputForm`). Các dòng log quan trọng:

- `model 说刷新，但本回合已 roll 3/3 次，改成省钱（买牌/上场照常）。` —
  đã hết lượt roll của vòng, vòng lặp tự đổi action roll thành save.
- `跳过本轮：数字没读全（金币/等级/血量/回合缺了），等下一轮。` —
  thiếu số nên bỏ qua vòng này (cùng một lý do chỉ log một lần, không
  spam mỗi 5 giây).
- `plan 检查：...` — cảnh báo của validator (ví dụ đồ không ghép được,
  trùng đồ, thiếu vàng). Plan có cảnh báo thì executor bỏ đúng条目 đó,
  không chạy bừa.
- `正在选海克斯（3-2）但只认出 2/3 个名字，...` — OCR tên lõi chưa đủ,
  vòng lặp đợi poll sau; xem ảnh debug để chỉnh ô tên lõi.
- Các file vòng lặp tự sinh trong thư mục `TFT/` cạnh file exe:
  `loop_state.json` (state đã gộp), `loop_result.json` (kết quả model
  trả), `loop_plan.json` (plan riêng), `loop_augments.json` (3 tên lõi
  đã OCR), `loop_augment_result.json` (kết quả chọn lõi). Mở các file
  này ra là thấy chính xác vòng lặp đã nhìn thấy gì và model đã trả gì.

## 4. Hiệu chỉnh ô số (vàng/cấp/XP/máu/vòng) — bắt buộc, trừ ô vàng

`GameStateReader` đọc 5 con số bằng cách chụp 5 ô chữ nhật rồi OCR.
Mặc định bật `DumpDebugImages = true`: mỗi lần đọc, ảnh chụp của từng
ô (đã phóng to 3×) được lưu vào `GameStateDebug/<tên>_<giờ>.png` cạnh
file exe.

| Trường | Ô mặc định (1920×1080, tọa độ tuyệt đối) | Nguồn |
|---|---|---|
| Vàng | (1020, 880, 65, 30) | Tính từ template `GoldAmount` có sẵn của tool |
| Cấp | (198, 1010, 45, 30) | Ước tính, **chưa đo trên máy thật** |
| Kinh nghiệm | (285, 1012, 55, 26) | Ước tính, **chưa đo** |
| Máu | (95, 1015, 55, 28) | Ước tính, **chưa đo** |
| Vòng đấu | (920, 5, 80, 28) | Ước tính, **chưa đo** |

Quy trình hiệu chỉnh:

1. Mở game ở 1920×1080, vào một ván, bật vòng lặp (DryRun) để reader
   đọc thử một lần.
2. Mở thư mục `GameStateDebug`, xem từng ảnh: đúng số cần đọc thì thôi,
   chụp lệch/chụp thiếu thì sửa ô tương ứng (`GameState*Rectangle`
   trong `AutomaticSettings.cs`) rồi đọc lại.
3. Khi 5 ảnh đều đúng số thì có thể tắt `DumpDebugImages` cho đỡ rác ổ
   đĩa (đổi `Options` lúc khởi tạo `GameStateReader` trong `MainForm`).

Chưa có giao diện Settings để chọn 5 ô này bằng chuột (chỗ làm UI là
`SettingForm.cs` quanh dòng 2292, nơi hiệu chỉnh 5 ô tên bài shop).
Tạm thời sửa trực tiếp giá trị ô trong code rồi build lại. Đổi độ phân
giải màn hình thì cả 5 ô đều phải hiệu chỉnh lại.

Quy tắc đọc số: vàng 0–999, cấp 1–11, XP 0–200, máu 0–100, vòng 1–9.
Đọc không ra thì trả `null` cho ô đó và ghi log — vòng lặp thiếu số
quan trọng sẽ bỏ qua vòng đó, không đoán số.

## 5. Hiệu chỉnh ô tên lõi (chọn lõi)

Màn chọn lõi hiện ở vòng 2-1, 3-2, 4-2. `GameStateReader` chụp 3 ô tên
trên 3 lá bài rồi OCR, đối chiếu với `augment_name_map.json` (337 lõi).
Cần **cả 3 tên đều nằm trong map** mới hỏi model; thiếu tên nào thì đợi
poll sau (màn chọn lõi kéo dài ~30 giây, poll mỗi 5 giây nên có nhiều
cơ hội).

Ô tên lõi mặc định (1920×1080, **ước lượng, chưa đo trên máy thật**):

| Lá bài | Ô tên mặc định |
|---|---|
| Lõi 1 | (490, 410, 240, 32) |
| Lõi 2 | (840, 410, 240, 32) |
| Lõi 3 | (1190, 410, 240, 32) |

Hiệu chỉnh giống mục 4: bật vòng lặp, vào màn chọn lõi, xem ảnh
`GameStateDebug/海克斯*.png` rồi chỉnh lại ô cho khớp chữ thật. Tên lõi
dài (ví dụ "棱彩巡演：K/DA") dễ đọc sai dấu câu — code đã chuẩn hoá các
trường hợp thường gặp (`:` → `：`, `!` → `！`, `Ⅱ` → `II`); tên nào vẫn
không khớp map sẽ hiện trong log để biết ô nào lệch.

Ô bấm lá bài mặc định (trong `TftExecutorCoordinateTemplates.cs`,
cũng là **ước lượng, chưa đo**): 3 lá bài có tâm X 610/960/1310, Y 540,
kích thước 300×420. Dùng `GetAllRectangles()` hoặc chạy DryRun rồi xem
log tọa độ trước khi cho bấm thật. Chọn lõi không hoàn tác được nên
DryRun chỉ ghi log, không bấm thật.

## 6. Hiệu chỉnh bàn cờ, hàng chờ, thanh đồ

Tọa độ thực thi trong `TftExecutorCoordinateTemplates.cs` đều là **giá
trị mặc định ước tính theo layout chuẩn 1920×1080**, chưa đo trên máy
thật:

- **Hàng chờ 9 ô:** y −195 (so với đáy màn hình), cách nhau 80, ô 70×70.
- **Bàn cờ 28 ô:** hàng 1 (trước, gần người chơi nhất) y −400, các hàng
  cách nhau ~95; cột cách nhau 130; hàng 2, 4 lệch phải nửa ô (+65).
  Bàn cờ có phối cảnh nên hàng trên nhìn chật hơn hàng dưới — số trên
  chỉ là điểm bắt đầu.
- **Thanh đồ 10 ô:** y −210, bắt đầu x −930, cách nhau 40, ô 36×36.
- **Bán tướng:** kéo tới giữa khu vực shop (ô bài 3).

Trước khi chạy thật, dùng `PlanExecutor.GetAllRectangles()` để vẽ tất
cả ô lên màn hình mà đối chiếu. Sai ô nào thì sửa số đó trong
`TftExecutorCoordinateTemplates.cs` — mỗi ô là một con số riêng, sửa
xong build lại là xong.

Lưu ý về vị trí tướng trên bàn: state JSON không có vị trí bàn cờ (chỉ
có danh sách tướng). Executor tự giữ bảng vị trí, tìm theo thứ tự:
`executor_positions.json` (file tự lưu sau mỗi lần chạy thật) → vị trí
đội hình đã xếp sẵn trong tool (`LineUpUnit.Position`) → không tìm
thấy thì bỏ qua bước đó và ghi log. Nghĩa là **ván đầu tiên nên để
executor tự xếp từ đầu** (nó xếp con nào thì nhớ vị trí con đó); tướng
bạn tự tay xếp thì nó không biết ở đâu, trừ khi bạn đã xếp sẵn trong
đội hình của tool. Đây là giới hạn đã biết, không phải bug.

Mặc định `LineupRow1IsFront = false` (hàng 1 trong tool là hàng trên
cùng, nhưng trong game hàng trên cùng là hàng sau, nên đổi theo công
thức `gameRow = 5 − editorRow`). Nếu thực tế ngược lại, đổi option này
thành `true`.

## 7. Giới hạn roll mỗi vòng (mặc định 3 lần)

Mỗi vòng đấu (khóa `stage-round`, ví dụ `4-3`) chỉ được roll tối đa
`Options.MaxRollsPerRound` lần, mặc định **3 lần**. Sang vòng mới, bộ
đếm tự về 0.

- Đếm **sau khi chạy plan xong**, dựa vào `ExecuteResult.Rolled` của
  executor — chỉ khi executor thật sự bấm nút refresh mới tính. Vàng
  không đủ nên executor bỏ qua roll thì không tính.
- **DryRun không tính** (xem mục 2).
- Khi đã hết lượt mà model vẫn bảo roll: vòng lặp **đổi action thành
  `save` trước khi chạy plan** — mua/bán/lên sân/hợp đồ/xếp hàng trước
  vẫn chạy bình thường, chỉ không bấm refresh.
- Muốn đổi số lần: sửa `MaxRollsPerRound` trong `RoundLoopService.Options`
  (truyền vào constructor ở `MainForm`, mặc định 3). Đặt **0 = không
  giới hạn** — bộ đếm vẫn chạy để ghi log nhưng không bao giờ chặn.

## 8. Chọn lõi hoạt động như thế nào

- Chỉ chạy ở vòng **2-1, 3-2, 4-2**. Carousel (2-4, 3-4…) cũng làm
  shop trống nhưng không phải vòng lõi nên vòng lặp bỏ qua.
- Mỗi vòng chỉ chọn **1 lần**; đã chọn rồi thì ghi lại, vòng sau không
  hỏi lại. Sang ván mới (về 1-1) thì reset.
- Model chỉ chọn theo tên + mô tả lõi, **không có hạng MetaTFT
  (S/A/B/C/D)** vì chưa scrape hạng này (README của model nói tag hạng
  không bắt buộc). Muốn thêm thì lấy từ bảng hạng của topmeta.gg rồi
  nhét vào prompt dạng `[MetaTFT: chung S]`.
- Task economy của model (roll/save theo kinh tế) chưa được làm trong
  `state_builder.py` — chỉ có task plan và augment.

## 9. Lỗi thường gặp

| Hiện tượng | Cách xử lý |
|---|---|
| Bật công tắc nhưng vòng lặp không chạy | Kiểm tra llama-server có đang chạy không (`http://127.0.0.1:8080/health`); kiểm tra thư mục `TFT` có đủ 5 file không |
| Log báo thiếu số (vàng/cấp/máu/vòng) | Hiệu chỉnh 5 ô số theo mục 4 |
| Log báo chỉ nhận ra 2/3 tên lõi | Hiệu chỉnh 3 ô tên lõi theo mục 5 |
| Plan bị bỏ qua nhiều bước | Mở `loop_state.json` và `loop_plan.json` đối chiếu: tướng/vị trí/vàng trong state có khớp game không; xem mục 6 |
| Tool không bấm được trong game | Run as administrator |
| Vòng đầu executor không biết tướng bạn mua tay | Giới hạn đã biết — để executor tự xếp từ đầu, hoặc xếp sẵn đội hình trong tool (mục 6) |
