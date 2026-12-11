#!/usr/bin/env python3
"""State builder: JinChanChanTool (Chinese OCR state) -> LLM_TFT prompt -> validated plan.

Pipeline (roadmap step 3 of the LLM_TFT + JinChanChanTool combine):
  1. Input: a game state in Chinese, exactly as JinChanChanTool's data files
     describe it (champion names from HeroData.json, item names from
     Equipment.json). See state_example.json (the LLM_TFT README example).
  2. Translate champions/items/traits to English with the verified maps:
     set19_champion_name_map.json (93 names), set19_trait_name_map.json
     (47 traits, 93/93 units exact), set19_item_name_map.json (147 items).
  3. Render the state as the Vietnamese prompt text the model was trained on
     (same format as state_round_plan.txt / LLM_TFT README section 3.1).
  4. (Optional, --ask) Send it to a running llama-server and parse the
     round-plan JSON.
  5. Validate the plan against the real state BEFORE anything executes it.
     This is the guard the standalone test showed we need: the model
     suggested items for Evelynn that cannot be built from the waiting
     components (and a Red Buff Ezreal already holds), and a front line
     missing K'Sante. Those two failure modes are caught here.

Usage:
  python3 state_builder.py state_example.json            # render only
  python3 state_builder.py state_example.json --ask      # render + ask model + validate
  python3 state_builder.py state.json --en --task augment --augments aug.json --ask
                                                         # pick 1 of 3 augments (economy task: chưa làm)

The llama-server must already be running (the model is NOT started here):
  ./llamacpp/llama-server -m ~/workspace/downloads/llm-tft/tft-qwen3-0.6b-q8_0.gguf \\
      -c 2048 -ngl 99 --jinja --port 8080

Output is JSON on stdout when --json is given, human-readable otherwise.
Only test on a secondary account, never the main account (Riot ToS ban risk).
"""
import argparse
import json
import os
import re
import sys
from collections import Counter

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
DEFAULT_SERVER = "http://127.0.0.1:8080"

SYSTEM_DECISION = ("Bạn là huấn luyện viên TFT Set 19 cấp Thách Đấu, điều khiển "
                   "tool tự chơi. Đọc trạng thái và chỉ trả lời đúng một object "
                   "JSON theo yêu cầu.")
PLAN_INSTRUCTION = (
    "Kế hoạch vòng chuẩn bị: tiết kiệm/lên cấp/roll, mua tướng nào trong shop, "
    "bán tướng nào ở hàng chờ, tướng nào vào sân (in), tướng nào ra hàng chờ "
    "(out), ai là carry, ghép đồ gì cho ai (items), ai đứng hàng trước (front). "
    "Nghĩ ngắn rồi trả JSON {\"action\": \"save|level|roll\", \"buy\": [], "
    "\"sell\": [], \"in\": [], \"out\": [], \"carry\": \"\", \"items\": {}, "
    "\"front\": []}."
)
PLAN_FIELDS = ["action", "buy", "sell", "in", "out", "carry", "items", "front"]


def _load(name):
    with open(os.path.join(BASE_DIR, name), encoding="utf-8") as f:
        return json.load(f)


CHAMPION_MAP = _load("set19_champion_name_map.json")["map"]
TRAIT_MAP = _load("set19_trait_name_map.json")["map"]
ITEM_DOC = _load("set19_item_name_map.json")
ITEM_MAP = ITEM_DOC["map"]
AUGMENT_DOC = _load("augment_name_map.json")
AUGMENT_MAP = AUGMENT_DOC["map"]  # zh -> {en, desc_en, tier, confidence}
RECIPES = ITEM_DOC["recipes"]  # en item -> [component en, component en]
COMPONENT_NAMES_EN = {v["en"] for v in ITEM_MAP.values() if v["type"] == "散件"}

# English traits per champion, from JinChanChanTool HeroData + verified trait map.
# Akali is the union of both variants (K/DA + True Damage + Freestyle) because
# the tool has a single 阿卡丽 entry; trait counts with Akali are approximate.
_HERO = _load("jinchanchantool/SourceCode/JinChanChanTool/Resources/HeroDatas/S19_云顶/HeroData.json")
CHAMPION_TRAITS = {}
CHAMPION_COST = {}
for _h in _HERO:
    _en = CHAMPION_MAP[_h["HeroName"]]
    CHAMPION_TRAITS[_en] = sorted({TRAIT_MAP[t] for t in _h["Profession"] + _h["Peculiarity"]})
    CHAMPION_COST[_en] = _h["Cost"]
CHAMPION_NAMES_EN = set(CHAMPION_MAP.values())


class StateError(ValueError):
    pass


def translate_champion(zh):
    """Chinese champion name -> English. Returns (en, warning or None)."""
    if zh in CHAMPION_MAP:
        en = CHAMPION_MAP[zh]
        if en == "Akali":
            return en, ("Akali gộp 2 bản K/DA và True Damage trong tool; "
                        "cần xem tộc trên bàn để biết bản nào")
        return en, None
    return zh, f"Tướng lạ không có trong map Set 19: {zh}"


def translate_item(zh):
    """Chinese item name -> (English, warning or None)."""
    entry = ITEM_MAP.get(zh)
    if entry is None:
        return zh, f"Đồ lạ không có trong map Set 19: {zh}"
    en = entry["en"]
    if en is None:
        return zh, f"Đồ chưa có tên tiếng Anh xác minh, giữ nguyên tên Trung: {zh}"
    if entry["confidence"] in ("low", "medium"):
        return en, (f"Tên tiếng Anh của {zh} ({en}) chỉ ở mức tin cậy "
                    f"{entry['confidence']}, nên kiểm tra trong game")
    return en, None


def translate_state(state):
    """Translate a Chinese state dict to an English one. Returns (en_state, warnings)."""
    warnings = []

    def tr_champ_list(units, where):
        out = []
        for u in units:
            en, w = translate_champion(u["name_zh"])
            if w:
                warnings.append(f"{where}: {w}")
            items = []
            for it in u.get("items_zh", []):
                en_it, w_it = translate_item(it)
                if w_it:
                    warnings.append(f"{where} {en}: {w_it}")
                items.append(en_it)
            out.append({"name": en, "stars": u.get("stars", 1), "items": items})
        return out

    en_state = {
        "stage": state["stage"],
        "level": state["level"],
        "xp": state.get("xp"),
        "xp_max": state.get("xp_max"),
        "gold": state["gold"],
        "hp": state["hp"],
        "streak": state.get("streak", {}),
        "board_max": state.get("board_max", state["level"]),
        "top4": state.get("top4"),
        "comp": state.get("comp", {}),
        "board": tr_champ_list(state.get("board", []), "Trên sàn"),
        "bench": tr_champ_list(state.get("bench", []), "Hàng chờ"),
        "waiting_items": [],
        "shop": [],
    }
    for it in state.get("waiting_items_zh", []):
        en_it, w_it = translate_item(it)
        if w_it:
            warnings.append(f"Đồ chờ: {w_it}")
        en_state["waiting_items"].append(en_it)
    for s in state.get("shop", []):
        en, w = translate_champion(s["name_zh"])
        if w:
            warnings.append(f"Shop: {w}")
        en_state["shop"].append({"name": en, "cost": s.get("cost", CHAMPION_COST.get(en))})
    return en_state, warnings


def compute_traits(board, bench=None):
    """Count English traits on the board. Emblem items add their trait.

    bench is ignored (traits only count on the board), kept for clarity.
    Returns a dict trait -> count, including traits with count 1.
    Akali counts all three of her union traits (approximate, see note above).
    """
    counts = Counter()
    for u in board:
        for t in CHAMPION_TRAITS.get(u["name"], []):
            counts[t] += 1
        for it in u.get("items", []):
            if it.endswith(" Emblem"):
                counts[it[:-len(" Emblem")]] += 1
    return dict(counts)


def _fmt_unit(u):
    s = f"{u['name']} {u['stars']}★"
    if u["items"]:
        s += " [" + ", ".join(u["items"]) + "]"
    return s


def render_state(en_state):
    """Render the English state as the Vietnamese prompt text (README format)."""
    st = en_state
    lines = [PLAN_INSTRUCTION]
    streak = st.get("streak") or {}
    streak_txt = ""
    if streak:
        kind = "thắng" if streak.get("type") == "win" else "thua"
        streak_txt = f" Chuỗi: {kind} {streak.get('count', 0)}."
    top4_txt = ""
    if st.get("top4"):
        top4_txt = f" Mốc top 4: level {st['top4'].get('level')}, máu {st['top4'].get('hp')}."
    xp_txt = f" (XP {st['xp']}/{st['xp_max']})" if st.get("xp") is not None else ""
    lines.append(
        f"Vòng {st['stage']}. Level {st['level']}{xp_txt}, vàng {st['gold']}, "
        f"máu {st['hp']}, ra sân tối đa {st['board_max']}.{streak_txt}{top4_txt}"
    )
    comp = st.get("comp") or {}
    if comp.get("name_en"):
        members = ", ".join(comp.get("members_en", []))
        lines.append(f"Đội meta: {comp['name_en']} ({members}).")
    elif comp.get("name"):
        lines.append(f"Đội meta: {comp['name']}.")
    board = st["board"]
    lines.append("Trên sàn: " + (", ".join(_fmt_unit(u) for u in board) + "." if board else "trống."))
    bench = st["bench"]
    lines.append("Hàng chờ: " + (", ".join(_fmt_unit(u) for u in bench) + "." if bench else "trống."))
    waiting = st["waiting_items"]
    lines.append("Đồ chờ: " + (", ".join(waiting) + "." if waiting else "không có."))
    shop = st["shop"]
    shop_txt = ", ".join(
        f"{s['name']} {s['cost']}v" if s.get("cost") is not None else s["name"] for s in shop
    )
    lines.append("Shop: " + (shop_txt + "." if shop_txt else "trống."))
    traits = compute_traits(board)
    trait_txt = ", ".join(
        f"{t} {c}" for t, c in sorted(traits.items(), key=lambda kv: (-kv[1], kv[0]))
    )
    lines.append("Tộc/hệ: " + (trait_txt + "." if trait_txt else "không có."))
    return "\n".join(lines)


def ask_model(prompt, server=DEFAULT_SERVER, max_tokens=260, temperature=0.2, timeout=300):
    """POST the prompt to llama-server, return (parsed_json, raw_content, error)."""
    import requests

    r = requests.post(f"{server}/v1/chat/completions", json={
        "messages": [{"role": "system", "content": SYSTEM_DECISION},
                     {"role": "user", "content": prompt}],
        "temperature": temperature, "max_tokens": max_tokens,
    }, timeout=timeout)
    r.raise_for_status()
    content = r.json()["choices"][0]["message"]["content"]
    after = content.split("</think>")[-1]
    m = re.search(r"\{.*\}", after, re.S)
    if not m:
        return None, content, "no JSON object found after </think>"
    try:
        return json.loads(m.group(0)), content, None
    except json.JSONDecodeError as e:
        return None, content, f"JSON parse error: {e}"


def validate_plan(plan, en_state):
    """Check a round-plan JSON against the real state. Returns a list of warnings.

    Catches exactly what the standalone test showed going wrong: items the
    model invents that cannot be built from the waiting components (incl. an
    item another unit already holds), a front line naming units that are not
    on the board after in/out, and buy/sell/in/out naming units that are not
    where the plan claims they are.
    """
    warnings = []
    if not isinstance(plan, dict):
        return ["Plan không phải object JSON."]
    for f in PLAN_FIELDS:
        if f not in plan:
            warnings.append(f"Thiếu trường {f} trong JSON.")
    if warnings:
        return warnings

    board = {u["name"]: u for u in en_state["board"]}
    bench = {u["name"]: u for u in en_state["bench"]}
    shop = {s["name"]: s for s in en_state["shop"]}
    gold = en_state["gold"]

    # --- buy: must be in shop, must be affordable ---
    buy_cost = 0
    for name in plan.get("buy", []):
        if name not in shop:
            warnings.append(f"Mua {name} nhưng {name} không có trong shop.")
        elif shop[name].get("cost") is not None:
            buy_cost += shop[name]["cost"]
        if name not in CHAMPION_NAMES_EN:
            warnings.append(f"Mua {name}: tên tướng lạ, không có trong Set 19.")
    if buy_cost > gold:
        warnings.append(f"Mua hết {buy_cost} vàng nhưng chỉ còn {gold} vàng.")

    # --- sell: must be on the bench ---
    for name in plan.get("sell", []):
        if name not in bench:
            warnings.append(f"Bán {name} nhưng {name} không có ở hàng chờ.")

    # --- in/out: in must be bench (or just bought), out must be on board ---
    bought = set(plan.get("buy", []))
    for name in plan.get("in", []):
        if name not in bench and name not in bought:
            warnings.append(f"Cho {name} vào sân nhưng {name} không ở hàng chờ (và không mua).")
    for name in plan.get("out", []):
        if name not in board:
            warnings.append(f"Cho {name} ra hàng chờ nhưng {name} không có trên sàn.")

    # --- board after in/out ---
    after = set(board) - set(plan.get("out", [])) | set(plan.get("in", []))
    carry = plan.get("carry", "")
    if carry:
        if carry not in after:
            warnings.append(f"Carry là {carry} nhưng {carry} không có trên sàn sau khi vào/ra.")
        if carry not in CHAMPION_NAMES_EN:
            warnings.append(f"Carry {carry}: tên tướng lạ, không có trong Set 19.")
    for name in plan.get("front", []):
        if name not in after:
            warnings.append(f"Hàng trước có {name} nhưng {name} không có trên sàn sau khi vào/ra.")
    if len(after) > en_state["board_max"]:
        warnings.append(f"Sau khi vào/ra có {len(after)} tướng trên sàn, vượt tối đa "
                        f"{en_state['board_max']}.")

    # --- action / gold ---
    action = plan.get("action")
    if action not in ("save", "level", "roll"):
        warnings.append(f"action lạ: {action!r} (chỉ save/level/roll).")
    elif action == "roll" and gold < 2:
        warnings.append("Muốn roll nhưng chỉ còn dưới 2 vàng.")
    elif action == "level" and gold < 4:
        warnings.append("Muốn lên cấp nhưng chỉ còn dưới 4 vàng.")

    # --- items: craftable from waiting components, not duplicated, slots free ---
    # Map unit -> items it already holds (after in/out; bought units hold nothing).
    held = {}
    for name, u in board.items():
        if name not in plan.get("out", []):
            held[name] = list(u.get("items", []))
    for name in plan.get("in", []):
        held.setdefault(name, list(bench[name]["items"]) if name in bench else [])
    waiting = Counter(en_state["waiting_items"])
    for unit, items in (plan.get("items") or {}).items():
        if unit not in after:
            warnings.append(f"Ghép đồ cho {unit} nhưng {unit} không có trên sàn sau khi vào/ra.")
            continue
        current = held.get(unit, [])
        for it in items:
            if it in current:
                warnings.append(f"{unit} đã có {it} rồi, model lại ghép thêm {it}.")
                continue
            recipe = RECIPES.get(it)
            if recipe is None:
                if it in COMPONENT_NAMES_EN:
                    warnings.append(f"{it} cho {unit}: đây là đồ lẻ chưa ghép, không phải "
                                    "đồ hoàn chỉnh — model có thể đang nhầm ô đồ.")
                elif it.endswith(" Emblem"):
                    warnings.append(f"{it} cho {unit}: không ghép được từ đồ chờ "
                                    "(không có công thức trong dữ liệu tool, thường từ lõi/bùa).")
                elif it.startswith("Radiant "):
                    warnings.append(f"{it} cho {unit}: đồ Radiant không ghép được từ đồ chờ "
                                    "(thường từ lõi/bùa).")
                else:
                    warnings.append(f"{it} cho {unit}: không rõ công thức, "
                                    "không kiểm tra được có ghép được từ đồ chờ không.")
                continue
            need = Counter(recipe)
            if all(waiting[c] >= n for c, n in need.items()):
                for c, n in need.items():
                    waiting[c] -= n
                current.append(it)
            else:
                have = ", ".join(f"{c} x{waiting[c]}" for c in sorted(set(recipe)))
                warnings.append(f"{it} cho {unit}: cần {recipe[0]} + {recipe[1]} nhưng đồ chờ "
                                f"chỉ còn {have or 'trống'}.")
            if len(current) > 3:
                warnings.append(f"{unit} sẽ có hơn 3 đồ ({len(current)} món) sau khi ghép {it}.")
        # an item the plan gives that another unit already holds, for awareness
        for it in items:
            for other, o_items in held.items():
                if other != unit and it in o_items and it not in (plan.get("items") or {}).get(other, []):
                    warnings.append(f"{it} đã có trên {other} rồi; ghép thêm cho {unit} "
                                    "cần đủ đồ chờ cho cả hai (đã kiểm tra ở trên).")
    return warnings


def translate_augments(augments_zh):
    """Chinese augment names -> [{name_en, desc_en}] + warnings.
    A name missing from the map keeps its Chinese text as name_en (the model
    still sees 3 options) and gets a warning; the caller decides whether
    that is good enough to ask."""
    out, warnings = [], []
    for zh in augments_zh or []:
        entry = AUGMENT_MAP.get(zh)
        if entry:
            out.append({"name_en": entry["en"], "desc_en": entry["desc_en"]})
        else:
            out.append({"name_en": zh, "desc_en": None})
            warnings.append(f"Lõi không có trong map: {zh}")
    return out, warnings


def render_augment_prompt(en_state, augments_en):
    """Augment prompt in the model's training format (LLM_TFT README §3).
    The README example also shows optional [MetaTFT: chung S] tier hints;
    those grades were not scraped, so the prompt omits the bracket."""
    st = en_state
    comp = st.get("comp") or {}
    if comp.get("name_en") and comp.get("members_en"):
        comp_txt = f"{comp['name_en']} ({', '.join(comp['members_en'])})"
    elif st.get("board"):
        comp_txt = ", ".join(u["name"] for u in st["board"])
    else:
        comp_txt = "chưa rõ"
    lines = [f"Vòng {st['stage']}. Đội hình đang theo: {comp_txt}.", "Lõi được chọn:"]
    for i, a in enumerate(augments_en, 1):
        desc = f": {a['desc_en']}" if a.get("desc_en") else ""
        lines.append(f"{i}) {a['name_en']}{desc}")
    lines.append('Chọn 1 lõi. Nghĩ ngắn rồi trả JSON: {"pick": 1|2|3}')
    return "\n".join(lines)


def build(state, server=None, ask=False, already_english=False, task="plan", augments_zh=None):
    """state: Chinese state dict (default) or English en_state dict (--en).
    task="plan": round plan (default). task="augment": pick 1 of 3 augments;
    augments_zh is a list of 3 Chinese augment names.
    Returns the result dict: state_en / prompt / translate_warnings /
    plan / plan_warnings / raw_response / error, plus task / pick /
    augments_en (augment task only)."""
    if already_english:
        en_state, warnings = state, []
    else:
        en_state, warnings = translate_state(state)
    if task == "augment":
        augments_en, aug_warnings = translate_augments(augments_zh)
        warnings = warnings + aug_warnings
        prompt = render_augment_prompt(en_state, augments_en)
        result = {"state_en": en_state, "prompt": prompt,
                  "translate_warnings": warnings, "plan": None,
                  "plan_warnings": [], "raw_response": None, "error": None,
                  "task": "augment", "pick": None, "augments_en": augments_en}
        if ask:
            plan, raw, err = ask_model(prompt, server=server or DEFAULT_SERVER)
            result["raw_response"] = raw
            if err:
                result["error"] = err
            elif isinstance(plan, dict):
                pick = plan.get("pick")
                if isinstance(pick, int) and 1 <= pick <= len(augments_en):
                    result["pick"] = pick
                    result["plan"] = {"pick": pick}
                else:
                    result["error"] = (f"pick không hợp lệ: {pick!r} "
                                       f"(cần 1..{len(augments_en)})")
            else:
                result["error"] = f"model không trả JSON object: {plan!r}"
        return result
    prompt = render_state(en_state)
    result = {"state_en": en_state, "prompt": prompt,
              "translate_warnings": warnings, "plan": None,
              "plan_warnings": [], "raw_response": None, "error": None,
              "task": "plan", "pick": None}
    if ask:
        plan, raw, err = ask_model(prompt, server=server or DEFAULT_SERVER)
        result["raw_response"] = raw
        if err:
            result["error"] = err
        else:
            result["plan"] = plan
            result["plan_warnings"] = validate_plan(plan, en_state)
    return result


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("state_file", help="state JSON (tên Trung, vd state_example.json; dùng --en nếu đã là tiếng Anh)")
    ap.add_argument("--en", action="store_true", help="state đã là en_state tiếng Anh, bỏ qua bước dịch")
    ap.add_argument("--task", choices=["plan", "augment"], default="plan",
                    help="plan: kế hoạch vòng đấu (mặc định); augment: chọn 1 trong 3 lõi (cần --augments)")
    ap.add_argument("--augments", help="file JSON chứa danh sách 3 tên lõi tiếng Trung (cho --task augment)")
    ap.add_argument("--ask", action="store_true", help="hỏi model qua llama-server rồi kiểm tra plan")
    ap.add_argument("--server", default=DEFAULT_SERVER)
    ap.add_argument("--json", action="store_true", help="in kết quả dạng JSON")
    ap.add_argument("--out", help="ghi kết quả JSON ra file")
    args = ap.parse_args()

    with open(args.state_file, encoding="utf-8") as f:
        state = json.load(f)
    augments_zh = None
    if args.task == "augment":
        if not args.augments:
            ap.error("--task augment cần --augments <file>")
        with open(args.augments, encoding="utf-8") as f:
            augments_zh = json.load(f)
    result = build(state, server=args.server, ask=args.ask, already_english=args.en,
                   task=args.task, augments_zh=augments_zh)

    if args.out:
        with open(args.out, "w", encoding="utf-8") as f:
            json.dump(result, f, ensure_ascii=False, indent=2)
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return

    print("===== STATE (đã dịch sang tiếng Anh) =====")
    print(result["prompt"])
    if result["translate_warnings"]:
        print("\n--- Cảnh báo khi dịch ---")
        for w in result["translate_warnings"]:
            print("  !", w)
    if args.ask:
        if result["error"]:
            print("\nMODEL LỖI:", result["error"])
            print("raw:", (result["raw_response"] or "")[:500])
            sys.exit(1)
        if args.task == "augment":
            pick = result["pick"]
            chosen = result["augments_en"][pick - 1] if pick else {}
            print(f"\n===== LÕI MODEL CHỌN: {pick} ({chosen.get('name_en', '?')}) =====")
            return
        print("\n===== PLAN MODEL TRẢ =====")
        print(json.dumps(result["plan"], ensure_ascii=False, indent=2))
        if result["plan_warnings"]:
            print("\n--- Kiểm tra plan với state thật ---")
            for w in result["plan_warnings"]:
                print("  !", w)
        else:
            print("\nPlan sạch: mua/bán/vào/ra/carry/front/đồ đều khớp với state thật.")


if __name__ == "__main__":
    main()
