#!/usr/bin/env python3
"""test_roundloop.py — Python mirror of JinChanChanTool's RoundLoopService (C#).

The C# loop runs on Windows (OCR + mouse + subprocess). Its *decision*
logic — shop-change detection, cycle gating, and state assembly — is pure
and is re-implemented here 1:1. The subprocess/mouse/OCR parts are not
tested here; the state_builder --en path they call was already verified
end-to-end (prompt identical, 7/7 plan fields identical).

Run:  python3 test_roundloop.py
Exit code 0 = all assertions pass.

Logic contract (must match Services/RoundLoopService.cs):
  - poll every N seconds; shop must be seen IDENTICAL twice in a row to count
    as stable; a stable shop that was already executed never re-triggers;
    two cycle starts must be >= MinCycleGapSeconds apart.
  - a cycle is skipped (not executed, not marked) when any of gold / level /
    hp / stage / round is missing; the same skip reason is logged once.
  - state assembly: executor model is the base; numbers override gold /
    level / hp / stage / board_max (board_max = level); xp/xp_max only when
    present; shop is rebuilt from fresh OCR (empty or untranslatable slots
    skipped); comp comes from the current lineup.
  - roll cap (default 3 per round, 0 = unlimited): the counter resets when
    the "stage-round" key changes; a plan with action "roll" at the cap is
    rewritten to "save" (buy/sell/in/out/items/front still run); only a real
    roll counts (executor Rolled=True and not DryRun); a roll the executor
    skipped (not enough gold) does not count.
"""

import json

# small stand-in maps (real files have 93 champions; the logic is identical)
ZH_TO_EN = {"妮蔻": "Neeko", "艾克": "Ekko", "斯维因": "Swain",
            "永恩": "Yone", "奇亚娜": "Qiyana", "凯隐": "Kayn"}
COST = {"Neeko": 1, "Ekko": 2, "Swain": 3, "Yone": 4, "Qiyana": 2, "Kayn": 4}


class ShopWatcher:
    """Mirrors RoundLoopService.PollOnceAsync (without I/O)."""

    def __init__(self, min_gap_seconds=15):
        self.min_gap = min_gap_seconds
        self.last_seen_key = ""
        self.seen_count = 0
        self.last_executed_key = ""
        self.last_cycle_start = None  # seconds since start, None = never
        self.cycles_started = []  # (time, shop_key) for assertions

    def poll(self, shop_zh, now):
        """Returns True when a cycle should start. shop_zh: list of 5 zh names."""
        if not any(n.strip() for n in shop_zh):
            self.last_seen_key = ""
            self.seen_count = 0
            return False
        key = "|".join(shop_zh)
        if key == self.last_seen_key:
            self.seen_count += 1
        else:
            self.last_seen_key = key
            self.seen_count = 1
        if self.seen_count < 2:
            return False
        if key == self.last_executed_key:
            return False
        if (self.last_cycle_start is not None
                and now - self.last_cycle_start < self.min_gap):
            return False
        self.last_cycle_start = now
        self.cycles_started.append((now, key))
        return True

    def mark_executed(self, shop_zh):
        self.last_executed_key = "|".join(shop_zh)


def assemble_state(executor_model, numbers, shop_zh, lineup_name, lineup_members_zh):
    """Mirrors RoundLoopService.RunCycleAsync steps 1-2.
    Returns (state_dict, skipped_reason or None)."""
    required = ("gold", "level", "hp", "stage", "round")
    if any(numbers.get(k) is None for k in required):
        return None, "数字没读全（金币/等级/血量/回合缺了），等下一轮。"
    state = json.loads(json.dumps(executor_model))  # deep copy
    state["gold"] = numbers["gold"]
    state["level"] = numbers["level"]
    state["hp"] = numbers["hp"]
    state["stage"] = f"{numbers['stage']}-{numbers['round']}"
    state["board_max"] = numbers["level"]
    if numbers.get("xp") is not None:
        state["xp"] = numbers["xp"]
    if numbers.get("xp_max") is not None:
        state["xp_max"] = numbers["xp_max"]
    shop = []
    for zh in shop_zh:
        if not zh.strip():
            continue
        en = ZH_TO_EN.get(zh)
        if en is None:
            continue
        shop.append({"name": en, "cost": COST[en]})
    state["shop"] = shop
    members = [ZH_TO_EN[zh] for zh in lineup_members_zh if zh in ZH_TO_EN]
    state["comp"] = {"name_en": lineup_name, "members_en": members}
    return state, None


class RollCap:
    """Mirrors the per-round roll limit in RoundLoopService.RunCycleAsync."""

    def __init__(self, max_rolls_per_round=3):
        self.max_rolls = max_rolls_per_round
        self.current_round_key = ""
        self.rolls_this_round = 0

    def on_round(self, stage, round_no):
        key = f"{stage}-{round_no}"
        if key != self.current_round_key:
            self.current_round_key = key
            self.rolls_this_round = 0

    def cap_reached(self):
        return self.max_rolls > 0 and self.rolls_this_round >= self.max_rolls

    def rewrite_action(self, action):
        """Model says roll but the cap is reached -> save, rest untouched."""
        if action == "roll" and self.cap_reached():
            return "save"
        return action

    def record_roll(self, rolled, dry_run):
        """Only a real roll counts: executor Rolled=True and not DryRun."""
        if rolled and not dry_run:
            self.rolls_this_round += 1


def check(label, got, expected):
    assert got == expected, f"{label}: got {got!r}, expected {expected!r}"
    print(f"  ok: {label}")


def main():
    print("== shop watcher: stability + executed key + min gap ==")
    w = ShopWatcher(min_gap_seconds=15)
    shop_a = ["妮蔻", "艾克", "斯维因", "", ""]
    shop_b = ["奇亚娜", "凯隐", "", "", ""]
    empty = ["", "", "", "", ""]
    check("empty shop never triggers", w.poll(empty, 0), False)
    check("first sight of A: not stable yet", w.poll(shop_a, 5), False)
    check("second sight of A: cycle starts", w.poll(shop_a, 10), True)
    w.mark_executed(shop_a)
    check("same shop again: no re-trigger", w.poll(shop_a, 15), False)
    check("same shop again: still no re-trigger", w.poll(shop_a, 20), False)
    check("new shop B first sight", w.poll(shop_b, 22), False)
    check("B second sight but gap 14s < 15s from last cycle: blocked",
          w.poll(shop_b, 24), False)
    check("B third sight, gap now 16s: cycle starts", w.poll(shop_b, 26), True)
    w.mark_executed(shop_b)
    check("A comes back after B: first sight", w.poll(shop_a, 30), False)
    check("A second sight but gap 9s < 15s: blocked", w.poll(shop_a, 35), False)
    check("A third sight, gap 16s: cycle starts again", w.poll(shop_a, 42), True)
    check("cycles started", w.cycles_started,
          [(10, "|".join(shop_a)), (26, "|".join(shop_b)), (42, "|".join(shop_a))])

    print("== cycle gating: missing numbers ==")
    executor_model = {"stage": "4-2", "level": 6, "gold": 10, "hp": 100,
                      "board_max": 6, "board": [{"name": "Ekko", "stars": 2, "items": []}],
                      "bench": [], "waiting_items": [], "shop": []}
    numbers_full = {"gold": 44, "level": 7, "xp": 24, "xp_max": 32,
                    "hp": 87, "stage": 4, "round": 3}
    for missing in ("gold", "level", "hp", "stage", "round"):
        n = dict(numbers_full)
        n[missing] = None
        state, reason = assemble_state(executor_model, n, shop_a, "test", [])
        check(f"missing {missing} -> skipped", (state, reason is not None), (None, True))

    print("== state assembly ==")
    state, reason = assemble_state(executor_model, numbers_full, shop_a,
                                   "Renegade Qiyana", ["奇亚娜", "艾克", "未知名字"])
    check("no skip reason", reason, None)
    check("numbers override model", (state["gold"], state["level"], state["hp"],
                                     state["stage"], state["board_max"]),
          (44, 7, 87, "4-3", 7))
    check("xp kept", (state["xp"], state["xp_max"]), (24, 32))
    check("board kept from executor model",
          state["board"], [{"name": "Ekko", "stars": 2, "items": []}])
    check("shop rebuilt fresh, empty slots dropped", state["shop"],
          [{"name": "Neeko", "cost": 1}, {"name": "Ekko", "cost": 2},
           {"name": "Swain", "cost": 3}])
    check("comp members translated, unknown dropped", state["comp"],
          {"name_en": "Renegade Qiyana", "members_en": ["Qiyana", "Ekko"]})
    n2 = dict(numbers_full)
    del n2["xp"]
    del n2["xp_max"]
    state2, _ = assemble_state(executor_model, n2, shop_a, "x", [])
    check("xp absent when not read", ("xp" in state2, "xp_max" in state2), (False, False))

    print("== roll cap: per-round limit ==")
    cap = RollCap(max_rolls_per_round=3)
    cap.on_round(4, 3)
    check("roll allowed under cap", cap.rewrite_action("roll"), "roll")
    check("save untouched", cap.rewrite_action("save"), "save")
    check("level untouched", cap.rewrite_action("level"), "level")
    cap.record_roll(rolled=True, dry_run=False)
    cap.record_roll(rolled=True, dry_run=False)
    check("2 real rolls counted", cap.rolls_this_round, 2)
    check("still allowed at 2/3", cap.rewrite_action("roll"), "roll")
    cap.record_roll(rolled=True, dry_run=False)
    check("3 real rolls counted", cap.rolls_this_round, 3)
    check("roll at cap rewritten to save", cap.rewrite_action("roll"), "save")
    check("save still untouched at cap", cap.rewrite_action("save"), "save")
    check("level still untouched at cap", cap.rewrite_action("level"), "level")
    check("same round: counter stays", cap.rolls_this_round, 3)
    cap.on_round(4, 3)
    check("same round key: no reset", cap.rolls_this_round, 3)
    cap.on_round(4, 4)
    check("round changed: counter reset", cap.rolls_this_round, 0)
    check("roll allowed again in new round", cap.rewrite_action("roll"), "roll")
    cap.on_round(5, 1)
    cap.record_roll(rolled=True, dry_run=True)
    check("DryRun roll not counted", cap.rolls_this_round, 0)
    cap.record_roll(rolled=False, dry_run=False)
    check("skipped roll (not enough gold) not counted", cap.rolls_this_round, 0)
    cap.record_roll(rolled=True, dry_run=False)
    check("real roll after those counted once", cap.rolls_this_round, 1)
    free = RollCap(max_rolls_per_round=0)
    free.on_round(4, 3)
    for _ in range(10):
        free.record_roll(rolled=True, dry_run=False)
    check("cap 0 = unlimited, roll never rewritten",
          free.rewrite_action("roll"), "roll")
    check("cap 0 still counts for the log", free.rolls_this_round, 10)

    print("ALL ROUND LOOP TESTS PASSED")


if __name__ == "__main__":
    main()
