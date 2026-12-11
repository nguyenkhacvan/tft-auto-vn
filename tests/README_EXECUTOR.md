# Executor — thực thi plan của LLM_TFT bằng chuột/phím

Bước 4 trong lộ trình kết hợp LLM_TFT + JinChanChanTool. Đọc plan JSON mà
`state_builder.py` đã hỏi model và kiểm tra xong, rồi thực thi trong game
bằng chuột/phím thật: mua, bán, lên/xuống sân, hợp đồ, xếp hàng trước,
nâng cấp/refresh.

## File

Trong clone JinChanChanTool (`jinchanchantool/SourceCode/JinChanChanTool/`):

- `Services/PlanExecutor.cs` — executor (mới, ~1100 dòng).
- `DataClass/StaticData/TftExecutorCoordinateTemplates.cs` — tọa độ mặc định
  cho备战席/棋盘/装备栏/出售目标 (mới).
- `Services/AutomaticSetCoordinates/AutomationService.cs` — thêm 4 hàm lấy
 矩形：`GetBenchSlotRectangle`, `GetBoardHexRectangle`,
  `GetItemSlotRectangle`, `GetSellTargetRectangle` (sửa thêm, không đụng code cũ).
- `Services/PlanExecutor.cs` dùng đúng hạ tầng sẵn có của tool: tọa độ qua
  `AutomationService` (anchor bottom-center, base 1920×1080, tự scale theo
  cửa sổ), chuột qua `IKeyboardMouseDevice` (WinAPI/Makcu/KmBox đều chạy),
  click giữ chuột + hook đếm như `CardService`, delay lấy từ设置.

Ngoài clone, trong `~/workspace/tft-name-map/`:

- `test_executor.py` — bản mirror bằng Python của đúng logic trong
  `PlanExecutor.cs` (không chuột, chỉ mô phỏng). Chạy `python3 test_executor.py`.
- `README_EXECUTOR.md` — file này.

## Nó làm gì, theo thứ tự nào

Thứ tự cố định, không đổi được: **bán → mua → xuống sân → lên sân →
hợp đồ → xếp hàng trước → nâng cấp/refresh**.

- **Bán:** kéo từ备战席 tới商店区. Hoàn tiền theo luật game: 1★ = giá gốc,
  2★ = 3× giá − 1, 3★ = 9× giá − 1.
- **Mua:** click đúng卡槽商店 (hoặc đủ vàng +备战席 còn chỗ mới mua).
  Mua xong备战席 đủ 3 con giống nhau thì tự gộp sao (3×1★ → 2★) như game.
- **Xuống sân:** kéo từ棋盘 về备战席 còn trống.
- **Lên sân:** front trong plan đứng hàng 1 (trái → phải), carry đứng hàng 4
  giữa, còn lại đứng hàng 2. Kéo vào ô đã có棋子 thì đổi chỗ như game.
- **Hợp đồ:** chỉ hợp đồ hoàn chỉnh, và chỉ khi cả 2散件 đều đang ở装备栏
  mới bắt đầu kéo (tránh kéo dở một nửa rồi mới biết thiếu). Đồ đã có rồi,
  散件 lẻ,纹章/光明装 đều bỏ qua và ghi log.
- **Hàng trước:** chỉ挪棋子 chưa đứng hàng 1, tới ô trống ngoài cùng bên trái
  của hàng 1.
- **Nâng cấp/refresh:** level 4 vàng, roll 2 vàng, roll xong thì商店 coi như
  đổi mới (không mua tiếp theo商店 cũ). Save thì không làm gì.

## An toàn — đọc trước khi bật thật

1. **DryRun mặc định BẬT.** Chạy thử trước: chỉ ghi log + cập nhật模型,
   không động chuột. Log đúng hết rồi mới tắt DryRun.
2. **Mỗi bước đều复核 trong模型 trước khi hành động:**棋子 có đúng ở vị trí
   đó không, vàng có đủ không, ô có trống không. Không hợp lệ thì bỏ qua
   bước đó + ghi log, không点 bừa.
3. **Plan có警告 thì调用方 phải xử lý trước.** Executor là tuyến phòng thủ
   cuối, không phải tuyến đầu: `validate_plan` của state_builder vẫn là
   chốt chính. Đặc biệt phần `items` có警告 thì bỏ条目 đó đi rồi hẵng đưa
   cho executor.
4. **Hủy bất cứ lúc nào** bằng CancellationToken; chuột không bao giờ kẹt ở
   trạng thái按下 (finally 里一定抬起)。
5. **Chỉ chạy trên tài khoản phụ.** Bot tự chơi vi phạm điều khoản Riot,
   nguy cơ ban vĩnh viễn. Không bao giờ dùng tài khoản chính.

## Vị trí棋子 trên bàn — giới hạn lớn nhất của v1

State JSON không có vị trí棋盘 (chỉ có danh sách棋子). Executor tự giữ một
bảng vị trí,找 theo thứ tự:

1. `executor_positions.json` — file executor tự存 sau mỗi lần chạy thật;
2. 阵容预定站位 (`LineUpUnit.Position`) — vị trí bạn đã xếp sẵn trong tool;
3. Không tìm thấy = vị trí未知 → các bước下场/合装备/站位 liên quan tới棋子
   đó sẽ bị bỏ qua và ghi log.

Nghĩa là: **ván đầu tiên nên để executor tự xếp từ đầu** (nó xếp con nào thì
nhớ vị trí con đó).棋子 bạn tự tay xếp thì nó không biết ở đâu, trừ khi bạn
đã xếp sẵn trong阵容 của tool. Đây là giới hạn đã biết, không phải bug —
bước 5 (nối OCR) mới có thể đọc vị trí thật trên bàn.

Lưu ý nhỏ: tool xếp第 1 行 ở trên cùng面板, game thì trên cùng là后排, nên
mặc định `LineupRow1IsFront = false` (gameRow = 5 − editorRow). Nếu thực tế
ngược lại, đổi option này thành `true`.

## Tọa độ — bắt buộc phải校对

Tọa độ备战席/棋盘/装备栏 là **giá trị mặc định估算 theo layout chuẩn
1920×1080**, chưa量 trên máy thật:

- 备战席 9 ô: y −195, cách nhau 80, ô 70×70.
- 棋盘 28 ô: hàng 1 (trước, gần người chơi nhất) y −400, các hàng cách
  nhau ~95; cột cách nhau 130; hàng 2, 4 lệch phải nửa ô (+65).
- 装备栏 10 ô: y −210, bắt đầu x −930, cách nhau 40, ô 36×36.
- Bán: kéo tới giữa商店 (ô卡 3).

棋盘 có透视 nên hàng trên看起来挤 hơn hàng dưới — số trên chỉ là điểm bắt
đầu. **Trước khi chạy thật, dùng `GetAllRectangles()` vẽ tất cả矩形 lên màn
hình mà đối chiếu** (hoặc chạy DryRun rồi xem log tọa độ). Sai ô nào thì sửa
số đó trong `TftExecutorCoordinateTemplates.cs` — mỗi ô là một con số riêng,
sửa xong build lại là xong.

## Cách nối vào tool (MainForm)

`MainForm.cs` đã có `_automationService` (dòng ~217) và `_cardService`
(dòng ~287). Thêm ngay cạnh đó:

```csharp
private PlanExecutor? _planExecutor;

// ... trong hàm khởi tạo, sau _cardService:
_planExecutor = new PlanExecutor(
    _iManualSettingsService,
    _automationService,
    _keyboardMouseDevice,
    _iLineUpService,
    new PlanExecutor.Options { DryRun = true },   // 先演练，看日志对了再改 false
    dataFolder: Path.Combine(Application.StartupPath, "TFT"));

// Chạy một plan (plan.json + state_en.json do state_builder.py sinh ra):
PlanExecutor.ExecuteResult result = await _planExecutor.ExecuteFilesAsync(planPath, stateEnPath, token);
foreach (string line in result.Log)
    OutputForm.Instance.WriteLineOutputMessage(line + "\r\n");
```

Thư mục `TFT` cạnh file exe cần có 2 file map (copy từ đây):

- `set19_champion_name_map.json` (giá tiền + tên Trung/Anh)
- `set19_item_name_map.json` (công thức ghép đồ)

`executor_positions.json` sẽ tự sinh trong thư mục đó sau lần chạy thật đầu
tiên. Thiếu file map thì executor vẫn chạy mua/bán/lên/xuống sân, chỉ có
hợp đồ bị bỏ qua (không có công thức) và hoàn tiền bán按 0 金算.

## Test đã chạy (trong sandbox, không cần game)

- **C# biên dịch:** `PlanExecutor.cs` + `TftExecutorCoordinateTemplates.cs`
  build sạch 0 warning 0 error với .NET SDK 8.0 (đối chiếu stub API chép từ
  code thật của tool); file `AutomationService.cs` đã sửa cũng build sạch
  cùng `CoordinateCalculationService.cs` và các template thật. Lưu ý: đây
  mới chỉ là biên dịch đối chiếu stub, chưa phải build cả project WinForms
  trên máy Windows — bước đó làm trên PC của bạn bằng `dotnet build`.
- **Logic:** `test_executor.py` chạy 3 kịch bản, đều PASS:
  1. Plan thật từ `result-rebuilt.json`: 6 lỗi đồ đều bị chặn đúng như
     validator (2 món trùng, 1散件, 3 món thiếu nguyên liệu — trong đó
     Blue Buff cần 2 giọt nước mắt nhưng chỉ có 1, test này bắt được một
     bug đếm trùng mà bản C# đầu tiên cũng mắc, đã sửa cả hai bên);
     vàng 44 → 50 (bán Swain +3, Yone +4, mua Neeko −1), bàn đủ 7/7.
  2. Plan sạch: Sterak's Gage hợp thành công (kiếm + đai đều có), Ekko lên
     hàng trước, 0 bước bị bỏ qua.
  3. Edge: thiếu vàng thì bỏ qua từng món, không mua quá số vàng có;
     roll xóa商店.

## Chưa làm (bước 5 — nối thành vòng tự động)

- Executor mới nhận plan/state từ **file JSON**, chưa tự đọc OCR của tool.
  Vòng đầy đủ là: tool OCR商店 → state_builder dịch + hỏi model →
  executor chạy plan → vòng sau đọc lại state. Phần nối này để bước 5.
- Không hỗ trợ chọn lõi (augment): plan vòng chuẩn bị không có lõi, model
  có task riêng cho lõi nhưng executor v1 chưa làm.
- Không tự kiểm chứng kết quả bằng OCR sau khi chạy (ví dụ mua xong商店 ô
  đó có trống không). Sai lệch sẽ được vòng sau đọc state mới mà sửa.
- Tên trùng nhau trên bàn (2 con Neeko 1★ cùng lúc) thì tìm con đầu tiên —
  validator cũng vậy.
- Hợp sao trên bàn (2 con trên sân + mua con thứ 3) chưa mô phỏng, chỉ có
  hợp sao ở备战席.
