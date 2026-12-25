"""Устройства для Центра учителя: флешки и диски, яркость, мониторы (xrandr), Bluetooth (bluetoothctl), окна настроек.
Вызовы стандартных утилит Linux Mint, без shell. Всё это работает от обычного пользователя: права администратора не нужны."""

import json
import os
import re
import shutil
import subprocess

MAC_RE = re.compile(r"^([0-9A-F]{2}:){5}[0-9A-F]{2}$")

def _run(cmd, timeout=15):
    try:
        r = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)
        return r.returncode, r.stdout.decode("utf-8", "replace"), r.stderr.decode("utf-8", "replace")
    except (OSError, subprocess.SubprocessError):
        return 127, "", ""

# ----------------------------------------------------------------------------- флешки и диски

def parse_lsblk(text):
    """Разбор `lsblk -J -b`: плоский список разделов с файловой системой (флешки, внешние диски, DVD)."""
    try:
        tree = json.loads(text)
    except ValueError:
        return []
    out = []

    def walk(node, parent):
        kids = node.get("children") or []
        mounts = node.get("mountpoints") or ([node.get("mountpoint")] if node.get("mountpoint") else [])
        mounts = [m for m in mounts if m]
        fs = node.get("fstype")
        removable = bool(node.get("rm")) or bool(node.get("hotplug")) or (parent or {}).get("tran") == "usb" or node.get("tran") == "usb"
        if fs and node.get("type") in ("part", "disk", "rom", "loop") and not (fs in ("swap", "crypto_LUKS", "LVM2_member")):
            out.append({
                "device": node.get("path") or "/dev/" + str(node.get("name")),
                "name": node.get("name"),
                "label": node.get("label") or "",
                "size": int(node.get("size") or 0),
                "fstype": fs,
                "mountpoint": mounts[0] if mounts else None,
                "removable": removable,
                "disk": (parent or {}).get("path") or node.get("path"),
                "model": ((parent or {}).get("model") or node.get("model") or "").strip(),
            })
        for k in kids:
            walk(k, node if node.get("type") == "disk" else parent)

    for dev in tree.get("blockdevices", []):
        walk(dev, None)
    return out

def _lsblk():
    for cols in ("NAME,PATH,LABEL,SIZE,FSTYPE,MOUNTPOINTS,RM,HOTPLUG,TRAN,TYPE,MODEL", "NAME,PATH,LABEL,SIZE,FSTYPE,MOUNTPOINT,RM,HOTPLUG,TRAN,TYPE,MODEL"):
        code, out, _ = _run(["lsblk", "-J", "-b", "-o", cols])
        if code == 0 and out.strip():
            return out
    return ""

def drives():
    """Флешки и внешние диски (подключённые и ещё нет). Системные диски не показываются здесь: они есть в «Местах»."""
    res = []
    for p in parse_lsblk(_lsblk()):
        if not p["removable"]:
            continue
        free = total = None
        if p["mountpoint"]:
            try:
                u = shutil.disk_usage(p["mountpoint"])
                free, total = u.free, u.total
            except OSError:
                pass
        title = p["label"] or p["model"] or os.path.basename(p["device"])
        res.append({"device": p["device"], "disk": p["disk"], "title": title, "path": p["mountpoint"], "mounted": bool(p["mountpoint"]),
                    "free": free, "total": total or p["size"], "fstype": p["fstype"]})
    return res

def mount(device):
    """Подключает флешку (udisksctl). Возвращает (папка или None, сообщение)."""
    if not re.match(r"^/dev/[A-Za-z0-9_\-/]+$", device or ""):
        return None, "Недопустимое устройство."
    code, out, err = _run(["udisksctl", "mount", "-b", device, "--no-user-interaction"], 40)
    m = re.search(r" at (.+?)\.?\s*$", out.strip())
    if code == 0 and m:
        return m.group(1), None
    return None, (err or out or "Не удалось подключить флешку.").strip()

def eject(device, disk=None):
    """Безопасное извлечение: отключить разделы, затем выключить питание диска."""
    if not re.match(r"^/dev/[A-Za-z0-9_\-/]+$", device or ""):
        return False, "Недопустимое устройство."
    errors = []
    code, out, err = _run(["udisksctl", "unmount", "-b", device, "--no-user-interaction"], 60)
    if code != 0 and "not mounted" not in (err + out).lower():
        # запасной путь: gio
        code2, out2, err2 = _run(["gio", "mount", "-u", device], 60)
        if code2 != 0:
            errors.append((err or out or err2 or out2).strip())
            return False, "Не удалось извлечь. Закройте файлы с флешки (Writer, проигрыватель) и попробуйте ещё раз."
    if disk and re.match(r"^/dev/[A-Za-z0-9_\-/]+$", disk):
        _run(["udisksctl", "power-off", "-b", disk, "--no-user-interaction"], 30)
    return True, "Флешку можно вынимать."

# ----------------------------------------------------------------------------- яркость

def parse_brightnessctl(text):
    """`brightnessctl -m info` -> процент. Строка: имя,класс,текущая,процент%,максимум."""
    for line in text.splitlines():
        parts = line.split(",")
        if len(parts) >= 5:
            m = re.match(r"(\d+)%", parts[3])
            if m:
                return int(m.group(1))
    return None

def _sysfs_backlight():
    for d in sorted(os.listdir("/sys/class/backlight")) if os.path.isdir("/sys/class/backlight") else []:
        base = os.path.join("/sys/class/backlight", d)
        try:
            cur = int(open(os.path.join(base, "brightness")).read().strip())
            mx = int(open(os.path.join(base, "max_brightness")).read().strip())
            if mx > 0:
                return base, cur, mx
        except (OSError, ValueError):
            continue
    return None

def get_brightness():
    """Яркость 0..100 или None (у обычного монитора регулятора нет)."""
    if shutil.which("brightnessctl"):
        code, out, _ = _run(["brightnessctl", "-m", "info"])
        v = parse_brightnessctl(out) if code == 0 else None
        if v is not None:
            return v
    info = _sysfs_backlight()
    if info:
        return int(round(info[1] * 100.0 / info[2]))
    return None

def set_brightness(percent):
    percent = max(5, min(100, int(percent)))
    if shutil.which("brightnessctl"):
        code, _, _ = _run(["brightnessctl", "set", "%d%%" % percent])
        if code == 0:
            return True
    # без brightnessctl запись в sysfs обычно запрещена; пробуем и сообщаем
    info = _sysfs_backlight()
    if info:
        try:
            with open(os.path.join(info[0], "brightness"), "w") as f:
                f.write(str(int(info[2] * percent / 100.0)))
            return True
        except OSError:
            return False
    return False

# ----------------------------------------------------------------------------- мониторы и проектор (xrandr)

_OUT_RE = re.compile(r"^(\S+) (connected|disconnected)( primary)?(?: (\d+)x(\d+)\+(-?\d+)\+(-?\d+))?")
_MODE_RE = re.compile(r"^\s+(\d+)x(\d+)[i\s]")

ARRANGEMENTS = {
    "mirror": "Одно и то же на всех экранах",
    "extend": "Экраны рядом: два, три…",
    "internal": "Только экран ноутбука",
    "external": "Только внешние экраны",
}

def _mode_str(m):
    return "%dx%d" % (m[0], m[1])

def _ordered(outs):
    """Экран ноутбука (встроенный) первым, затем внешние — как их видит человек."""
    return [o for o in outs if o["internal"]] + [o for o in outs if not o["internal"]]

def parse_xrandr(text):
    """`xrandr --query` -> список подключённых выходов: имя, режимы, текущее разрешение, позиция, «основной»."""
    outs = []
    cur = None
    for line in text.splitlines():
        m = _OUT_RE.match(line)
        if m:
            cur = {
                "name": m.group(1),
                "connected": m.group(2) == "connected",
                "primary": bool(m.group(3)),
                "width": int(m.group(4)) if m.group(4) else None,
                "height": int(m.group(5)) if m.group(5) else None,
                "x": int(m.group(6)) if m.group(6) is not None else None,
                "y": int(m.group(7)) if m.group(7) is not None else None,
                "modes": [],
                "internal": bool(re.match(r"(eDP|LVDS|DSI|Embedded)", m.group(1))),
            }
            cur["active"] = cur["width"] is not None
            outs.append(cur)
            continue
        m = _MODE_RE.match(line)
        if m and cur is not None:
            mode = (int(m.group(1)), int(m.group(2)))
            if mode not in cur["modes"]:
                cur["modes"].append(mode)
    return [o for o in outs if o["connected"]]

def _best_mode(o, need=None):
    modes = [m for m in o["modes"] if need is None or m in need]
    if not modes:
        return None
    return max(modes, key=lambda m: m[0] * m[1])

def _current_mode(o):
    """Разрешение, которое у экрана уже стоит, иначе самое большое из его списка. Строка «1920x1080» или ""."""
    if o["width"] and o["height"] and (o["width"], o["height"]) in o["modes"]:
        return "%dx%d" % (o["width"], o["height"])
    best = _best_mode(o)
    return _mode_str(best) if best else ""

def _width_of(o, mode):
    m = re.match(r"^(\d+)x", mode or "")
    if m:
        return int(m.group(1))
    return o["width"] or 1920

def monitors():
    """Что подключено сейчас: экраны, их разрешения, положение, «основной». Обычный пользователь, без root."""
    if not shutil.which("xrandr"):
        return {"available": False, "outputs": [], "reason": "Не найдена программа xrandr."}
    code, out, _ = _run(["xrandr", "--query"])
    if code != 0:
        return {"available": False, "outputs": [], "reason": "xrandr не отвечает."}
    outs = _ordered(parse_xrandr(out))
    res = []
    for o in outs:
        res.append({
            "name": o["name"], "internal": o["internal"], "on": o["active"], "primary": o["primary"],
            "width": o["width"], "height": o["height"], "x": o["x"], "y": o["y"],
            "modes": [_mode_str(m) for m in o["modes"]],
        })
    return {"available": bool(res), "outputs": res, "reason": "" if res else "Подключённых экранов не видно."}

def plan_monitors(outputs, layout):
    """Проверяет раскладку и собирает одну команду xrandr. Возвращает (argv, ошибка)."""
    if not outputs:
        return None, "Подключённых экранов не видно."
    known = {o["name"]: o for o in outputs}
    argv = ["xrandr"]
    seen = set()
    for item in layout:
        name = str(item.get("name") or "")
        if name not in known:
            return None, "Экран «" + name + "» не найден."
        if name in seen:
            return None, "Экран «" + name + "» указан дважды."
        seen.add(name)
        if not item.get("on", True):
            argv += ["--output", name, "--off"]
            continue
        mode = str(item.get("mode") or "")
        allowed = {_mode_str(m) for m in known[name]["modes"]}
        if mode and mode not in allowed:
            return None, "У экрана «" + name + "» нет разрешения " + mode + "."
        argv += ["--output", name]
        argv += ["--mode", mode] if mode else ["--auto"]
        if item.get("primary"):
            argv += ["--primary"]
        same = str(item.get("same_as") or "")
        if same:
            if same not in known or same == name:
                return None, "Не получается повторить изображение: нет экрана «" + same + "»."
            argv += ["--same-as", same]
        elif item.get("x") is not None and item.get("y") is not None:
            argv += ["--pos", "%dx%d" % (int(item["x"]), int(item["y"]))]
        rot = str(item.get("rotate") or "")
        if rot in ("normal", "left", "right", "inverted"):
            argv += ["--rotate", rot]
    if "--output" not in argv:
        return None, "Не указан ни один экран."
    return argv, None

def plan_arrangement(outputs, mode):
    """Быстрые раскладки. Возвращает (layout, ошибка)."""
    outs = _ordered(outputs)
    if not outs:
        return None, "Подключённых экранов не видно."
    internal = [o for o in outs if o["internal"]]
    external = [o for o in outs if not o["internal"]]
    if mode == "internal":
        if not internal:
            return None, "Экран ноутбука не найден."
        layout = [{"name": internal[0]["name"], "on": True, "mode": _current_mode(internal[0]), "x": 0, "y": 0, "primary": True}]
        layout += [{"name": o["name"], "on": False} for o in external]
        return layout, None
    if mode == "external":
        if not external:
            return None, "Внешний экран не найден. Подключите его кабелем и подождите несколько секунд."
        layout, x = [], 0
        for i, o in enumerate(external):
            m = _current_mode(o)
            layout.append({"name": o["name"], "on": True, "mode": m, "x": x, "y": 0, "primary": i == 0})
            x += _width_of(o, m)
        layout += [{"name": o["name"], "on": False} for o in internal]
        return layout, None
    if mode == "extend":
        layout, x = [], 0
        for i, o in enumerate(outs):
            m = _current_mode(o)
            layout.append({"name": o["name"], "on": True, "mode": m, "x": x, "y": 0, "primary": i == 0})
            x += _width_of(o, m)
        return layout, None
    if mode == "mirror":
        if len(outs) < 2:
            return None, "Повторить изображение не на чем: подключён один экран."
        common = set(outs[0]["modes"])
        for o in outs[1:]:
            common &= set(o["modes"])
        best = max(common, key=lambda m: m[0] * m[1]) if common else None
        if best is None:
            m = _current_mode(outs[0])
            if not m:
                return None, "У экранов нет общего разрешения."
        else:
            m = _mode_str(best)
        layout = [{"name": outs[0]["name"], "on": True, "mode": m, "x": 0, "y": 0, "primary": True}]
        layout += [{"name": o["name"], "on": True, "mode": m, "same_as": outs[0]["name"]} for o in outs[1:]]
        return layout, None
    return None, "Неизвестная раскладка."

def plan_display(outputs, mode):
    """Совместимая обёртка: (список команд xrandr, ошибка). Одна команда — одна строка argv."""
    if mode == "clone":
        mode = "mirror"          # старое имя кнопки «Повторить на проекторе»
    if mode not in ARRANGEMENTS:
        return None, "Неизвестная раскладка."
    outs = _ordered(outputs)
    if not outs:
        return None, "Подключённых экранов не видно."
    if mode == "mirror":
        if len(outs) < 2:
            return None, "Повторить изображение не на чем: подключён один экран."
        common = set(outs[0]["modes"])
        for o in outs[1:]:
            common &= set(o["modes"])
        best = max(common, key=lambda m: m[0] * m[1]) if common else None
        m = _mode_str(best) if best else _current_mode(outs[0])
        if not m:
            return None, "У экранов нет общего разрешения."
        argv = ["xrandr"]
        for i, o in enumerate(outs):
            argv += ["--output", o["name"], "--mode", m]
            if i == 0:
                argv += ["--primary"]
            else:
                argv += ["--same-as", outs[0]["name"]]
        return [argv], None
    if mode == "extend":
        argv, prev = ["xrandr"], None
        for i, o in enumerate(outs):
            m = _current_mode(o)
            argv += ["--output", o["name"]]
            argv += ["--mode", m] if m else ["--auto"]
            if i == 0:
                argv += ["--primary", "--pos", "0x0"]
            else:
                argv += ["--right-of", prev]
            prev = o["name"]
        return [argv], None
    layout, err = plan_arrangement(outs, mode)
    if err:
        return None, err
    argv, err = plan_monitors(outs, layout)
    if err:
        return None, err
    return [argv], None

def _apply_argv(argv):
    code, _, errout = _run(argv, 30)
    if code != 0:
        lines = [l for l in errout.strip().splitlines() if l.strip()]
        return False, "Не получилось: " + (lines[-1] if lines else "ошибка xrandr")
    return True, "Готово."

def apply_monitors(layout):
    """Применяет раскладку: [{name, on, mode, x, y, primary}] — одним вызовом xrandr."""
    if not shutil.which("xrandr"):
        return False, "Не найдена программа xrandr."
    code, out, _ = _run(["xrandr", "--query"])
    if code != 0:
        return False, "xrandr не отвечает."
    argv, err = plan_monitors(parse_xrandr(out), layout or [])
    if err:
        return False, err
    return _apply_argv(argv)

def set_arrangement(mode):
    """Раскладка по кнопке: mirror / extend / internal / external."""
    if mode not in ARRANGEMENTS:
        return False, "Неизвестная раскладка."
    if not shutil.which("xrandr"):
        return False, "Не найдена программа xrandr."
    code, out, _ = _run(["xrandr", "--query"])
    if code != 0:
        return False, "xrandr не отвечает."
    outs = parse_xrandr(out)
    layout, err = plan_arrangement(outs, mode)
    if err:
        return False, err
    argv, err = plan_monitors(outs, layout)
    if err:
        return False, err
    return _apply_argv(argv)

def display_status():
    if not shutil.which("xrandr"):
        return {"available": False, "outputs": 0}
    code, out, _ = _run(["xrandr", "--query"])
    outs = parse_xrandr(out) if code == 0 else []
    return {"available": bool(outs), "outputs": len(outs), "names": [o["name"] for o in outs]}

def set_display(mode):
    """Старые кнопки «проектор»: clone, extend, external, internal — те же раскладки."""
    return set_arrangement(mode)

# ----------------------------------------------------------------------------- Bluetooth (bluetoothctl)

def _bt_available():
    return shutil.which("bluetoothctl") is not None

def _bt_info(mac):
    res = {"paired": False, "connected": False, "trusted": False}
    if not MAC_RE.match(mac or ""):
        return res
    code, out, _ = _run(["bluetoothctl", "info", mac], 6)
    if code != 0:
        return res
    res["paired"] = bool(re.search(r"Paired:\s*yes", out, re.I))
    res["connected"] = bool(re.search(r"Connected:\s*yes", out, re.I))
    res["trusted"] = bool(re.search(r"Trusted:\s*yes", out, re.I))
    return res

def bt_status():
    """Состояние адаптера и список устройств Bluetooth. Работает от обычного пользователя."""
    if not _bt_available():
        return {"available": False, "powered": False, "devices": [], "reason": "Не найдена программа bluetoothctl (пакет bluez)."}
    code, out, _ = _run(["bluetoothctl", "show"], 8)
    if code != 0:
        return {"available": False, "powered": False, "devices": [], "reason": "Bluetooth-адаптер не найден."}
    powered = bool(re.search(r"Powered:\s*yes", out, re.I))
    discoverable = bool(re.search(r"Discoverable:\s*yes", out, re.I))
    m = re.search(r"Controller\s+([0-9A-Fa-f:]{17})", out)
    adapter = m.group(1).upper() if m else ""
    devices = []
    code, out, _ = _run(["bluetoothctl", "devices"], 8)
    if code == 0:
        for line in out.splitlines():
            mm = re.match(r"^Device\s+([0-9A-Fa-f:]{17})\s+(.*)$", line.strip())
            if not mm:
                continue
            mac, name = mm.group(1).upper(), mm.group(2).strip()
            info = _bt_info(mac)
            devices.append({"mac": mac, "name": name or "Без имени", "paired": info["paired"], "connected": info["connected"], "trusted": info["trusted"]})
    devices.sort(key=lambda d: (not d["connected"], not d["paired"], d["name"].lower()))
    return {"available": True, "powered": powered, "discoverable": discoverable, "adapter": adapter, "devices": devices, "reason": ""}

def _bt_cmd(cmd, timeout):
    code, out, err = _run(cmd, timeout)
    text = (out + "\n" + err).strip()
    if code == 0 and "Failed" not in text and "not available" not in text.lower():
        return True, ""
    line = ""
    for l in text.splitlines():
        if "Failed" in l or "not available" in l.lower() or "Error" in l:
            line = l.strip()
            break
    return False, line or "ошибка bluetoothctl"

def bt_power(on):
    if not _bt_available():
        return False, "Не найдена программа bluetoothctl."
    ok, msg = _bt_cmd(["bluetoothctl", "power", "on" if on else "off"], 10)
    if not ok:
        return False, "Не удалось: " + msg
    return True, "Bluetooth включён." if on else "Bluetooth выключен."

def bt_scan(seconds=8):
    """Поиск устройств рядом. Возвращает (успех, сообщение); найденное потом читает bt_status."""
    if not _bt_available():
        return False, "Не найдена программа bluetoothctl."
    seconds = max(3, min(20, int(seconds)))
    try:
        subprocess.run(["bluetoothctl", "--timeout", str(seconds), "scan", "on"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                       timeout=seconds + 6)
        return True, "Поиск закончен."
    except (OSError, subprocess.SubprocessError):
        return False, "Не удалось запустить поиск устройств."

def bt_action(mac, action):
    """pair — сопрячь и подключить; connect / disconnect; trust — всегда доверять; remove — забыть."""
    if not _bt_available():
        return False, "Не найдена программа bluetoothctl."
    mac = (mac or "").upper()
    if not MAC_RE.match(mac):
        return False, "Недопустимый адрес устройства."
    if action not in ("pair", "connect", "disconnect", "trust", "remove"):
        return False, "Неизвестное действие."
    if action == "pair":
        ok, msg = _bt_cmd(["bluetoothctl", "pair", mac], 30)
        if not ok:
            return False, "Не удалось сопрячь: " + msg
        _run(["bluetoothctl", "trust", mac], 8)
        ok2, msg2 = _bt_cmd(["bluetoothctl", "connect", mac], 25)
        return (True, "Сопряжено и подключено.") if ok2 else (True, "Сопряжено. Подключить не удалось: " + msg2)
    if action == "connect":
        ok, msg = _bt_cmd(["bluetoothctl", "connect", mac], 25)
        return (True, "Подключено.") if ok else (False, "Не удалось подключить: " + msg)
    if action == "disconnect":
        ok, msg = _bt_cmd(["bluetoothctl", "disconnect", mac], 15)
        return (True, "Отключено.") if ok else (False, "Не удалось отключить: " + msg)
    if action == "trust":
        ok, msg = _bt_cmd(["bluetoothctl", "trust", mac], 10)
        return (True, "Устройство запомнено.") if ok else (False, "Не удалось: " + msg)
    ok, msg = _bt_cmd(["bluetoothctl", "remove", mac], 12)
    return (True, "Устройство забыто.") if ok else (False, "Не удалось забыть: " + msg)

# ----------------------------------------------------------------------------- окна настроек

SETTINGS = {
    "sound": [["cinnamon-settings", "sound"], ["pavucontrol"]],
    "display": [["cinnamon-settings", "display"], ["arandr"]],
    "network": [["cinnamon-settings", "network"], ["nm-connection-editor"]],
    "printers": [["system-config-printer"], ["cinnamon-settings", "printers"]],
    "bluetooth": [["blueman-manager"], ["cinnamon-settings", "bluetooth"]],
    "datetime": [["cinnamon-settings", "calendar"]],
    "mouse": [["cinnamon-settings", "mouse"]],
    "keyboard": [["cinnamon-settings", "keyboard"]],
    "all": [["cinnamon-settings"]],
    "software": [["mintinstall"]],
    "updates": [["mintupdate"]],
    "monitor": [["gnome-system-monitor"], ["mate-system-monitor"]],
}

def open_settings(name):
    """Открывает окно настроек по короткому имени (только из списка выше). Возвращает True, если что-то запустилось."""
    for cmd in SETTINGS.get(name, []):
        if shutil.which(cmd[0]):
            try:
                subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
                return True
            except OSError:
                continue
    return False

def internet_state():
    """full | limited | portal | none | unknown (NetworkManager сам проверяет, пускает ли сеть в интернет)."""
    code, out, _ = _run(["nmcli", "networking", "connectivity", "check"], 8)
    return out.strip() if code == 0 and out.strip() else "unknown"
