#!/usr/bin/env python3
"""Check that the launcher draws only with design tokens (Scarlett/Theming, docs/design-tokens.md).

Reports every color, font size, corner radius and animation-duration literal outside Scarlett/Theming (and every color
literal in the Command Center widget, which shares Palette.cs and SharedTokens.cs), and every
{StaticResource} key a XAML file uses that neither that file nor Theming/TokenResources.cs defines (a missing key
only fails at runtime, when the page is parsed).

A line can opt out with a comment containing "tokens: local" and a reason, for values that aren't theme tokens:
sample data in previews, fixed drawing geometry, and the like.

Usage: python3 scripts/check-tokens.py [--summary]
Exit code 1 when anything is reported.
"""
import os
import re
import sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Scarlett")
# The Command Center widget compiles Scarlett/Theming/Palette.cs and SharedTokens.cs, so it is checked too.
WIDGET = os.path.join(ROOT, "..", "ScarlettWidget")
SKIP_DIRS = {"obj", "bin", "Theming"}
ALLOW = "tokens: local"

NUM = r"(?:0x[0-9A-Fa-f]+|\d+(?:\.\d+)?)"
CS_RULES = [
    ("color", re.compile(r"\b(?:Color|ColorHelper)\.FromArgb\(\s*" + NUM)),
    ("color", re.compile(r"(?<![\w.])(?:Brush|C|Paint|Solid|Rgb|Argb|Rgba)\(\s*" + NUM + r"\s*,\s*" + NUM)),
    ("color", re.compile(r"\bColors\.(?!Transparent\b)[A-Z]\w*")),
    ("font size", re.compile(r"\bFontSize\s*=\s*" + NUM + r"\b")),
    ("animation duration", re.compile(r"(?:Transition\s*\{\s*Duration|Duration)\s*=\s*TimeSpan\.FromMilliseconds\(\s*" + NUM)),
    ("font family", re.compile(r"\bnew Font\(\s*\"")),
]
XAML_RULES = [
    ("color", re.compile(r"=\"#[0-9A-Fa-f]{6,8}\"")),
    ("color", re.compile(r"\b(?:Foreground|Background|Fill|Stroke|BorderBrush|Color|Value)=\"(?:White|Black)\"")),
    ("font size", re.compile(r"\bFontSize=\"" + NUM + r"\"")),
    ("corner radius", re.compile(r"\bCornerRadius=\"(?!0\")[\d.,\s]+\"")),
    ("font size", re.compile(r"Property=\"FontSize\"\s+Value=\"" + NUM + r"\"")),
    ("corner radius", re.compile(r"Property=\"CornerRadius\"\s+Value=\"(?!0\")[\d.,\s]+\"")),
]
STATIC_KEY = re.compile(r"\{StaticResource\s+([\w.]+)\}")
DEFINED_KEY = re.compile(r"x:Key=\"([\w.]+)\"")
# Keys WinUI itself provides.
PLATFORM_KEYS = {"AccentButtonStyle", "DefaultButtonStyle", "DefaultGridViewItemStyle", "DefaultListViewItemStyle", "TextFillColorSecondaryBrush"}


LITERAL_ARG = re.compile(r"^\s*(?:0x[0-9A-Fa-f]+|\d+(?:\.\d+)?)\s*$")


def corner_radius_literals(code):
    """new CornerRadius(...) calls with an argument that is a bare non-zero number (arithmetic on tokens is fine)."""
    found = []
    for match in re.finditer(r"\bnew CornerRadius\(", code):
        depth, i, args, current = 1, match.end(), [], ""
        while i < len(code) and depth:
            ch = code[i]
            depth += ch == "("
            depth -= ch == ")"
            if depth == 1 and ch == ",":
                args.append(current)
                current = ""
            elif depth:
                current += ch
            i += 1
        args.append(current)
        if any(LITERAL_ARG.match(a) and float(int(a, 16) if a.strip().lower().startswith("0x") else a) != 0 for a in args):
            found.append(code[match.start():i])
    return found


def is_comment(line, xaml):
    s = line.strip()
    return s.startswith("<!--") if xaml else s.startswith("//") or s.startswith("*") or s.startswith("/*")


def token_resource_keys():
    path = os.path.join(ROOT, "Theming", "TokenResources.cs")
    try:
        text = open(path, encoding="utf-8").read()
        # resources["Key"] = ..., and the shared brushes' keys, named in constants (AccentBrushKey = "TokenAccentBrush").
        return set(re.findall(r"resources\[\"([\w.]+)\"\]", text)) | set(re.findall(r"\w+Key = \"([\w.]+)\"", text))
    except OSError:
        return set()


def check_file(path, kinds, installed, problems):
    """Adds the file's literals to problems. kinds, when given, limits the check to those kinds of literal."""
    xaml = path.endswith(".xaml")
    rel = os.path.relpath(path, os.path.join(ROOT, "..")).replace(os.sep, "/")
    text = open(path, encoding="utf-8-sig").read()
    rules = XAML_RULES if xaml else CS_RULES
    for number, line in enumerate(text.splitlines(), 1):
        if ALLOW in line or is_comment(line, xaml):
            continue
        code = line.split("//")[0] if not xaml else line
        for kind, rule in rules:
            if kinds and kind not in kinds:
                continue
            for match in rule.finditer(code):
                problems.append((rel, number, kind, match.group(0).strip()))
        if not xaml and not kinds:
            for text_ in corner_radius_literals(code):
                problems.append((rel, number, "corner radius", text_))
    if xaml and not kinds:
        defined = set(DEFINED_KEY.findall(text)) | installed | PLATFORM_KEYS
        for number, line in enumerate(text.splitlines(), 1):
            for key in STATIC_KEY.findall(line):
                if key not in defined:
                    problems.append((rel, number, "unknown resource", key))


def main():
    summary = "--summary" in sys.argv
    installed = token_resource_keys()
    problems = []
    for root, kinds in ((ROOT, None), (WIDGET, None)):
        for dirpath, dirnames, filenames in os.walk(root):
            dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
            for name in sorted(filenames):
                if name.endswith((".cs", ".xaml")):
                    check_file(os.path.join(dirpath, name), kinds, installed, problems)

    if summary:
        counts = {}
        for rel, _, kind, _ in problems:
            counts.setdefault(rel, {}).setdefault(kind, 0)
            counts[rel][kind] += 1
        for rel in sorted(counts, key=lambda r: -sum(counts[r].values())):
            print(f"{sum(counts[rel].values()):4}  {rel}  {counts[rel]}")
    else:
        for rel, number, kind, text in problems:
            print(f"{rel}:{number}: {kind} literal: {text}" if kind != "unknown resource"
                  else f"{rel}:{number}: unknown StaticResource key: {text}")
    print(f"{len(problems)} problem(s)" if problems else "Only design tokens in use.")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
