#!/usr/bin/env python3
"""Turns ELDEN-RING-Combat-Rewrite's generated table into one the plugin loads.

    python er_to_json.py path/to/src/sim/extracted.rs [moves.json]

`extracted.rs` is made on your own PC, from your own copy of ELDEN RING, by the
Combat Rewrite's tools (see docs/ELDEN_RING_DATA.md). The result goes to
Data/OBSE/Plugins/ERCombatOB/moves.json. Both files are derived from the game:
do not share them.
"""

import json
import re
import sys
from pathlib import Path

TOKEN = re.compile(
    r"""\s*(?:
      (?P<str>"(?:[^"\\]|\\.)*") | (?P<num>-?\d+(?:\.\d+)?)
    | (?P<name>[A-Za-z_]\w*(?:::\w+)*) | (?P<punct>=>|[&\[\](){},:;=!#<>?.|*-])
    | //[^\n]*
    )""",
    re.X,
)
NEVER = 9999.0
# What the schema calls each speed.
SPEEDS = {
    "WALK_SPEED": "walk", "RUN_SPEED": "run", "RUN_BACK_SPEED": "run_back", "RUN_SIDE_SPEED": "run_side",
    "SPRINT_SPEED": "sprint", "CROUCH_WALK_SPEED": "crouch_walk", "CROUCH_RUN_SPEED": "crouch_run",
}


class Reader:
    """Reads the few kinds of Rust literal the generator writes."""

    def __init__(self, text, at=0):
        self.text, self.at = text, at

    def next(self):
        while True:
            m = TOKEN.match(self.text, self.at)
            if not m:
                raise ValueError("cannot read %r" % self.text[self.at:self.at + 60])
            self.at = m.end()
            if m.lastgroup:
                return m.lastgroup, m.group(m.lastgroup)

    def peek(self):
        at = self.at
        token = self.next()
        self.at = at
        return token

    def take(self, want):
        got = self.next()[1]
        if got != want:
            raise ValueError("expected %r, found %r near %r" % (want, got, self.text[max(0, self.at - 60):self.at + 20]))

    def items(self, close):
        out = []
        while self.peek()[1] != close:
            out.append(self.value())
            if self.peek()[1] == ",":
                self.next()
        self.next()
        return out

    def value(self):
        kind, tok = self.next()
        if kind == "str":
            return json.loads(tok)
        if kind == "num":
            return float(tok)
        if tok == "&":
            return self.value()
        if tok == "[":
            return self.items("]")
        if tok == "(":
            return self.items(")")
        if kind == "name":
            if tok in ("true", "false"):
                return tok == "true"
            if tok == "None":
                return None
            if tok == "NEVER":
                return NEVER
            after = self.peek()[1]
            if after == "{":
                self.next()
                out = {}
                while self.peek()[1] != "}":
                    key = self.next()[1]
                    self.take(":")
                    out[key] = self.value()
                    if self.peek()[1] == ",":
                        self.next()
                self.next()
                return out
            if after == "(":
                self.next()
                inner = self.items(")")
                if tok == "Some":
                    return inner[0]
                # An action id, spelled as Rust prints it.
                return "%s(%s)" % (tok.split("::")[-1], ", ".join(inner))
            return tok.split("::")[-1]
        raise ValueError("unexpected %r" % tok)


def constant(text, name):
    m = re.search(r"pub const %s: \w+ = ([\d.]+);" % name, text)
    if not m:
        raise ValueError("no %s; is this extracted.rs from the Combat Rewrite?" % name)
    return float(m.group(1))


def arms(text, function):
    """The `pattern => value` pairs of the match in a generated function."""
    start = re.search(r"pub fn %s\(" % function, text)
    if not start:
        raise ValueError("no function %s" % function)
    at = text.index("match", start.end())
    r = Reader(text, text.index("{", at) + 1)
    while r.peek()[1] not in ("_", "}"):
        pattern = r.value()
        r.take("=>")
        yield pattern, r.value()
        if r.peek()[1] == ",":
            r.next()


def convert(text):
    weapons = Reader(text, text.index("= &[", text.index("pub const WEAPONS")) + 2).value()
    for w in weapons:
        w["category"] = int(w["category"])
        w["stance"] = [int(s) for s in w["stance"]]
    attacks = [
        {"weapon": int(w), "two_hand": two_hand, "kind": kind, "def": d} for (w, two_hand, kind), d in arms(text, "attack")
    ]
    for a in attacks:
        for h in a["def"]["hits"]:
            h["guard_damage"] = round(h["guard_damage"] * IMPACT.get(weapons[a["weapon"]]["name"], 5.0), 3)
    air = [dict(d, weapon=int(w), two_hand=two, heavy=heavy) for (w, two, heavy), d in arms(text, "air_attack")]
    air += [dict(d, weapon=int(w), two_hand=False, heavy=False, paired=True) for w, d in arms(text, "air_paired")]
    return {
        "schema": 1,
        "source": "your own ELDEN RING files",
        "speeds": {name: constant(text, const) for const, name in SPEEDS.items()},
        "max_hp": constant(text, "MAX_HP"),
        "max_stamina": constant(text, "MAX_STAMINA"),
        "weapons": weapons,
        "default_weapon": int(constant(text, "DEFAULT_WEAPON")),
        "shield": int(constant(text, "SHIELD")),
        "fist": int(constant(text, "FIST")),
        "torch": int(constant(text, "TORCH")),
        "base": dict(arms(text, "base")),
        "attacks": attacks,
        "air": air,
        "swaps": dict(arms(text, "swap")),
    }


# Upstream's extraction gives each hit's stagger as a multiple of the weapon's own.
# These are this project's estimates of the weapon's own (as in tuning.rs).
IMPACT = {"Dagger": 3.0, "Longsword": 5.0, "Claymore": 10.0, "Greatsword": 18.0, "Rapier": 4.0, "Uchigatana": 5.0, "Club": 7.0, "Battle Axe": 7.0, "Short Spear": 5.0, "Halberd": 9.0, "Heavy Thrusting Sword": 9.0, "Curved Sword": 4.0, "Curved Greatsword": 11.0, "Twinblade": 3.5, "Great Hammer": 17.0, "Flail": 6.0, "Greataxe": 17.0, "Great Spear": 12.0, "Reaper": 8.0, "Whip": 3.0, "Fist": 4.0, "Claw": 3.0, "Colossal Weapon": 22.0, "Torch": 3.0, "Shield": 9.0}


def main():
    if len(sys.argv) not in (2, 3):
        sys.exit(__doc__)
    source = Path(sys.argv[1])
    out = Path(sys.argv[2] if len(sys.argv) == 3 else "moves.json")
    try:
        table = convert(source.read_text(encoding="utf-8"))
    except (OSError, ValueError) as e:
        sys.exit("%s: %s" % (source, e))
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(table, separators=(",", ":")), encoding="utf-8")
    print("wrote %s: %d weapon classes, %d attacks, %d other actions" % (out, len(table["weapons"]), len(table["attacks"]), len(table["base"])))


if __name__ == "__main__":
    main()
