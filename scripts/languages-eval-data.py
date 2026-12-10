#!/usr/bin/env python3
"""D251: builds data/eval/languages.jsonl, the scored set for the languages beyond English.

Each line of data/eval/languages-src/<code>.txt is a made-up everyday message written correctly in that language. This
adds one to three typos of the kinds people make (two letters swapped, one left out, one doubled, a neighbouring key,
an accent left out) with a fixed seed, so the set is the same every time it is built. Never real typed text (8.6).

    python scripts/languages-eval-data.py
"""
import json
import random
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "data" / "eval" / "languages-src"
OUT = ROOT / "data" / "eval" / "languages.jsonl"
CODES = ["es", "fr", "de", "it", "pt-BR"]

ROWS = ["qwertyuiop", "asdfghjkl", "zxcvbnm"]


def neighbours(c):
    for r, row in enumerate(ROWS):
        i = row.find(c)
        if i < 0:
            continue
        near = [row[j] for j in (i - 1, i + 1) if 0 <= j < len(row)]
        for rr in (r - 1, r + 1):
            if 0 <= rr < len(ROWS):
                near += [ROWS[rr][j] for j in (i - 1, i) if 0 <= j < len(ROWS[rr])]
        return near
    return []


def strip_accents(w):
    return "".join(ch for ch in unicodedata.normalize("NFD", w) if unicodedata.category(ch) != "Mn")


def typo(word, op, rng):
    letters = [i for i, ch in enumerate(word) if ch.isalpha()]
    inner = [i for i in letters if 0 < i < len(word) - 1]
    if op == "accent":
        plain = strip_accents(word)
        return plain if plain != word else None
    if op == "swap":
        pairs = [i for i in inner if i + 1 < len(word) and word[i + 1].isalpha() and word[i] != word[i + 1]]
        if not pairs:
            return None
        i = rng.choice(pairs)
        return word[:i] + word[i + 1] + word[i] + word[i + 2:]
    if op == "drop":
        if not inner:
            return None
        i = rng.choice(inner)
        return word[:i] + word[i + 1:]
    if op == "double":
        if not inner:
            return None
        i = rng.choice(inner)
        return word[:i] + word[i] + word[i:]
    if op == "neighbour":
        opts = [i for i in inner if neighbours(word[i].lower())]
        if not opts:
            return None
        i = rng.choice(opts)
        return word[:i] + rng.choice(neighbours(word[i].lower())) + word[i + 1:]
    return None


def noisy(clean, rng):
    words = clean.split(" ")
    vocab = {w.strip(".,?!¿¡").lower() for w in words}
    # Words long enough to be typed wrong, never the first (a name or greeting is often first).
    cands = [i for i, w in enumerate(words) if i > 0 and len(w.strip(".,?!¿¡'’")) >= 4 and w.strip(".,?!¿¡").isalpha()]
    accented = [i for i in cands if strip_accents(words[i]) != words[i]]
    n = rng.choice([1, 2, 2, 3])
    ops = []
    used = set()
    for _ in range(n * 4):
        if len(ops) == n:
            break
        op = rng.choice(["swap", "drop", "double", "neighbour", "accent"])
        pool = accented if op == "accent" else cands
        pool = [i for i in pool if i not in used]
        if not pool:
            continue
        i = rng.choice(pool)
        w = words[i]
        core = w.strip(".,?!¿¡")
        bad = typo(core, op, rng)
        if not bad or bad == core or bad.lower() in vocab:
            continue
        words[i] = w.replace(core, bad, 1)
        used.add(i)
        ops.append(op)
    return " ".join(words), ops


def main():
    rng = random.Random(20261210)
    rows = []
    for code in CODES:
        for n, line in enumerate((SRC / f"{code}.txt").read_text(encoding="utf-8").splitlines(), 1):
            clean = line.strip()
            if not clean:
                continue
            text, ops = noisy(clean, rng)
            rows.append({"id": f"{code}{n:03d}", "lang": code, "clean": clean, "noisy": text, "ops": ops})
    with OUT.open("w", encoding="utf-8", newline="\n") as f:
        for r in rows:
            f.write(json.dumps(r, ensure_ascii=False) + "\n")
    print(f"wrote {len(rows)} messages to {OUT.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
