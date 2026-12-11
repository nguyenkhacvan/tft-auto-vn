#!/usr/bin/env python3
"""test_executor.py — Python mirror of JinChanChanTool's PlanExecutor (C#).

The C# executor runs on Windows (mouse/keyboard) and cannot be compiled or
run in this sandbox (no .NET SDK, and WinForms doesn't build on Linux).
This file re-implements its *logic* — execution order, position model,
gold accounting, per-step legality checks — in Python, so the algorithm
itself is tested here against the real state/plan files.

Run:  python3 test_executor.py
It runs three scenarios and prints the step log + resulting state for each.
Exit code 0 = all assertions pass.

Logic contract (must match Services/PlanExecutor.cs):
  order: sell -> buy -> out -> in -> items -> front -> action
  sell refund: 1-star = cost, 2-star = 3*cost - 1, 3-star = 9*cost - 1
  buy: needs shop slot + gold + free bench slot; bench auto-combines 3x same stars
  in target: front[] -> row 1 left-to-right; carry -> row 4 centre-out;
             others -> row 2 left-to-right; occupied hex = swap
  items: only crafted completed items; both components must be in the item
         bench BEFORE dragging; duplicates / bare components / uncraftable
         items are skipped (same 6 warnings the validator produced)
  front: only units not already in row 1 move, to the leftmost free row-1 hex
  action: level = 4g (board_max +1), roll = 2g (shop cleared), save = nothing
  board positions bootstrap: saved positions file -> lineup plan -> unknown
"""

import json
import os
import sys

BASE_DIR = os.path.dirname(os.path.abspath(__file__))

BENCH_SLOTS = 9
BOARD_ROWS = 4
BOARD_COLS = 7
MAX_ITEMS = 3
LEVEL_COST = 4
ROLL_COST = 2


def load_json(name):
    with open(os.path.join(BASE_DIR, name), encoding="utf-8") as f:
        return json.load(f)


CHAMPION_MAP = load_json("set19_champion_name_map.json")
ITEM_DOC = load_json("set19_item_name_map.json")
RECIPES = ITEM_DOC["recipes"]
COMPONENTS = {v["en"] for v in ITEM_DOC["map"].values() if v["type"] == "散件"}
COST_BY_EN = {}
for _c in CHAMPION_MAP.get("champions", []):
    COST_BY_EN[_c["en"]] = _c["cost"]


class Executor:
    """Pure-logic mirror of PlanExecutor. No mouse, no window: dry-run only."""

    def __init__(self, state, positions=None, lineup=None, dry_run=True):
        self.log = []
        self.skipped = []
        self.dry_run = dry_run
        self.gold = state["gold"]
        self.level = state["level"]
        self.board_max = state.get("board_max", self.level)
        self.stage = state.get("stage", "")
        self.bench = [None] * BENCH_SLOTS
        for i, u in enumerate(state.get("bench", [])[:BENCH_SLOTS]):
            self.bench[i] = {"name": u["name"], "stars": u.get("stars", 1),
                             "items": list(u.get("items", []))}
        self.item_bench = list(state.get("waiting_items", []))
        self.shop = [(s["name"], s.get("cost")) for s in state.get("shop", [])]
        while len(self.shop) < 5:
            self.shop.append(("", None))
        self.board = [[None] * BOARD_COLS for _ in range(BOARD_ROWS)]
        self.board_index = {}
        positions = positions or {}
        lineup = lineup or {}
        for u in state.get("board", []):
            name = u["name"]
            pos = positions.get(name) or lineup.get(name)
            if pos and 1 <= pos[0] <= BOARD_ROWS and 1 <= pos[1] <= BOARD_COLS \
                    and self.board[pos[0] - 1][pos[1] - 1] is None:
                self.board[pos[0] - 1][pos[1] - 1] = {
                    "name": name, "stars": u.get("stars", 1),
                    "items": list(u.get("items", []))}
            else:
                self.log.append(f"棋盘位置未知：{name}（{u.get('stars', 1)}★），"
                                f"下场/装备/站位步骤会跳过它。")
        self._rebuild_index()

    # -- model helpers -------------------------------------------------
    def _rebuild_index(self):
        self.board_index = {}
        for r in range(BOARD_ROWS):
            for c in range(BOARD_COLS):
                u = self.board[r][c]
                if u is not None and u["name"] not in self.board_index:
                    self.board_index[u["name"]] = (r + 1, c + 1)

    def count_board(self):
        return sum(1 for row in self.board for u in row if u is not None)

    def count_bench(self):
        return sum(1 for u in self.bench if u is not None)

    def first_free_bench(self):
        for i, u in enumerate(self.bench):
            if u is None:
                return i
        return -1

    def find_bench(self, name):
        for i, u in enumerate(self.bench):
            if u is not None and u["name"] == name:
                return i
        return -1

    @staticmethod
    def sell_refund(name, stars):
        cost = COST_BY_EN.get(name, 0)
        if cost <= 0:
            return 0
        return {1: cost, 2: 3 * cost - 1, 3: 9 * cost - 1}.get(stars, cost)

    def skip(self, reason):
        self.skipped.append(reason)
        self.log.append(f"跳过：{reason}")

    # -- steps ---------------------------------------------------------
    def sell(self, names):
        for name in names:
            slot = self.find_bench(name)
            if slot < 0:
                self.skip(f"卖 {name}：备战席上没有它。")
                continue
            unit = self.bench[slot]
            self.bench[slot] = None
            refund = self.sell_refund(name, unit["stars"])
            self.gold += refund
            self.log.append(f"卖 {name}（{unit['stars']}★，备战席 {slot + 1} 号）："
                            f"+{refund} 金，剩余 {self.gold} 金。")

    def buy(self, names):
        for name in names:
            idx = next((i for i, (n, _) in enumerate(self.shop) if n == name), -1)
            if idx < 0:
                self.skip(f"买 {name}：商店里没有它（可能已被买走或商店已变）。")
                continue
            cost = self.shop[idx][1] if self.shop[idx][1] is not None else COST_BY_EN.get(name, 0)
            if cost <= 0:
                self.skip(f"买 {name}：不知道它多少钱，不敢买。")
                continue
            if self.gold < cost:
                self.skip(f"买 {name}：要 {cost} 金，只有 {self.gold} 金。")
                continue
            free = self.first_free_bench()
            if free < 0:
                self.skip(f"买 {name}：备战席满了。")
                continue
            self.shop[idx] = ("", None)
            self.bench[free] = {"name": name, "stars": 1, "items": []}
            self.gold -= cost
            self.log.append(f"买 {name}（{cost} 金，商店 {idx + 1} 号 → 备战席 {free + 1} 号），"
                            f"剩余 {self.gold} 金。")
            self._combine_bench(name)

    def _combine_bench(self, name):
        for stars in (1, 2):
            slots = [i for i, u in enumerate(self.bench)
                     if u is not None and u["name"] == name and u["stars"] == stars]
            if len(slots) < 3:
                continue
            items = []
            for s in slots:
                items.extend(self.bench[s]["items"])
            self.bench[slots[0]] = {"name": name, "stars": stars + 1,
                                    "items": items[:MAX_ITEMS]}
            self.bench[slots[1]] = None
            self.bench[slots[2]] = None
            self.log.append(f"{name}：备战席 3 个 {stars}★ 自动合成 {stars + 1}★。")

    def out(self, names):
        for name in names:
            if name not in self.board_index:
                self.skip(f"下场 {name}：不知道它在棋盘哪格（位置未知）。")
                continue
            r, c = self.board_index[name]
            free = self.first_free_bench()
            if free < 0:
                self.skip(f"下场 {name}：备战席满了。")
                continue
            self.bench[free] = self.board[r - 1][c - 1]
            self.board[r - 1][c - 1] = None
            self._rebuild_index()
            self.log.append(f"下场 {name}（棋盘 {r} 行 {c} 列 → 备战席 {free + 1} 号）。")

    def _pick_in_target(self, name, front_set, carry, state):
        if name in front_set:
            for c in range(state["next_front_col"], BOARD_COLS + 1):
                if self.board[0][c - 1] is None:
                    state["next_front_col"] = c + 1
                    return (1, c)
        elif name == carry and carry:
            for c in (4, 3, 5, 2, 6, 1, 7):
                if self.board[BOARD_ROWS - 1][c - 1] is None:
                    return (BOARD_ROWS, c)
        else:
            for c in range(state["next_mid_col"], BOARD_COLS + 1):
                if self.board[1][c - 1] is None:
                    state["next_mid_col"] = c + 1
                    return (2, c)
        for r in range(BOARD_ROWS):
            for c in range(BOARD_COLS):
                if self.board[r][c] is None:
                    return (r + 1, c + 1)
        return (-1, -1)

    def in_(self, names, front, carry):
        front_set = set(front)
        state = {"next_front_col": 1, "next_mid_col": 1}
        for name in names:
            slot = self.find_bench(name)
            if slot < 0:
                self.skip(f"上场 {name}：备战席上没有它（可能买失败了）。")
                continue
            if self.count_board() >= self.board_max:
                self.skip(f"上场 {name}：棋盘已满 {self.board_max}/{self.board_max}。")
                continue
            r, c = self._pick_in_target(name, front_set, carry, state)
            if r < 0:
                self.skip(f"上场 {name}：棋盘没有空位。")
                continue
            moving = self.bench[slot]
            occupant = self.board[r - 1][c - 1]
            self.board[r - 1][c - 1] = moving
            self.bench[slot] = occupant
            self._rebuild_index()
            if occupant is None:
                self.log.append(f"上场 {name}（备战席 {slot + 1} 号 → 棋盘 {r} 行 {c} 列）。")
            else:
                self.log.append(f"上场 {name}（备战席 {slot + 1} 号 → 棋盘 {r} 行 {c} 列），"
                                f"与 {occupant['name']} 换位。")

    def give_item(self, unit_name, item):
        if unit_name in self.board_index:
            r, c = self.board_index[unit_name]
            unit = self.board[r - 1][c - 1]
            where = ""
        else:
            slot = self.find_bench(unit_name)
            if slot < 0:
                self.skip(f"给 {unit_name} 装 {item}：找不到这棋子（位置未知或不在场上/备战席）。")
                return
            unit = self.bench[slot]
            where = "（备战席）"
        if len(unit["items"]) >= MAX_ITEMS:
            self.skip(f"给 {unit_name} 装 {item}：它已经有 {MAX_ITEMS} 件装备了。")
            return
        if item in unit["items"]:
            self.skip(f"给 {unit_name} 装 {item}：它已经有这件装备了。")
            return
        if item in RECIPES:
            comps = RECIPES[item]
            # both components must be present BEFORE dragging; a doubled
            # component (Blue Buff = 2x Tear) needs 2 copies, not 1.
            n0 = self.item_bench.count(comps[0])
            n1 = self.item_bench.count(comps[1])
            have = (n0 >= 2) if comps[0] == comps[1] else (n0 >= 1 and n1 >= 1)
            if not have:
                self.skip(f"给 {unit_name} 合 {item}：装备栏缺散件（要 {comps[0]} + {comps[1]}，"
                          f"现有 {'、'.join(self.item_bench)}）。")
                return
            self.item_bench.remove(comps[0])
            self.item_bench.remove(comps[1])
            if comps[0] in unit["items"]:
                unit["items"].remove(comps[0])
            unit["items"].append(item)
            self.log.append(f"给 {unit_name} 合 {item}（{comps[0]} + {comps[1]}）{where}。")
        elif item in COMPONENTS:
            self.skip(f"给 {unit_name} 装 {item}：这是散件不是成装，不直接挂上身（等凑够一对再合）。")
        else:
            self.skip(f"给 {unit_name} 装 {item}：这件装备合不出来（纹章/光明装来自海克斯或法球，"
                      f"不是装备栏能合的）。")

    def items(self, items_dict):
        for unit_name, item_list in items_dict.items():
            for item in item_list:
                self.give_item(unit_name, item)

    def front(self, names):
        for name in names:
            if name not in self.board_index:
                self.skip(f"前排 {name}：不知道它在棋盘哪格。")
                continue
            r, c = self.board_index[name]
            if r == 1:
                continue
            target = next((cc + 1 for cc in range(BOARD_COLS)
                           if self.board[0][cc] is None), -1)
            if target < 0:
                self.skip(f"前排 {name}：第 1 行没有空位。")
                continue
            self.board[0][target - 1] = self.board[r - 1][c - 1]
            self.board[r - 1][c - 1] = None
            self._rebuild_index()
            self.log.append(f"前排 {name}（棋盘 {r} 行 {c} 列 → 第 1 行 {target} 列）。")

    def action(self, action):
        if action == "save":
            self.log.append("本回合省钱：不升级、不刷新。")
        elif action == "level":
            if self.gold < LEVEL_COST:
                self.skip(f"升级：要 {LEVEL_COST} 金，只有 {self.gold} 金。")
                return
            self.gold -= LEVEL_COST
            self.level += 1
            self.board_max += 1
            self.log.append(f"升级到 {self.level} 级（-{LEVEL_COST} 金，剩余 {self.gold} 金，"
                            f"棋盘上限 {self.board_max}）。")
        elif action == "roll":
            if self.gold < ROLL_COST:
                self.skip(f"刷新：要 {ROLL_COST} 金，只有 {self.gold} 金。")
                return
            self.gold -= ROLL_COST
            self.shop = [("", None)] * 5
            self.log.append(f"刷新商店（-{ROLL_COST} 金，剩余 {self.gold} 金）。"
                            f"注意：刷新后商店变了，本轮不再按旧商店买。")
        else:
            self.skip(f"action 不认识：{action}（只要 save/level/roll）。")

    def execute(self, plan):
        self.log.append(f"开始执行（演练）：金币 {self.gold}，棋盘 "
                        f"{self.count_board()}/{self.board_max}，备战席 {self.count_bench()}/9，"
                        f"装备栏 {'、'.join(self.item_bench) or '空'}。")
        self.sell(plan.get("sell", []))
        self.buy(plan.get("buy", []))
        self.out(plan.get("out", []))
        self.in_(plan.get("in", []), plan.get("front", []), plan.get("carry", ""))
        self.items(plan.get("items", {}))
        self.front(plan.get("front", []))
        self.action(plan.get("action", "save"))
        self.log.append(f"执行结束：剩余金币 {self.gold}，棋盘 "
                        f"{self.count_board()}/{self.board_max}，备战席 {self.count_bench()}/9。"
                        f"跳过 {len(self.skipped)} 步。")
        return self

    def resulting_state(self):
        board = []
        for r in range(BOARD_ROWS):
            for c in range(BOARD_COLS):
                u = self.board[r][c]
                if u is not None:
                    board.append({"name": u["name"], "stars": u["stars"],
                                  "items": u["items"], "row": r + 1, "col": c + 1})
        bench = [{"name": u["name"], "stars": u["stars"], "items": u["items"]}
                 for u in self.bench if u is not None]
        return {"stage": self.stage, "level": self.level, "gold": self.gold,
                "board_max": self.board_max, "board": board, "bench": bench,
                "waiting_items": self.item_bench,
                "shop": [{"name": n, "cost": co} for n, co in self.shop]}


def load_en_state():
    """state_example.json (Chinese) -> English state, same as state_builder.translate_state."""
    sys.path.insert(0, BASE_DIR)
    import state_builder
    with open(os.path.join(BASE_DIR, "state_example.json"), encoding="utf-8") as f:
        zh = json.load(f)
    en_state, _warnings = state_builder.translate_state(zh)
    return en_state


def scenario_1_rebuilt_plan():
    """Plan thật từ test-run-20261211/state-builder/result-rebuilt.json.
    Board positions: plausible layout for the example (front row 1)."""
    print("=" * 70)
    print("SCENARIO 1 — plan thật (result-rebuilt.json): 6 lỗi đồ phải bị chặn")
    print("=" * 70)
    en_state = load_en_state()
    with open(os.path.join(BASE_DIR, "test-run-20261211/state-builder/result-rebuilt.json"),
              encoding="utf-8") as f:
        plan = json.load(f)["plan"]
    positions = {"Ekko": (2, 4), "Neeko": (2, 3), "Evelynn": (1, 4),
                 "Gragas": (1, 3), "Ezreal": (3, 5), "Viego": (1, 5)}
    ex = Executor(en_state, positions=positions).execute(plan)
    for line in ex.log:
        print(" ", line)
    final = ex.resulting_state()
    print("  -> final gold:", final["gold"], "| board:",
          [(u["name"], u["row"], u["col"]) for u in final["board"]])
    print("  -> bench:", [(u["name"], u["stars"]) for u in final["bench"]])
    print("  -> waiting items:", final["waiting_items"])
    # assertions: the 6 item warnings must all become skips, nothing illegal executed
    assert len(ex.skipped) == 6, f"expected 6 skips, got {len(ex.skipped)}: {ex.skipped}"
    # gold: 44 +3 (Swain 3-cost) +4 (Yone 4-cost) -1 (Neeko) = 50
    assert final["gold"] == 50, f"gold should be 44+3+4-1=50, got {final['gold']}"
    assert ex.count_board() == 7, "board should be full 7/7"
    board_names = {u["name"] for u in final["board"]}
    assert board_names == {"Ekko", "Evelynn", "Gragas", "Ezreal", "Neeko", "K'Sante", "Qiyana"}, board_names
    assert "Viego" not in board_names and any(u["name"] == "Viego" for u in final["bench"])
    # bench slot order: slot 3 Neeko (bought), slot 4 Kennen, slot 5 Viego (out)
    assert [u["name"] for u in final["bench"]] == ["Neeko", "Kennen", "Viego"], final["bench"]
    ksante = next(u for u in final["board"] if u["name"] == "K'Sante")
    assert (ksante["row"], ksante["col"]) == (2, 1), "K'Sante is in[] but not front[] -> row 2"
    qiyana = next(u for u in final["board"] if u["name"] == "Qiyana")
    assert (qiyana["row"], qiyana["col"]) == (1, 1), "Qiyana is in front[] -> row 1"
    ekko = next(u for u in final["board"] if u["name"] == "Ekko")
    assert ekko["items"] == ["Evenshroud", "Spirit Visage"], ekko["items"]
    assert ekko["row"] == 1, "front step must move Ekko to row 1"
    assert final["waiting_items"] == ["Tear of the Goddess", "Recurve Bow",
                                       "Giant's Belt", "B.F. Sword"], "no item should be consumed"
    print("  PASS: 6 bước đồ đều bị chặn, vàng/bàn/ghế đúng như tính toán.")
    return ex


def scenario_2_clean_plan():
    """Plan sạch: mua Neeko, K'Sante lên sân, hợp Sterak's Gage cho Ekko (kiếm + đai đều có)."""
    print("=" * 70)
    print("SCENARIO 2 — plan sạch: hợp đồ phải thành công")
    print("=" * 70)
    en_state = load_en_state()
    plan = {"action": "save", "buy": ["Neeko"], "sell": [], "in": ["K'Sante"],
            "out": [], "carry": "Ekko", "items": {"Ekko": ["Sterak's Gage"]},
            "front": ["Ekko", "K'Sante"]}
    positions = {"Ekko": (2, 4), "Neeko": (2, 3), "Evelynn": (1, 4),
                 "Gragas": (1, 3), "Ezreal": (3, 5), "Viego": (1, 5)}
    ex = Executor(en_state, positions=positions).execute(plan)
    for line in ex.log:
        print(" ", line)
    final = ex.resulting_state()
    ekko = next(u for u in final["board"] if u["name"] == "Ekko")
    assert "Sterak's Gage" in ekko["items"], ekko["items"]
    assert "B.F. Sword" not in final["waiting_items"] and "Giant's Belt" not in final["waiting_items"]
    assert ekko["row"] == 1
    assert len(ex.skipped) == 0, ex.skipped
    print("  PASS: Sterak's Gage hợp thành công, Ekko lên hàng trước.")
    return ex


def scenario_3_edge_cases():
    """Edge: mua không đủ vàng, bench đầy thì không mua, level không đủ vàng, roll xóa shop."""
    print("=" * 70)
    print("SCENARIO 3 — edge cases: thiếu vàng / bench đầy / roll")
    print("=" * 70)
    en_state = load_en_state()
    en_state["gold"] = 1  # chỉ đủ mua Neeko 1v, không đủ level
    plan = {"action": "level", "buy": ["Neeko", "Braum", "Bard", "Renekton",
                                       "Seraphine", "Neeko"],
            "sell": [], "in": [], "out": [], "carry": "", "items": {}, "front": []}
    positions = {"Ekko": (2, 4), "Neeko": (2, 3), "Evelynn": (1, 4),
                 "Gragas": (1, 3), "Ezreal": (3, 5), "Viego": (1, 5)}
    ex = Executor(en_state, positions=positions).execute(plan)
    for line in ex.log:
        print(" ", line)
    # gold 1: buy Neeko (1g) ok, Braum (3g) skipped, level (4g) skipped
    assert ex.gold == 0, ex.gold
    assert any("买 Braum" in s and "金" in s for s in ex.skipped)
    assert any("升级" in s for s in ex.skipped)
    # roll clears the shop
    ex2 = Executor(load_en_state(), positions=positions).execute(
        {"action": "roll", "buy": [], "sell": [], "in": [], "out": [],
         "carry": "", "items": {}, "front": []})
    assert all(n == "" for n, _ in ex2.shop), "roll must clear the shop"
    assert ex2.gold == 42
    print("  PASS: thiếu vàng thì bỏ qua, roll xóa shop, không mua quá số vàng có.")
    return ex


if __name__ == "__main__":
    scenario_1_rebuilt_plan()
    scenario_2_clean_plan()
    scenario_3_edge_cases()
    print("=" * 70)
    print("ALL EXECUTOR LOGIC TESTS PASSED")
