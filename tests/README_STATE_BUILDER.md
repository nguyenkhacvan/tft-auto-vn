# State builder — JinChanChanTool → LLM_TFT

Bước 3 trong lộ trình kết hợp LLM_TFT + JinChanChanTool. Đọc state game bằng
tên tiếng Trung (đúng như JinChanChanTool OCR/dùng trong `HeroData.json` và
`Equipment.json`), dịch sang tiếng Anh, dựng đoạn text state đúng format model
đã train, hỏi model qua llama-server, rồi **kiểm tra plan với state thật trước
khi cho chạy** — vì test độc lập đã cho thấy model hay bịa đồ không ghép được.

## File

- `state_builder.py` — builder + validator + client llama-server.
- `state_example.json` — state mẫu trong README của LLM_TFT (vòng 4-3, đội
  Renegade Qiyana), viết bằng tên Trung.
- `set19_champion_name_map.json` — 93 tên tướng Trung → Anh (đã làm trước).
- `set19_trait_name_map.json` — 47 tộc/hệ Trung → Anh. Kiểm chứng bằng cách
  nối tên tướng đã xác minh với bảng tiếng Anh từ file game patch 19.1
  (tft.ninja): **93/93 tướng khớp chính xác**, kể cả Akali (hợp của 2 bản).
  Mấy map không đoán được bằng dịch nghĩa: 非主流=Renegade, 舞者=Slayer,
  音乐制作人=Hitmaker, 海之歌=Beach Pop, 乐风仙子=Windblessed,
  灵罗吉他=Melodic Heart, 说唱女王=Freestyle, 大触打击乐=Illbeats.
- `set19_item_name_map.json` — 147 đồ Trung → Anh, kèm công thức ghép
  (`recipes`, 55 món có công thức) và mức tin cậy từng tên: 66 high,
  80 medium, 0 low, 1 unverified (暗行者之爪 — không có tên Anh trong cả
  dữ liệu gốc của Riot (Data Dragon 16.24.1) lẫn danh sách tft.ninja, builder
  giữ nguyên tên Trung và cảnh báo). Tên đồ đối chiếu với Data Dragon 16.24.1
  (file `dd_item_zh.json`/`dd_item_en.json`); công thức kiểm chứng lại từng
  món trên trang chi tiết tft.ninja (52/52 món có công thức + 3 vương miện
  đều khớp). Lưu ý: file này từng bị ghi đè nhầm trưa 11/12 bằng một bản
  dựng dở (chỉ 82/147 món, sai format) rồi được dựng lại và kiểm chứng đầy
  đủ — xem `rebuild_item_map.py`.
- `test-run-20261211/state-builder/result.json` — kết quả test thật ngày 11/12.

## Cách dùng

```bash
# Chỉ dựng text state (không cần model chạy)
python3 state_builder.py state_example.json

# Hỏi model + kiểm tra plan (cần chạy server trước, ở tab khác)
./llamacpp/llama-server -m ~/workspace/downloads/llm-tft/tft-qwen3-0.6b-q8_0.gguf \
    -c 2048 -ngl 99 --jinja --port 8080
python3 state_builder.py state_example.json --ask
# Xong thì tắt server để giải phóng RAM.
```

State đầu vào là JSON với tên Trung, theo mẫu `state_example.json`:
`stage`, `level`, `xp`/`xp_max`, `gold`, `hp`, `streak` {type win|lose, count},
`board_max`, `top4` {level, hp}, `comp` {name_en, members_en}, `board`/`bench`
[{name_zh, stars, items_zh}], `waiting_items_zh`, `shop` [{name_zh, cost}].

## Kết quả test thật (11/12/2026)

- Text state builder dựng ra gần như giống hệt ví dụ trong README của tác giả
  (chỉ khác: builder liệt kê đủ cả Slayer 1 và True Damage 1 mà ví dụ gốc bỏ
  sót, và viết "Hand of Justice"/"Tear of the Goddess" theo đúng tên chuẩn).
- Hỏi model trên state mẫu: plan trả về khớp đáp án mẫu 6/8 trường như lần
  test độc lập (save, mua Neeko, bán Swain+Yone, K'Sante+Qiyana vào,
  Viego ra, carry Ekko; hàng trước thiếu K'Sante).
- **Validator bắt được toàn bộ lỗi ở phần đồ** — đúng chỗ model yếu nhất:
  - Ekko đã có Evenshroud + Spirit Visage rồi mà model lại ghép thêm.
  - Model đưa Giant's Belt (đồ lẻ) vào ô đồ hoàn chỉnh cho Ekko.
  - Cả 3 món cho Evelynn đều không ghép được từ đồ chờ: Thief's Gloves cần
    2 găng (đang có 0), Jeweled Gauntlet cần gậy + găng (0 + 0), Hextech
    Gunblade cần kiếm + gậy (chỉ có kiếm, thiếu gậy).
- Chạy 2 lần trên cùng một state, phần đồ model bịa khác nhau mỗi lần
  (lần trước: Nashor's Tooth/Rabadon's/Hand of Justice cho Evelynn) —
  nên **không bao giờ thực thi trường `items` khi chưa qua validator**.
- **Dựng lại map đồ + test lại trưa 11/12** (`test-run-20261211/state-builder/result-rebuilt.json`):
  state và prompt dựng ra giống hệt lần test trước; plan khớp 6/8 trường
  như cũ, chỉ khác đồ Evelynn (lần này Thief's Gloves/Hextech Gunblade/
  Blue Buff — vẫn sai cả 3, validator bắt đủ). Bản map dựng lại còn sửa
  được một câu cảnh báo: Giant's Belt giờ báo đúng là "đồ lẻ chưa ghép"
  thay vì "không rõ công thức" như trước.

## Validator kiểm tra những gì

Mua phải có trong shop + đủ vàng; bán phải ở hàng chờ; vào sân phải ở hàng
chờ (hoặc vừa mua); ra sân phải đang trên sàn; carry và hàng trước phải có
trên sàn sau khi vào/ra; không vượt số tướng tối đa; action save/level/roll
phải đủ vàng; đồ ghép phải đủ đồ lẻ trong đồ chờ (trừ dần theo từng món),
không trùng đồ tướng đã có, không quá 3 đồ/tướng; đồ Radiant/huy hiệu không
công thức thì cảnh báo là chỉ lấy từ lõi/bùa chứ không ghép được.

Validator chỉ kiểm tra **tính hợp lệ**, không chấm **độ hay**: front thiếu
K'Sante vẫn hợp lệ (K'Sante có trên sàn) dù đáp án mẫu có K'Sante. Muốn plan
hay hơn nữa thì khóa carry + front bằng luật trước khi thực thi.

## Giới hạn còn lại

- Akali: tool gộp 2 bản thành một mục nên tộc đếm cho Akali là hợp của cả
  hai (K/DA + True Damage + Freestyle); cần xem tộc trên bàn để biết bản nào.
- Tên đồ Ornn artifact/support item mức low/medium: builder vẫn dịch nhưng
  cảnh báo, nên đối chiếu trong game khi gặp.
- Builder mới nhận state từ file JSON — chưa nối trực tiếp với output OCR
  của JinChanChanTool (cần hook đọc shop/bàn từ tool, bước sau).
- Chỉ test trên tài khoản phụ, không bao giờ dùng tài khoản chính
  (bot tự chơi = nguy cơ ban vĩnh viễn theo điều khoản Riot).
