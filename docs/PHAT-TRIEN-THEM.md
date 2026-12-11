# Thiếu sót & hướng phát triển thêm — TFT Auto VN

Tài liệu này liệt kê những gì bot **chưa làm được** và thứ tự ưu tiên
nên làm tiếp. Mục "Giới hạn đã biết" trong `README.md` mô tả hiện trạng;
ở đây là kế hoạch đi tiếp. Thứ tự xếp theo giá trị thực tế mang lại,
không phải theo độ khó.

## 0. Việc quan trọng nhất trước mọi thứ khác

**Chạy thử một ván thật ở chế độ DryRun, rồi hiệu chỉnh tọa độ.**

Chưa có việc nào khác có ý nghĩa nếu chưa làm bước này: mọi test đến giờ
đều là test giả lập, chưa có số đo nào trên màn hình game thật. Cần đo:

- Tỉ lệ đọc đúng tên 5 lá shop (mục tiêu: đúng gần hết, sai thì xem lại ô).
- Tỉ lệ đọc đúng vàng/cấp/XP/máu/vòng (5 số).
- Log một vòng đầy đủ: plan model trả có hợp lý không, executor có
  bấm đúng ô không.

Xem `docs/HUONG-DAN-SU-DUNG.md` để biết cách xem log và ảnh debug.

## 1. Đọc bàn cờ, hàng chờ và đồ thật (ưu tiên cao nhất)

**Vấn đề:** hiện tại executor chỉ biết những gì chính nó đã mua/đặt
(ghi nhớ nội bộ). Tướng trên bàn và hàng chờ chỉ hiện chân dung, không
có tên chữ nên OCR không đọc được; đồ là icon nên OCR cũng không đọc
được. Tướng bạn tự tay mua trước khi bật vòng lặp sẽ không có trong
state. Executor cũng không mô hình hóa việc game tự gộp 3 tướng 1 sao
trên bàn thành 2 sao.

**Hướng làm:** template matching theo ảnh chân dung tướng và icon đồ
(cách mà TFT-Hextech-Helper dùng): chụp màn hình, so khớp với bộ ảnh
mẫu của 93 tướng và 147 đồ, xác định tướng/đồ ở từng ô bàn/hàng chờ/
thanh đồ. Cần bộ ảnh mẫu đúng độ phân giải game (1920×1080) và ngưỡng
khớp đủ chặt để không nhận nhầm.

**Làm xong thì được:** state đúng với game thật, plan của model mới
có cơ sở; sửa được lỗi gộp sao trên bàn; biết được đồ rơi ra trong game.

## 2. Nhặt orb đồ sau vòng quái + đi carousel

**Vấn đề:** sau mỗi vòng quái, game rơi orb đồ phải bấm vào mới nhặt;
hiện tại bot không nhặt, mất đồ cả ván. Tới vòng carousel, bot đứng yên
và nhận tướng ngẫu nhiên còn lại.

**Hướng làm:** phát hiện orb trên màn hình sau vòng quái (vị trí orb
thường cố định theo từng vòng), bấm nhặt; ở carousel, đọc tên tướng
trên vòng xoay (OCR hoặc template), chọn theo đội hình đang theo rồi
di chuyển tới ô tướng đó.

## 3. Task economy trong `state_builder.py`

**Vấn đề:** model có task economy (quyết định roll hay tiết kiệm theo
máu/vàng/vòng), nhưng `state_builder.py` hiện chỉ làm task plan và
augment. Quyết định roll/save hiện nằm trong plan vòng đấu, không tách
riêng để kiểm tra.

**Hướng làm:** thêm `--task economy` như docstring cũ từng ghi:
đưa state kinh tế (máu, vàng, vòng, lợi tức) cho model, lấy về
`{"action": "roll" | "save"}`, kiểm tra bằng luật (vd: dưới 30 máu
thì không save vô lý) trước khi chạy.

## 4. Giao diện Settings cho các ô tọa độ

**Vấn đề:** 5 ô số (vàng/cấp/XP/máu/vòng) và 3 ô tên lõi hiện chỉnh
bằng cách sửa code rồi build lại. Người dùng không quen code sẽ không
chỉnh được.

**Hướng làm:** thêm mục trong SettingForm cho nhập/xem trước 8 ô này
(giống cách SettingForm hiện lưu 5 ô tên shop), kèm nút chụp thử để xem
ảnh cắt ra có đúng chữ không.

## 5. Phát hiện giai đoạn chuẩn bị tốt hơn

**Vấn đề:** hiện tại loop đoán "đang ở giai đoạn chuẩn bị" bằng cách
shop đổi nội dung hoặc shop trống. Shop vẫn hiện trong lúc giao tranh
nên cách này chỉ là heuristic, có thể chạy cycle sai lúc.

**Hướng làm:** tìm một dấu hiệu chắc chắn hơn trên HUD, vd: đồng hồ
đếm ngược của giai đoạn, hoặc nút mua/làm mới chỉ bấm được khi đang
chuẩn bị. Cần đo trên game thật trước.

## 6. Phân biệt 2 biến thể Akali

**Vấn đề:** Akali có 2 bản 5 vàng (K/DA và True Damage) nhưng tool gộp
làm một với tộc hợp nhất. Model có thể tính sai tộc đang kích hoạt.

**Hướng làm:** khi đọc shop hoặc khi mua Akali, xem tộc nào trong 2 tộc
(K/DA, True Damage) đang có tướng khác trên bàn để chọn đúng biến thể;
ghi rõ biến thể vào state.

## 7. Điểm MetaTFT cho lõi trong prompt

**Vấn đề:** prompt chọn lõi hiện chỉ có tên + mô tả lõi, không có đánh
giá mạnh/yếu theo meta. Model phải tự đoán lõi nào tốt.

**Hướng làm:** lấy điểm S/A/B/C/D của từng lõi từ MetaTFT (theo đội
hình đang theo), chèn vào prompt dạng `[MetaTFT: S]` như format gốc
của LLM_TFT đã định nghĩa.

## 8. Khóa carry, giữ người cầm đồ ổn định

**Vấn đề:** model nhỏ có thể tự mâu thuẫn giữa các vòng: đổi carry,
bán tướng vừa mua, chuyển đồ lung tung.

**Hướng làm:** validator giữ lại carry và người cầm đồ đã chọn ở vòng
trước, chỉ cho đổi khi có lý do rõ (vd: tướng carry lên 2 sao, hoặc
đồ tốt hơn hẳn). Cần test xem khóa này có làm giảm linh hoạt quá không.

## 9. Đo tỉ lệ top 4 thật

**Vấn đề:** chưa có con số nào nói bot chơi hay tới đâu. Mọi đánh giá
hiện tại đều là điểm trên dữ liệu mẫu, không phải kết quả ván thật.

**Hướng làm:** chạy nhiều ván trên tài khoản phụ (ít nhất 10–20 ván),
ghi lại mỗi ván: vị trí cuối, số vòng bot tự chơi, số lỗi OCR, số plan
bị validator chặn. Tỉ lệ top 4 mới là thước đo cuối cùng.

## 10. Nghiên cứu: model lớn hơn?

**Trạng thái:** chưa xác minh. Có một model Qwen3 2B khác trên
Hugging Face (`canhettg113/tft-qwen35-2b-gguf`), nhưng đó **không
phải** model của tác giả LLM_TFT, chưa kiểm chứng chất lượng và chưa
biết có đúng format prompt hay không. Model lớn hơn có thể quyết định
tốt hơn nhưng chạy chậm hơn và tốn RAM hơn. Chỉ thử khi các mục 1–3
đã xong và bot đã chơi được ván thật ổn định.

## Đóng góp

Repo mở theo GPL-3.0. Muốn đóng góp thì mở issue mô tả rõ: đang ở mục
nào trong danh sách trên, test trên game thật ra sao (kèm log/ảnh),
rồi gửi pull request. Mọi thay đổi liên quan tới chơi thật đều phải
kèm kết quả test DryRun, không chỉ test mirror.
