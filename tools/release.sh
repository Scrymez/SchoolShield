#!/usr/bin/env bash
# Локальный подписанный релиз SchoolShield на GitHub.
#
#   tools/release.sh              опубликовать текущую версию (она уже поднята в файлах)
#   tools/release.sh 2.9.0        сначала поднять версию, затем собрать и опубликовать
#
# Что делает: поднимает версию (если указана), собирает всё с подписью ключом ~/.schoolshield/signing-key.pem
# (переменная SS_SIGNING_KEY — другой путь), проверяет подпись, коммитит, ставит тег vX.Y.Z, пушит и публикует релиз.
# Ключ подписи в GitHub не загружается: он нужен только здесь, на машине автора.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

if [ -n "${1:-}" ]; then
  python3 tools/bump-version.py "$1"
fi

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/SchoolShield/SchoolShield.csproj | head -1)"
KEY="${SS_SIGNING_KEY:-$HOME/.schoolshield/signing-key.pem}"
TAG="v$VERSION"

if [ -z "$VERSION" ]; then echo "!! не удалось прочитать версию из SchoolShield.csproj" >&2; exit 1; fi
if [ ! -f "$KEY" ]; then echo "!! нет ключа подписи: $KEY (релиз без подписи обновлятор не примет)" >&2; exit 1; fi
if ! git diff --quiet && [ -z "${1:-}" ]; then :; fi

echo "== SchoolShield $VERSION =="
bash tools/build.sh

for f in dist/SchoolShield-Setup-"$VERSION".exe.sig dist/schoolshield-teacher_"${VERSION}"_all.deb.sig; do
  if [ ! -s "$f" ]; then echo "!! нет подписи: $f" >&2; exit 1; fi
done

echo "-- проверка подписи открытым ключом"
python3 - <<'PYEOF'
import base64, re, subprocess, sys, tempfile, os
src = open("linux/schoolshield_teacher/updater.py", encoding="utf-8").read()
pem = re.search(r"UPDATE_PUBLIC_KEY_PEM = \"\"\"(.*?)\"\"\"", src, re.S).group(1)
ver = re.search(r'VERSION\s*=\s*"([^"]+)"', open("linux/schoolshield_teacher/__init__.py", encoding="utf-8").read()).group(1)
with tempfile.TemporaryDirectory() as d:
    pub = os.path.join(d, "pub.pem")
    open(pub, "w").write(pem)
    for name in ("dist/SchoolShield-Setup-%s.exe" % ver, "dist/schoolshield-teacher_%s_all.deb" % ver):
        r = subprocess.run(["openssl", "dgst", "-sha256", "-verify", pub, "-signature", name + ".sig", name],
                           stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if r.returncode != 0:
            sys.stderr.write("ПОДПИСЬ НЕ СХОДИТСЯ: %s\n%s\n" % (name, r.stdout.decode("utf-8", "replace")))
            sys.exit(1)
        print("  ok:", os.path.basename(name))
PYEOF

echo "-- коммит и тег"
git add -A
if ! git diff --cached --quiet; then
  git commit -m "SchoolShield $VERSION"
else
  echo "   изменений для коммита нет"
fi
git tag -f "$TAG"
git push origin main
git push -f origin "$TAG"

echo "-- публикация релиза на GitHub"
NOTES="$(git log --pretty=format:'- %s' "$(git describe --tags --abbrev=0 "$TAG^" 2>/dev/null || echo HEAD~20)..HEAD" 2>/dev/null || true)"
ARGS=()
for f in dist/SchoolShield-Setup-"$VERSION".exe dist/SchoolShield-Setup-"$VERSION".exe.sig dist/SchoolShield-Setup-"$VERSION".exe.sha256 \
         dist/schoolshield-teacher_"${VERSION}"_all.deb dist/schoolshield-teacher_"${VERSION}"_all.deb.sig dist/schoolshield-teacher_"${VERSION}"_all.deb.sha256; do
  [ -f "$f" ] && ARGS+=("$f")
done
if gh release view "$TAG" >/dev/null 2>&1; then
  gh release upload "$TAG" "${ARGS[@]}" --clobber
  gh release edit "$TAG" --title "SchoolShield $VERSION" ${NOTES:+--notes "$NOTES"}
else
  gh release create "$TAG" "${ARGS[@]}" --title "SchoolShield $VERSION" ${NOTES:+--notes "$NOTES"} --latest
fi
echo "OK: https://github.com/Scrymez/SchoolShield/releases/tag/$TAG"
