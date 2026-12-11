#!/usr/bin/env python3
"""test_augment.py — Python mirror of the C# augment support.

Mirrors:
  * GameStateReader.CleanAugmentName (punctuation normalisation)
  * GameStateReader.ReadAugmentNamesAsync (map validation, known count)
  * RoundLoopService.TryAugmentAsync (stage gate 2-1/3-2/4-2, once per
    stage, reset on stage 1, require 3/3 names and 3/3 known)
  * RoundLoopService.RunAugmentCycleAsync (pick 1..3 validation,
    _lastAugmentStage marking)
  * state_builder.render_augment_prompt (README format)

The live model call is NOT mirrored here; it was tested separately with
state_builder.py --task augment --ask (README example trio -> pick 3,
Cognitive Overload, no error).

Run:  python3 test_augment.py
"""

import json
import os
import re
import sys

BASE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, BASE)
import state_builder  # noqa: E402

AUGMENT_STAGES = {"2-1", "3-2", "4-2"}


def clean_augment_name(raw):
    """Mirror of GameStateReader.CleanAugmentName."""
    if not raw or not raw.strip():
        return ""
    out = []
    for c in raw:
        if c in ":：":
            out.append("：")
        elif c in "!！":
            out.append("！")
        elif c == "Ⅱ":
            out.append("II")
        elif c == "Ⅲ":
            out.append("III")
        elif c == "Ⅰ":
            out.append("I")
        elif ("\u4e00" <= c <= "\u9fff") or c.isalnum() or c in "+·-/":
            out.append(c)
    return "".join(out).strip()


def read_augment_names(raw_texts, known_names):
    """Mirror of ReadAugmentNamesAsync: cleaned names + known count."""
    names, known = [None, None, None], 0
    for i, raw in enumerate(raw_texts):
        cleaned = clean_augment_name(raw or "")
        if not cleaned:
            continue
        names[i] = cleaned
        if cleaned in known_names:
            known += 1
    return names, known


class AugmentGate:
    """Mirror of TryAugmentAsync's stage gate + once-per-stage guard."""

    def __init__(self):
        self.last_augment_stage = ""

    def should_try(self, stage_key):
        stage = stage_key.split("-")[0]
        if stage == "1":
            self.last_augment_stage = ""
        if stage_key == self.last_augment_stage:
            return False
        return stage_key in AUGMENT_STAGES

    def mark_picked(self, stage_key):
        self.last_augment_stage = stage_key


def run_tests():
    failures = []

    def check(name, cond, extra=""):
        print(("ok: " if cond else "FAIL: ") + name + (f" ({extra})" if extra and not cond else ""))
        if not cond:
            failures.append(name)

    amap = state_builder.AUGMENT_MAP
    known = set(amap)

    # 1. CleanAugmentName
    check("clean ASCII colon -> full-width", clean_augment_name("棱彩巡演:K/DA") == "棱彩巡演：K/DA")
    check("clean ASCII ! -> full-width", clean_augment_name("D个痛快!") == "D个痛快！")
    check("clean strips spaces/OCR junk", clean_augment_name(" 值得等待 ") == "值得等待")
    check("clean keeps +/II", clean_augment_name("值得等待 II+") == "值得等待II+")
    check("clean roman numerals", clean_augment_name("潘朵拉的装备Ⅱ") == "潘朵拉的装备II")

    # 2. read_augment_names: 3/3 known
    names, k = read_augment_names(["D个痛快！", "变形重组器", "认知过载"], known)
    check("3/3 names read", names == ["D个痛快！", "变形重组器", "认知过载"], str(names))
    check("3/3 known", k == 3, str(k))
    # one unknown name (spaces are stripped by the cleaner)
    names, k = read_augment_names(["D个痛快！", "变形重组器", "不存在的 lõi xyz"], known)
    check("unknown name kept as text", names[2] == "不存在的lõixyz", str(names))
    check("known count 2/3", k == 2, str(k))
    # empty OCR slot
    names, k = read_augment_names(["D个痛快！", "", "认知过载"], known)
    check("empty slot -> None", names[1] is None and k == 2, str(names))

    # 3. stage gate
    gate = AugmentGate()
    check("2-1 is augment stage", gate.should_try("2-1"))
    check("3-2 is augment stage", gate.should_try("3-2"))
    check("4-2 is augment stage", gate.should_try("4-2"))
    check("2-4 is not augment stage", not gate.should_try("2-4"))
    check("1-1 is not augment stage", not gate.should_try("1-1"))
    gate.mark_picked("3-2")
    check("same stage twice -> no retry", not gate.should_try("3-2"))
    check("next augment stage still allowed", gate.should_try("4-2"))
    gate.mark_picked("4-2")
    check("new game resets guard", gate.should_try("1-1") is False and gate.last_augment_stage == "")
    check("2-1 allowed after reset", gate.should_try("2-1"))

    # 4. prompt: README example format (no MetaTFT brackets)
    state = {"stage": "3-2",
             "comp": {"name_en": "Pentakill Kayle Olaf",
                      "members_en": ["Gnar", "Karthus", "Kayle", "Locke", "Mordekaiser", "Olaf"]}}
    aug_en, warns = state_builder.translate_augments(["D个痛快！", "变形重组器", "认知过载"])
    check("translate 3 augments, no warnings", len(aug_en) == 3 and warns == [], str(warns))
    prompt = state_builder.render_augment_prompt(state, aug_en)
    check("prompt stage line", prompt.startswith("Vòng 3-2. Đội hình đang theo: Pentakill Kayle Olaf (Gnar, Karthus, Kayle, Locke, Mordekaiser, Olaf)."))
    check("prompt has 3 options", "1) Rolling For Days: Gain 10 free Shop rerolls." in prompt
          and "2) Recombobulator:" in prompt and "3) Cognitive Overload:" in prompt)
    check("prompt ends with pick instruction", prompt.rstrip().endswith('Chọn 1 lõi. Nghĩ ngắn rồi trả JSON: {"pick": 1|2|3}'))

    # 5. unknown augment -> warning, prompt still has 3 options
    aug_en2, warns2 = state_builder.translate_augments(["D个痛快！", "不存在的 lõi", "认知过载"])
    check("unknown augment warns", len(warns2) == 1, str(warns2))
    check("unknown augment keeps Chinese name", aug_en2[1]["name_en"] == "不存在的 lõi"
          and aug_en2[1]["desc_en"] is None)

    # 6. build() augment path without --ask
    result = state_builder.build(state, ask=False, already_english=True,
                                 task="augment", augments_zh=["D个痛快！", "变形重组器", "认知过载"])
    check("build augment returns task", result["task"] == "augment")
    check("build augment pick is None without --ask", result["pick"] is None)
    check("build augment plan is None without --ask", result["plan"] is None)

    # 7. map coverage
    total = len(amap)
    with_desc = sum(1 for v in amap.values() if v["desc_en"])
    check("map has 337 augments", total == 337, str(total))
    check("most have descriptions", with_desc >= 270, str(with_desc))

    print()
    if failures:
        print(f"{len(failures)} FAILURES: {failures}")
        sys.exit(1)
    print("ALL AUGMENT TESTS PASSED")


if __name__ == "__main__":
    run_tests()
