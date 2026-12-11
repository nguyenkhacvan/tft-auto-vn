# RoundLoopService — vòng lặp tự động: đọc state → hỏi model → chạy plan

Bước 5b, nối tất cả các mảnh đã làm thành một vòng tự chạy: shop OCR
(CardService) + số trong game (GameStateReader) + bàn/hàng chờ/đồ
(PlanExecutor) → `state_builder.py --en` hỏi model → validator kiểm tra →
PlanExecutor chạy plan.

## Một vòng chạy như thế nào

Dịch vụ chạy ngầm, mỗi 5 giây đọc shop một lần (poll). Chỉ khi nào **shop
liên tiếp 2 lần giống hệt nhau** mới coi là sang vòng mới (chống OCR抖动
và đọc撕裂), và shop đó chưa từng chạy rồi, và lần chạy trước đã cách ít
nhất 15 giây — lúc đó mới chạy một cycle:

1. **Đọc số** bằng GameStateReader (vàng/cấp/XP/máu/vòng). Thiếu vàng, cấp,
   máu hay vòng thì bỏ qua vòng này, đợi vòng sau (không đoán số).
2. **Gộp state:** lấy model của PlanExecutor làm底 (bàn/hàng chờ/đồ chờ),
   ghi đè vàng/cấp/máu/vòng/board_max bằng số mới đọc (board_max = cấp),
   thay shop bằng 5 lá vừa OCR (tên Trung翻 sang Anh, ô trống hoặc tên
  翻 không ra thì bỏ), comp lấy từ阵容 đang chọn. Ghi ra
   `TFT/loop_state.json`.
3. **Hỏi model:** chạy `python state_builder.py loop_state.json --en --ask
   --json --out loop_result.json`. Cờ `--en` mới thêm: state đã là tiếng
   Anh nên bỏ qua bước dịch, đi thẳng vào hỏi model + kiểm tra plan.
   Trước khi gọi, kiểm tra llama-server có đang nghe ở 127.0.0.1:8080 không
   (TCP connect 2 giây); model quá 180 giây không trả thì kill process.
4. **Chạy plan:** đọc plan + cảnh báo validator trong `loop_result.json`,
   ghi plan riêng ra `loop_plan.json`, rồi gọi
   `PlanExecutor.ExecuteFilesAsync(loop_plan.json, loop_state.json)`.
   Trước khi chạy có kiểm tra cancellation: **bạn bấm dừng thì tuyệt đối
   không động chuột nữa**.

## An toàn

- **DryRun mặc định bật** ở PlanExecutor: vòng đầu tiên chỉ ghi log, không
  click. Log đúng hết rồi mới tắt DryRun trong MainForm.
- Shop phải ổn định 2 lần + cách nhau 15 giây mới chạy — roll xong shop đổi
  cũng không chạy连着.
- Lỗi ở bước nào thì dừng ở bước đó, ghi log, vòng sau thử lại. Cùng một lý
  do bỏ qua chỉ log một lần, không spam mỗi 5 giây.
- `Start()` chỉ mở high light OCR khi cả high light lẫn auto-buy đều chưa
  chạy; nếu auto-buy đang chạy thì để yên. `Stop()` chỉ tắt high light khi
  chính vòng lặp đã mở nó.

## Giới hạn roll mỗi vòng (mặc định 3 lần)

Model bảo roll liên tục thì vòng lặp không nghe theo vô hạn nữa. Mỗi vòng
đấu (khóa `stage-round`, ví dụ `4-3`) chỉ được roll tối đa
`Options.MaxRollsPerRound` lần, mặc định **3 lần**. Sang vòng mới, bộ đếm
tự về 0.

- Đếm **sau khi chạy plan xong**, dựa vào `ExecuteResult.Rolled` của
  PlanExecutor — chỉ khi executor thật sự bấm nút refresh mới tính. Vàng
  không đủ nên executor bỏ qua roll thì không tính.
- **DryRun không tính:** trong DryRun, roll chỉ là mô phỏng (không động
  chuột, không mất vàng thật) nên không ăn vào giới hạn của vòng đó. Test
  DryRun thoải mái rồi tắt DryRun trong cùng một vòng vẫn còn đủ lượt.
- Khi đã hết lượt mà model vẫn bảo roll: vòng lặp **đổi action thành
  `save` trước khi chạy plan** — mua/bán/lên sân/hợp đồ/xếp hàng trước vẫn
  chạy bình thường, chỉ không bấm refresh. Log sẽ ghi rõ, ví dụ:
  `model 说刷新，但本回合已 roll 3/3 次，改成省钱（买牌/上场照常）。`
- Muốn đổi số lần: sửa `MaxRollsPerRound` trong `RoundLoopService.Options`
  (truyền vào constructor ở MainForm, mặc định 3). Đặt **0 = không giới
  hạn** — bộ đếm vẫn chạy để ghi log nhưng không bao giờ chặn.

## File thay đổi

Trong clone JinChanChanTool:

- `Services/RoundLoopService.cs` (mới) — vòng lặp, gồm giới hạn roll mỗi
  vòng (`Options.MaxRollsPerRound`, mặc định 3, 0 = không giới hạn).
- `Services/PlanExecutor.cs` (thêm) — `ToEnglishName` (Trung→Anh),
  `GetChampionCost`, `SerializeModel` đổi từ private sang public;
  `ExecuteResult.Rolled` (plan này có thật sự roll không) và thuộc tính
  `IsDryRun` để vòng lặp biết roll trong DryRun chỉ là mô phỏng.
- `Services/CardService.cs` (thêm) — `GetCurrentShopNames()` trả 5 tên bài
  shop vừa OCR (bản sao).
- `Forms/NecessaryForm/MainForm.cs` (thêm) — field + khởi tạo
  `_planExecutor` (DryRun=true, thư mục dữ liệu `exe/TFT`) và
  `_roundLoopService`, cùng 2 hàm `StartRoundLoop()` / `StopRoundLoop()`.

Ngoài clone:

- `state_builder.py` (thêm) — cờ `--en` + tham số `already_english` của
  `build()`: state đã là tiếng Anh thì bỏ qua `translate_state`.
- `test_roundloop.py` — bản mirror Python của logic quyết định trong C#.
- `README_ROUNDLOOP.md` — file này.

## Cài trên PC của bạn (thư mục `exe/TFT`)

```
TFT/
  state_builder.py
  set19_champion_name_map.json
  set19_item_name_map.json
  loop_state.json      (tự sinh mỗi vòng)
  loop_result.json     (tự sinh mỗi vòng)
  loop_plan.json       (tự sinh mỗi vòng)
  executor_positions.json  (executor tự sinh sau lần chạy thật đầu tiên)
```

Ngoài ra cần: Python (lệnh `python` chạy được trong PATH) và llama-server
đang chạy với model `tft-qwen3-0.6b-q8_0.gguf` ở `127.0.0.1:8080`
(lệnh chạy như các lần test trước: `llama-server -m <gguf> -c 2048 --jinja
--port 8080 --host 127.0.0.1`).

## Cách bật

Đã có nút bấm trên giao diện chính: hàng thứ hai trong khu vực người dùng,
bên phải ô chọn赛季, một công tắc mới có nhãn **"自动回合"**
(`capsuleSwitch_自动回合`, `MainForm.Designer.cs`). Bật lên là vòng lặp
chạy, tắt đi là dừng (dừng xong vòng đang chạy dở sẽ không động chuột nữa).

Đồng bộ 2 chiều theo đúng mẫu 3 công tắc cũ: bật công tắc gọi
`RoundLoopService.Start()`, tắt gọi `Stop()`; ngược lại service đổi trạng
thái cũng tự拨 công tắc về đúng vị trí (`IsRunningChanged` +
`OnRoundLoopChanged`, có cờ `_isSyncingRoundLoop` chống gọi ngược).

Lưu ý: `Start()` sẽ tự mở high light OCR nếu cả high light lẫn auto-buy
đều chưa chạy, nên bật công tắc "自动回合" xong bạn sẽ thấy cả công tắc
high light bật theo — đó là bình thường, vòng lặp cần OCR shop để chạy.

## Test đã chạy (trong sandbox, không cần game)

- **`state_builder.py --en` kiểm chứng thật với model:** prompt giống hệt
  bản ghi cũ (so ký tự), plan khớp 7/7 trường không phải đồ, validator
  vẫn bắt đủ lỗi đồ của lần chạy mới (5 cảnh báo, đồ khác nhau do model
  lấy mẫu ở temperature 0.2).
- **Logic vòng lặp:** `test_roundloop.py` PASS toàn bộ: shop phải ổn định
  2 lần mới chạy, shop đã chạy rồi không chạy lại, gap 15 giây chặn chạy
 连着, thiếu số thì bỏ qua, gộp state đúng (số ghi đè model, shop mới,
  comp dịch tên).
- **Giới hạn roll:** `test_roundloop.py` PASS toàn bộ phần roll cap: đủ 3
  lần thì action roll bị đổi thành save (save/level không bị đổi), đổi
  vòng thì bộ đếm về 0, roll trong DryRun và roll bị bỏ qua vì thiếu vàng
  đều không tính, `MaxRollsPerRound = 0` thì không bao giờ chặn.
- **C# biên dịch:** `RoundLoopService.cs` + `PlanExecutor.cs` (đã sửa) +
  `GameStateReader.cs` + `AutomaticSettings.cs` build sạch **0 lỗi** với
  .NET SDK 8.0 (đối chiếu stub API chép từ code thật; 42 warning CA1416
  chỉ áp dụng khi build trên Linux). Chưa build cả project WinForms trên PC.

## Chưa làm / giới hạn đã biết

- Nút bấm trên UI đã có: công tắc "自动回合" (xem "Cách bật").
- Vòng đầu tiên: bàn/hàng chờ trong model của executor đang trống (nó chỉ
  biết những gì nó tự mua/tự đặt). Tướng bạn tự tay mua trước khi bật vòng
  lặp sẽ không có trong state, plan có thể bảo "vào sân" một con đã ở trên
  bàn — executor sẽ bỏ qua bước đó và ghi log. Muốn đọc bàn thật thì phải
  làm template matching chân dung (việc sau này).
- Chưa hỗ trợ chọn lõi (augment): vòng chuẩn bị không có lõi, model có
  task riêng cho lõi nhưng vòng lặp chưa gọi.
- 5矩形 số của GameStateReader vẫn cần hiệu chỉnh trên máy thật
  (xem `README_GAMESTATE.md`); tọa độ bàn cờ của executor cũng vậy
  (xem `README_EXECUTOR.md`).
