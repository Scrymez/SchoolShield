#!/usr/bin/env bash
# Тестовый (pre-release) релиз SchoolShield без перевода стабильного канала:
# поднимает версию, коммитит в текущую ветку (не main), пушит её, собирает и подписывает,
# ставит тег и публикует prerelease. Стабильный канал (releases/latest) не меняется.
#
#   tools/release-test.sh 2.15.0 "что изменилось одной строкой"
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

NEW="${1:?укажите версию, например 2.15.0}"
NOTE="${2:-}"
BRANCH="$(git branch --show-current)"
if [ "$BRANCH" = "main" ]; then
  echo "!! тестовый релиз выпускается только из отдельной ветки, не из main" >&2
  exit 1
fi

KEY="${SS_SIGNING_KEY:-$HOME/.schoolshield/signing-key.pem}"
if [ ! -f "$KEY" ]; then echo "!! нет ключа подписи: $KEY" >&2; exit 1; fi

python3 tools/bump-version.py "$NEW"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/SchoolShield/SchoolShield.csproj | head -1)"
TAG="v$VERSION"
if [ "$VERSION" != "$NEW" ]; then echo "!! версия не поднялась: $VERSION" >&2; exit 1; fi
if git rev-parse -q --verify "refs/tags/$TAG" >/dev/null; then echo "!! тег $TAG уже существует" >&2; exit 1; fi

echo "== Сборка SchoolShield $VERSION ($BRANCH) =="
bash tools/build.sh

for f in "dist/SchoolShield-Setup-$VERSION.exe.sig" "dist/SchoolShield-Setup-$VERSION.exe.sha256" \
         "dist/schoolshield-teacher_${VERSION}_all.deb.sig" "dist/schoolshield-teacher_${VERSION}_all.deb.sha256"; do
  if [ ! -s "$f" ]; then echo "!! нет файла: $f" >&2; exit 1; fi
done
for f in "dist/SchoolShield-Setup-$VERSION.exe" "dist/schoolshield-teacher_${VERSION}_all.deb"; do
  [ -s "$f" ] || { echo "!! нет файла: $f" >&2; exit 1; }
done

echo "-- проверка подписи открытым ключом из программы"
python3 - <<'PYEOF'
import io, os, re, subprocess, sys, tempfile
src = io.open("linux/schoolshield_teacher/updater.py", encoding="utf-8").read()
pem = re.search(r'UPDATE_PUBLIC_KEY_PEM = """(.*?)"""', src, re.S).group(1)
ver = re.search(r'VERSION\s*=\s*"([^"]+)"', io.open("linux/schoolshield_teacher/__init__.py", encoding="utf-8").read()).group(1)
names = ["dist/SchoolShield-Setup-%s.exe" % ver, "dist/schoolshield-teacher_%s_all.deb" % ver]
with tempfile.TemporaryDirectory() as d:
    pub = os.path.join(d, "pub.pem")
    io.open(pub, "w", encoding="ascii").write(pem)
    for name in names:
        r = subprocess.run(["openssl", "dgst", "-sha256", "-verify", pub, "-signature", name + ".sig", name],
                           stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if r.returncode != 0:
            sys.stderr.write("ПОДПИСЬ НЕ СХОДИТСЯ: %s\n%s\n" % (name, r.stdout.decode("utf-8", "replace")))
            sys.exit(1)
        print("  ok:", os.path.basename(name))
PYEOF

echo "-- коммит в ветку $BRANCH"
git add -u
[ -f tools/release-test.sh ] && git add tools/release-test.sh
if ! git diff --cached --quiet; then
  MSG="SchoolShield $VERSION (тестовая): профиль производительности Auto/Лёгкий/Полный, кэш значков, тестовый канал обновления"
  [ -n "$NOTE" ] && MSG="$MSG; $NOTE"
  git commit -q -m "$MSG"
fi
git push origin "$BRANCH"
git tag -f "$TAG"
git push -f origin "$TAG"

echo "-- публикация prerelease (стабильный канал не меняется)"
ASSETS=()
for f in "dist/SchoolShield-Setup-$VERSION.exe" "dist/SchoolShield-Setup-$VERSION.exe.sig" "dist/SchoolShield-Setup-$VERSION.exe.sha256" \
         "dist/schoolshield-teacher_${VERSION}_all.deb" "dist/schoolshield-teacher_${VERSION}_all.deb.sig" "dist/schoolshield-teacher_${VERSION}_all.deb.sha256"; do
  ASSETS+=("$f")
done
NOTES="Тестовый выпуск $VERSION для ручной проверки. Не устанавливается автоматически на всю аудиторию и не меняет стабильный канал.
- Профиль производительности Авто / Лёгкий / Полный (только оформление и анимации, защита не меняется)
- Кэш значков установленных программ, сворачивание меню Центра учителя в Linux Mint
- Тестовый канал в панели администратора: файл TEST_CHANNEL в папке данных
${NOTE}"
gh release create "$TAG" "${ASSETS[@]}" \
  --title "SchoolShield $VERSION (предварительный тестовый)" \
  --notes "$NOTES" --prerelease
echo "OK: https://github.com/Scrymez/SchoolShield/releases/tag/$TAG"
