"""Удалённый экран и ввод для сетевого агента SchoolShield (Linux, X11).

Снимок экрана делается тем, что есть в системе: ffmpeg (x11grab), scrot, ImageMagick (import), gnome-screenshot.
Ввод мыши и клавиатуры — xdotool. Если утилиты нет, возвращается понятная ошибка и подсказка, что поставить.
Агент работает от пользователя сеанса, без прав администратора; ничего сам не устанавливает.
"""

import io
import os
import re
import shutil
import subprocess
import tempfile

from . import paths

HINT = "sudo apt install xdotool scrot ffmpeg"

def _run(cmd, timeout=8):
    try:
        r = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)
        return r.returncode, r.stdout, r.stderr.decode("utf-8", "replace").strip()
    except FileNotFoundError:
        return 127, b"", "не найдена программа " + cmd[0]
    except subprocess.SubprocessError as e:
        return 126, b"", str(e)

def _ffmpeg_display():
    """ffmpeg x11grab ждёт «хост:номер.экран», а DISPLAY обычно «:0»."""
    d = os.environ.get("DISPLAY") or ""
    if d and "." not in d.split(":")[-1]:
        d += ".0"
    return d

def screen_size():
    """Размер экрана (ширина, высота). Сначала xrandr, потом xdpyinfo; без X11 — (0, 0)."""
    if not os.environ.get("DISPLAY"):
        return 0, 0
    if shutil.which("xrandr"):
        _code, out, _err = _run(["xrandr", "--current"], 5)
        m = re.search(rb"current (\d+) x (\d+)", out)
        if m:
            return int(m.group(1)), int(m.group(2))
    if shutil.which("xdpyinfo"):
        _code, out, _err = _run(["xdpyinfo"], 5)
        m = re.search(rb"dimensions:\s+(\d+)x(\d+)", out)
        if m:
            return int(m.group(1)), int(m.group(2))
    return 0, 0

def capture(quality=60, max_width=1280):
    """Снимок экрана. Возвращает (данные, mime, ошибка). Данные есть — ошибка пустая."""
    if not os.environ.get("DISPLAY"):
        return None, "", "Сеанс без графического экрана (DISPLAY не задан). Удалённый экран доступен только в X11."
    quality = max(20, min(90, int(quality or 60)))
    max_width = max(320, min(2560, int(max_width or 1280)))
    w, h = screen_size()

    if shutil.which("ffmpeg") and w and h:
        scale = ("scale=%d:-2" % max_width) if w > max_width else "null"
        qv = str(max(3, 12 - quality // 10))
        code, out, _err = _run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-f", "x11grab",
                                "-video_size", "%dx%d" % (w, h), "-i", _ffmpeg_display(), "-frames:v", "1",
                                "-vf", scale, "-f", "image2pipe", "-vcodec", "mjpeg", "-q:v", qv, "-"], 12)
        if code == 0 and out[:2] == b"\xff\xd8":
            return out, "image/jpeg", ""

    if shutil.which("scrot"):
        fd, tmp = tempfile.mkstemp(suffix=".jpg", prefix="ss-shot-")
        os.close(fd)
        try:
            code, _out, _err = _run(["scrot", "-o", "-q", str(quality), tmp], 10)
            if code == 0 and os.path.exists(tmp) and os.path.getsize(tmp) > 0:
                with io.open(tmp, "rb") as f:
                    data = f.read()
                return data, "image/jpeg", ""
        finally:
            try:
                os.remove(tmp)
            except OSError:
                pass

    if shutil.which("import"):
        code, out, _err = _run(["import", "-window", "root", "-quality", str(quality), "jpg:-"], 12)
        if code == 0 and out[:2] == b"\xff\xd8":
            return out, "image/jpeg", ""

    if shutil.which("gnome-screenshot"):
        fd, tmp = tempfile.mkstemp(suffix=".png", prefix="ss-shot-")
        os.close(fd)
        try:
            code, _out, _err = _run(["gnome-screenshot", "-f", tmp], 12)
            if code == 0 and os.path.exists(tmp) and os.path.getsize(tmp) > 0:
                with io.open(tmp, "rb") as f:
                    data = f.read()
                return data, "image/png", ""
        finally:
            try:
                os.remove(tmp)
            except OSError:
                pass

    return None, "", "Нечем снять экран: установите scrot или ffmpeg (" + HINT + ")."

# --------------------------------------------------------------------------- ввод

_COMBO = re.compile(r"^[A-Za-z0-9_+\-]{1,48}$")
_BUTTONS = {1: "1", 2: "2", 3: "3"}   # X11: 1 — левая, 2 — средняя, 3 — правая

def control_available():
    return bool(shutil.which("xdotool")) and bool(os.environ.get("DISPLAY"))

def apply_input(body):
    """Одно действие мыши или клавиатуры. Координаты — доли экрана 0..1, чтобы не зависеть от масштаба картинки.
    Возвращает (ok, ошибка)."""
    if not os.environ.get("DISPLAY"):
        return False, "Нет графического сеанса (DISPLAY не задан)."
    if not shutil.which("xdotool"):
        return False, "Для удалённого ввода нужен xdotool: " + HINT
    if not isinstance(body, dict):
        return False, "Неверное действие."
    kind = str(body.get("type") or "")
    w, h = screen_size()

    def point():
        try:
            nx = min(1.0, max(0.0, float(body.get("nx", 0.5))))
            ny = min(1.0, max(0.0, float(body.get("ny", 0.5))))
        except (TypeError, ValueError):
            return None
        if not (w and h):
            return None
        return int(round(nx * (w - 1))), int(round(ny * (h - 1)))

    if kind in ("move", "click", "down", "up"):
        p = point()
        if p is None:
            return False, "Не удалось определить размер экрана."
        x, y = p
        if kind == "move":
            code, _out, err = _run(["xdotool", "mousemove", str(x), str(y)], 4)
            return code == 0, err
        button = _BUTTONS.get(int(body.get("button") or 1), "1")
        if kind == "down":
            code, _out, err = _run(["xdotool", "mousedown", button], 4)
            return code == 0, err
        if kind == "up":
            code, _out, err = _run(["xdotool", "mouseup", button], 4)
            return code == 0, err
        count = 2 if int(body.get("count") or 1) >= 2 else 1
        cmd = ["xdotool", "mousemove", str(x), str(y), "click", "--repeat", str(count), "--delay", "80", button]
        code, _out, err = _run(cmd, 4)
        return code == 0, err

    if kind == "wheel":
        try:
            steps = int(body.get("dy") or 0)
        except (TypeError, ValueError):
            steps = 0
        if steps == 0:
            return True, ""
        steps = max(-12, min(12, steps))
        btn = "4" if steps < 0 else "5"
        code, _out, err = _run(["xdotool", "click", "--repeat", str(abs(steps)), "--delay", "30", btn], 5)
        return code == 0, err

    if kind == "key":
        combo = str(body.get("combo") or "").strip()
        if not _COMBO.match(combo):
            return False, "Недопустимое сочетание клавиш."
        code, _out, err = _run(["xdotool", "key", "--clearmodifiers", combo], 5)
        return code == 0, err

    if kind == "type":
        text = str(body.get("text") or "")[:2000]
        if not text:
            return True, ""
        code, _out, err = _run(["xdotool", "type", "--delay", "12", "--", text], 15)
        return code == 0, err

    return False, "Неизвестное действие: " + kind

def log(msg):
    """Короткая запись о том, что делал администратор с этого компьютера (только сам факт и время)."""
    try:
        d = paths.user_state_dir()
        os.makedirs(d, exist_ok=True)
        with io.open(os.path.join(d, "net.log"), "a", encoding="utf-8") as f:
            import time
            f.write(time.strftime("%Y-%m-%d %H:%M:%S ") + msg + "\n")
    except OSError:
        pass
