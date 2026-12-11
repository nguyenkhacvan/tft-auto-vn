#!/usr/bin/env python3
"""test_gamestate.py — Python mirror of JinChanChanTool's GameStateReader (C#).

The C# reader runs on Windows (screenshots + PaddleOCR) and cannot run in
this sandbox. Its *parsing* logic — digit extraction, single/pair numbers,
range checks, the "not configured" 10x10 rule, and the state-JSON field
mapping — is pure and is re-implemented here 1:1. The OCR/screenshot part
is not tested here; on the PC, DumpDebugImages saves each captured region
so the user can verify what the OCR actually saw.

Run:  python3 test_gamestate.py
Exit code 0 = all assertions pass.
"""

import json
import re


def parse_digits(text):
    if not text:
        return ""
    return "".join(ch for ch in text if ch.isdigit())


def parse_single_int(text, min_v, max_v):
    digits = parse_digits(text)
    if not digits:
        return None
    try:
        value = int(digits)
    except ValueError:
        return None
    if value < min_v or value > max_v:
        return None
    return value


def parse_pair(text, min1, max1, min2, max2):
    if not text:
        return (None, None)
    parts = [p for p in re.split(r"\D+", text) if p]
    if len(parts) != 2:
        return (None, None)
    try:
        first, second = int(parts[0]), int(parts[1])
    except ValueError:
        return (None, None)
    if first < min1 or first > max1:
        return (None, None)
    if second < min2 or second > max2:
        return (None, None)
    return (first, second)


def is_configured(rect):
    # mirrors GameStateReader.IsConfigured: the shop rectangles' 10x10 sentinel
    return rect[2] > 10 or rect[3] > 10


def to_state_json(numbers):
    # mirrors GameStateReader.ToStateJson: only known fields appear
    fields = {}
    if numbers.get("gold") is not None:
        fields["gold"] = numbers["gold"]
    if numbers.get("level") is not None:
        fields["level"] = numbers["level"]
    if numbers.get("xp") is not None:
        fields["xp"] = numbers["xp"]
    if numbers.get("xp_max") is not None:
        fields["xp_max"] = numbers["xp_max"]
    if numbers.get("hp") is not None:
        fields["hp"] = numbers["hp"]
    if numbers.get("stage") is not None and numbers.get("round") is not None:
        fields["stage"] = f"{numbers['stage']}-{numbers['round']}"
    return json.dumps(fields, ensure_ascii=False)


def check(label, got, expected):
    assert got == expected, f"{label}: got {got!r}, expected {expected!r}"
    print(f"  ok: {label} -> {got!r}")


def main():
    print("== gold / level / hp (single int) ==")
    check("gold '44'", parse_single_int("44", 0, 999), 44)
    check("gold ' 44 ' with spaces", parse_single_int(" 44 ", 0, 999), 44)
    check("gold '44金' with suffix", parse_single_int("44金", 0, 999), 44)
    check("gold empty", parse_single_int("", 0, 999), None)
    check("gold letters only", parse_single_int("abc", 0, 999), None)
    check("gold '1,024' over range", parse_single_int("1,024", 0, 999), None)
    check("gold '0'", parse_single_int("0", 0, 999), 0)
    check("level 'Lv 7'", parse_single_int("Lv 7", 1, 11), 7)
    check("level '12' over range", parse_single_int("12", 1, 11), None)
    check("hp '100'", parse_single_int("100", 0, 100), 100)
    check("hp '101' over range", parse_single_int("101", 0, 100), None)
    check("hp '87%'", parse_single_int("87%", 0, 100), 87)

    print("== xp / stage (pair) ==")
    check("xp '24/32'", parse_pair("24/32", 0, 200, 1, 200), (24, 32))
    check("xp '24 32' space sep", parse_pair("24 32", 0, 200, 1, 200), (24, 32))
    check("xp '24' single number", parse_pair("24", 0, 200, 1, 200), (None, None))
    check("xp '0/2'", parse_pair("0/2", 0, 200, 1, 200), (0, 2))
    check("xp '24/0' bad max", parse_pair("24/0", 0, 200, 1, 200), (None, None))
    check("stage '3-2'", parse_pair("3-2", 1, 9, 1, 9), (3, 2))
    check("stage '4-3'", parse_pair("4-3", 1, 9, 1, 9), (4, 3))
    check("stage '3/2' slash", parse_pair("3/2", 1, 9, 1, 9), (3, 2))
    check("stage '10-2' stage out of range", parse_pair("10-2", 1, 9, 1, 9), (None, None))
    check("stage '' empty", parse_pair("", 1, 9, 1, 9), (None, None))
    check("stage '4-3-1' three numbers", parse_pair("4-3-1", 1, 9, 1, 9), (None, None))

    print("== configured rule (10x10 sentinel) ==")
    check("10x10 at 0,0 not configured", is_configured((0, 0, 10, 10)), False)
    check("gold default 65x30 configured", is_configured((1020, 880, 65, 30)), True)
    check("1x1 not configured", is_configured((0, 0, 1, 1)), False)

    print("== ToStateJson field mapping ==")
    full = {"gold": 44, "level": 7, "xp": 24, "xp_max": 32,
            "hp": 87, "stage": 4, "round": 3}
    # 'round' folds into 'stage': "4-3" — it must NOT appear as its own key
    check("full numbers", json.loads(to_state_json(full)),
          {"gold": 44, "level": 7, "xp": 24, "xp_max": 32, "hp": 87, "stage": "4-3"})
    partial = {"gold": 44, "level": None, "xp": None, "xp_max": None,
               "hp": 87, "stage": 4, "round": None}
    check("partial: only known fields", json.loads(to_state_json(partial)),
          {"gold": 44, "hp": 87})
    check("empty numbers", json.loads(to_state_json({})), {})

    print("ALL GAMESTATE PARSING TESTS PASSED")


if __name__ == "__main__":
    main()
