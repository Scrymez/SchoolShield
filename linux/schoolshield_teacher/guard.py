"""Охрана сеанса: закрывает окна, в заголовке которых порно-слова (как охрана Windows-версии).

Работает в сеансе X11 (Linux Mint Cinnamon по умолчанию). В сеансе Wayland чужие окна не видны, там остаются DNS-фильтр,
политики браузеров и /etc/hosts. Окно закрывается вежливо (wmctrl -c); если оно не закрылось за 2 секунды, завершается его процесс.
"""

import io
import os
import re
import signal
import subprocess
import sys
import time

from . import config, lists, paths

_WMCTRL_LINE = re.compile(r"^(0x[0-9a-fA-F]+)\s+(-?\d+)\s+(\d+)\s+(\S+)\s?(.*)$")

# Программы, которые закрываются, пока учитель запретил игры (названия процессов в /proc/<pid>/comm, до 15 знаков).
GAME_PROCESSES = {
    "steam", "steamwebhelper", "lutris", "heroic", "itch", "minecraft-launc", "minecraft-launcher", "prismlauncher", "polymc", "multimc",
    "retroarch", "supertuxkart", "supertux2", "wesnoth", "0ad", "openttd", "xonotic", "xonotic-sdl", "gnome-mines", "gnome-sudoku", "aisleriot",
    "gnome-mahjongg", "quadrapassel", "gnome-2048", "iagno", "gnome-nibbles", "five-or-more", "swell-foop", "lightsoff", "tali", "hitori",
    "kpat", "kmines", "ksudoku", "kmahjongg", "pingus", "frozen-bubble", "neverball", "neverputt", "tuxracer", "extremetuxracer",
}

def parse_wmctrl(output):
    """Вывод `wmctrl -lp` -> список (id, desktop, pid, title). Окна «на всех рабочих столах» (-1) тоже учитываются."""
    res = []
    for line in output.splitlines():
        m = _WMCTRL_LINE.match(line)
        if m:
            res.append((m.group(1), int(m.group(2)), int(m.group(3)), m.group(5).strip()))
    return res

class Guard(object):
    def __init__(self, cfg=None, patterns=None, runner=None, clock=time.time, game_patterns=None, prefs=None, proc_lister=None):
        self.cfg = cfg or config.load()
        # Редакция «Ученик» (выбранная при установке) закрывает игры всегда; в редакции «Учитель» решает переключатель в Центре учителя.
        self.edition = "student" if str((self.cfg or {}).get("edition", "teacher")).strip().lower() == "student" else "teacher"
        self.patterns = patterns if patterns is not None else lists.load_badwords(paths.share_dir(), paths.extra_words_path())
        # Игры: учитель включает и выключает запрет сам («Настройки» → «Игры»), охрана читает его выбор каждые несколько секунд.
        self.game_patterns = game_patterns if game_patterns is not None else lists.load_gamewords(paths.share_dir())
        self._prefs = prefs or config.load_prefs
        self._proc_lister = proc_lister or self._real_procs
        self._games_cache = (-1e9, False)
        self.game_cache = {}
        self.proc_closing = {}
        self.tick_no = 0
        self._runner = runner or self._real_run
        self._clock = clock
        self.own_pid = os.getpid()
        self.closing = {}        # id окна -> когда впервые закрыли
        self.cache = {}          # id окна -> (заголовок, результат)
        self.strikes = 0
        self.log_lines = []

    # ------------------------------------------------------------------ внешние команды
    @staticmethod
    def _real_run(cmd):
        try:
            r = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=10)
            return r.returncode, r.stdout.decode("utf-8", "replace")
        except (OSError, subprocess.SubprocessError):
            return 127, ""

    def log(self, msg):
        line = time.strftime("%H:%M:%S ") + msg
        self.log_lines.append(line)
        del self.log_lines[:-200]
        try:
            d = paths.user_state_dir()
            os.makedirs(d, exist_ok=True)
            with io.open(os.path.join(d, "guard.log"), "a", encoding="utf-8") as f:
                f.write(line + "\n")
        except OSError:
            pass

    def notify(self, text):
        if self.cfg["guard"].get("notify"):
            self._runner(["notify-send", "-i", "dialog-warning", "-t", "4000", "SchoolShield", text])

    # ------------------------------------------------------------------ один проход
    def is_bad(self, title):
        return lists.is_bad_text(self.patterns, title)

    def games_blocked(self):
        if self.edition == "student":
            return True          # редакция «Ученик»: игры закрыты всегда, переключатель в Центре учителя не действует
        now = self._clock()
        if now - self._games_cache[0] > 4:
            try:
                val = bool(self._prefs().get("block_games"))
            except Exception:
                val = False
            self._games_cache = (now, val)
        return self._games_cache[1]

    def is_game(self, wid, title):
        cached = self.game_cache.get(wid)
        if cached and cached[0] == title:
            return cached[1]
        res = lists.is_bad_text(self.game_patterns, title)
        self.game_cache[wid] = (title, res)
        return res

    @staticmethod
    def _real_procs():
        """[(pid, имя)] процессов этого пользователя."""
        res, uid = [], os.getuid()
        try:
            entries = os.listdir("/proc")
        except OSError:
            return res
        for e in entries:
            if not e.isdigit():
                continue
            try:
                if os.stat("/proc/" + e).st_uid != uid:
                    continue
                with io.open("/proc/%s/comm" % e, encoding="utf-8", errors="replace") as f:
                    res.append((int(e), f.read().strip().lower()))
            except OSError:
                continue
        return res

    def check_game_processes(self):
        """Игровые программы закрываются, пока запрет включён: сначала вежливо (SIGTERM), через 2 секунды наверняка (SIGKILL)."""
        now = self._clock()
        seen = set()
        for pid, name in self._proc_lister():
            if name not in GAME_PROCESSES or pid == self.own_pid:
                continue
            seen.add(pid)
            first = self.proc_closing.get(pid)
            if first is None:
                self.proc_closing[pid] = now
                self.strikes += 1
                self.log("Игра закрыта: %s (pid %d)" % (name, pid))
                self.notify("Игры выключены в настройках Центра учителя. Программа закрыта.")
                self._signal(pid, signal.SIGTERM)
            elif now - first > 2:
                self.proc_closing[pid] = now
                self._signal(pid, signal.SIGKILL)
        for pid in [p for p in self.proc_closing if p not in seen]:
            del self.proc_closing[pid]

    @staticmethod
    def _signal(pid, sig):
        if pid <= 1:
            return
        try:
            os.kill(pid, sig)
        except OSError:
            pass

    def tick(self):
        """Возвращает список закрытых окон (для тестов)."""
        code, out = self._runner(["wmctrl", "-lp"])
        if code != 0:
            self._maybe_check_processes()      # без wmctrl (Wayland) игровые программы всё равно закрываются
            return []
        now = self._clock()
        acted = []
        present = set()
        for wid, _desk, pid, title in parse_wmctrl(out):
            present.add(wid)
            if pid == self.own_pid:
                continue
            cached = self.cache.get(wid)
            if cached and cached[0] == title:
                bad = cached[1]
            else:
                bad = self.is_bad(title)
                self.cache[wid] = (title, bad)
            game = False
            if not bad and self.games_blocked():
                game = self.is_game(wid, title)
            if not bad and not game:
                continue
            first = self.closing.get(wid)
            if first is None:
                self.closing[wid] = now
                self.strikes += 1
                if game:
                    self.log("Игровое окно закрыто: «%s» (pid %d)" % (title, pid))
                    self.notify("Игры выключены в настройках Центра учителя. Окно закрыто.")
                else:
                    self.log("Окно 18+ закрыто: «%s» (pid %d)" % (title, pid))
                    self.notify("Материал 18+. Окно закрыто.")
                self._runner(["wmctrl", "-i", "-c", wid])
                acted.append(wid)
            elif now - first > 2:
                self.closing[wid] = now
                self._kill(pid, title)
                acted.append(wid)
        for wid in [w for w in self.closing if w not in present]:
            del self.closing[wid]
        for wid in [w for w in self.cache if w not in present]:
            del self.cache[wid]
        for wid in [w for w in self.game_cache if w not in present]:
            del self.game_cache[wid]
        self._maybe_check_processes()
        return acted

    def _maybe_check_processes(self):
        self.tick_no += 1
        if self.tick_no % 3 == 0 and self.games_blocked():
            self.check_game_processes()

    def _kill(self, pid, title):
        if pid <= 1:
            return
        try:
            os.kill(pid, signal.SIGTERM)
            self.log("Процесс %d завершён: окно не закрылось («%s»)" % (pid, title))
        except OSError:
            pass

    def run_forever(self, interval=0.7):
        if os.environ.get("XDG_SESSION_TYPE", "").lower() == "wayland":
            self.log("Сеанс Wayland: окна других программ недоступны, охрана окон не работает (DNS и политики браузеров действуют).")
        while True:
            try:
                self.tick()
            except Exception as e:     # охрана не должна падать из-за одной ошибки
                self.log("Ошибка цикла: %s" % e)
            time.sleep(interval)

def pidfile():
    return os.path.join(paths.runtime_dir(), "schoolshield-guard.pid")

def is_running():
    try:
        with io.open(pidfile()) as f:
            pid = int(f.read().strip())
        os.kill(pid, 0)
        return True
    except (IOError, OSError, ValueError):
        return False

def main():
    """Точка входа `schoolshield-teacher guard` (запускается из автозапуска сеанса)."""
    if is_running():
        return 0
    cfg = config.load()
    if not cfg["guard"].get("enabled", True):
        return 0
    try:
        os.makedirs(paths.runtime_dir(), exist_ok=True)
        with io.open(pidfile(), "w") as f:
            f.write(str(os.getpid()))
    except OSError:
        pass
    g = Guard(cfg)
    g.log("Охрана 18+ запущена (версия %s)" % __import__("schoolshield_teacher").VERSION)
    ai = None
    try:
        from . import aiscan
        ai = aiscan.start_in_background(cfg, g.log)
    except Exception as e:
        g.log("ИИ-фильтр экрана не запущен: %s" % e)
    try:
        g.run_forever()
    finally:
        if ai is not None:
            ai.terminate()
        try:
            os.remove(pidfile())
        except OSError:
            pass
    return 0

if __name__ == "__main__":
    sys.exit(main())
