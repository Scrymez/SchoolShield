#!/usr/bin/env python3
"""Поднимает версию SchoolShield в одном месте — во всех файлах, где она записана.

    python3 tools/bump-version.py 2.9.0            поднять версию
    python3 tools/bump-version.py --print          показать текущую версию

Версия хранится в: linux/schoolshield_teacher/__init__.py (VERSION), src/SchoolShield/SchoolShield.csproj,
src/Setup/Setup.csproj и двух установочных скриптах PowerShell (Set-Reg $OwnKey 'Version' ...).
"""

import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, ".."))

# (файл, регулярное выражение с группой 1 — версией)
TARGETS = [
    ("linux/schoolshield_teacher/__init__.py", r'(VERSION\s*=\s*")([^"]+)(")'),
    ("src/SchoolShield/SchoolShield.csproj", r"(<Version>)([^<]+)(</Version>)"),
    ("src/Setup/Setup.csproj", r"(<Version>)([^<]+)(</Version>)"),
    ("scripts/Install-SchoolShield.ps1", r"(Set-Reg \$OwnKey 'Version' ')([^']+)(')"),
    ("scripts/Install-SchoolShield-Teacher.ps1", r"(Set-Reg \$OwnKey 'Version' ')([^']+)(')"),
]

def read_version():
    with io.open(os.path.join(ROOT, TARGETS[0][0]), encoding="utf-8") as f:
        return re.search(TARGETS[0][1], f.read()).group(2)

def set_version(new):
    changed = []
    for rel, rx in TARGETS:
        path = os.path.join(ROOT, rel)
        with io.open(path, encoding="utf-8") as f:
            text = f.read()
        new_text, n = re.subn(rx, lambda m: m.group(1) + new + m.group(3), text)
        if n == 0:
            sys.stderr.write("! не найдено место для версии: %s\n" % rel)
            continue
        if new_text != text:
            with io.open(path, "w", encoding="utf-8") as f:
                f.write(new_text)
            changed.append(rel)
    return changed

def main():
    raw = sys.argv[1:]
    want_print = "--print" in raw
    args = [a for a in raw if a != "--print"]
    if want_print:
        sys.stdout.write(read_version())
        return 0
    if not args or "--help" in args or "-h" in args:
        sys.stdout.write(__doc__)
        return 0
    new = args[0].lstrip("v")
    if not re.fullmatch(r"\d+\.\d+\.\d+", new):
        sys.stderr.write("Версия должна выглядеть как 2.9.0\n")
        return 1
    old = read_version()
    changed = set_version(new)
    sys.stdout.write("%s -> %s: обновлено файлов %d\n" % (old, new, len(changed)))
    for rel in changed:
        sys.stdout.write("  " + rel + "\n")
    sys.stdout.write("Теперь: bash tools/release.sh   (или: git add -A && git commit -m 'SchoolShield %s' && git tag v%s && git push && git push --tags)\n" % (new, new))
    return 0

if __name__ == "__main__":
    sys.exit(main())
