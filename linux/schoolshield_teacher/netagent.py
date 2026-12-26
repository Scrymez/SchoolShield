"""Сетевой агент SchoolShield и поиск компьютеров в локальной сети.

Агент (запускается в сеансе пользователя: `schoolshield-teacher netagent`) отвечает на широковещательный
поиск по UDP и слушает HTTP на порту из конфига. Каждый запрос обязан нести общий ключ сети в заголовке
X-SS-Key; без него — 403. Ключ лежит в /etc/schoolshield/config.json:
    {"net": {"key": "длинная-фраза", "port": 47841, "allow_control": true}}

Что умеет: состояние компьютера, последние строки журнала охраны, запрет игр, снимок экрана и ввод
мыши/клавиатуры (как в AnyDesk, только в локальной сети). Фильтр 18+ меняется только на самом компьютере
через pkexec — в сетевом запросе пароль ввести негде, поэтому вызов честно вернёт отказ.
"""

import hashlib
import io
import json
import os
import secrets
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from . import VERSION, apply as apply_mod, config, guard, paths, remote

DISCOVERY_PORT = 47840
DISCOVERY_MAGIC = b"SS-DISCOVER-1"
DEFAULT_PORT = 47841
KEY_HEADER = "X-SS-Key"

# --------------------------------------------------------------------------- ключ

def net_settings(cfg=None):
    """Ключ, порт и разрешён ли удалённый ввод — из /etc/schoolshield/config.json, раздел net."""
    cfg = cfg or config.load()
    block = cfg.get("net") if isinstance(cfg.get("net"), dict) else {}
    key = str(block.get("key") or "").strip()
    try:
        port = int(block.get("port") or DEFAULT_PORT)
    except (TypeError, ValueError):
        port = DEFAULT_PORT
    if not (1024 <= port <= 65535):
        port = DEFAULT_PORT
    allow = block.get("allow_control")
    allow = True if allow is None else bool(allow)
    return key, port, allow

def fingerprint(key):
    """Короткий отпечаток ключа: по нему консоль понимает, что ключ подходит, не рассылая сам ключ."""
    return hashlib.sha256(("schoolshield-net:" + key).encode("utf-8")).hexdigest()[:10]

# --------------------------------------------------------------------------- агент: UDP-поиск

class DiscoveryResponder(object):
    def __init__(self, name, port, fp):
        self.name = name
        self.port = port
        self.fp = fp
        self._sock = None
        self._stop = threading.Event()

    def start(self):
        try:
            s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            s.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
            s.bind(("", DISCOVERY_PORT))
            s.settimeout(1.0)
        except OSError as e:
            return False, str(e)
        self._sock = s
        threading.Thread(target=self._loop, name="ss-discovery", daemon=True).start()
        return True, ""

    def stop(self):
        self._stop.set()
        if self._sock is not None:
            try:
                self._sock.close()
            except OSError:
                pass

    def _loop(self):
        cfg = config.load()
        edition = str(cfg.get("edition") or "teacher")
        while not self._stop.is_set():
            try:
                data, addr = self._sock.recvfrom(512)
            except socket.timeout:
                continue
            except OSError:
                break
            if data.strip() != DISCOVERY_MAGIC:
                continue
            answer = json.dumps({
                "ss": 1, "name": self.name, "version": VERSION, "edition": edition,
                "port": self.port, "fp": self.fp,
            }, ensure_ascii=False).encode("utf-8")
            try:
                self._sock.sendto(answer, addr)
            except OSError:
                continue

# --------------------------------------------------------------------------- агент: HTTP

class NetState(object):
    """Что агент знает о компьютере. Ключ хранится в памяти как байты для сравнения без утечки времени."""

    def __init__(self, key, port, allow_control):
        self.key = key.encode("utf-8")
        self.port = port
        self.allow_control = allow_control
        self.fp = fingerprint(key)
        self.name = socket.gethostname()

def _status(state):
    cfg = config.load()
    prefs = config.load_prefs()
    try:
        st = apply_mod.status()
    except Exception as e:  # статус не должен ронять ответ агента
        st = {"error": str(e)}
    w, h = remote.screen_size()
    _key, _port, allow = net_settings(cfg)
    return {
        "name": socket.gethostname(),
        "version": VERSION,
        "platform": "linux",
        "edition": str(cfg.get("edition") or "teacher"),
        "applied": bool(st.get("applied")),
        "dns": st.get("dns_provider"),
        "dns_live": bool(st.get("dns_live")),
        "guard_running": guard.is_running(),
        "block_games": bool(prefs.get("block_games")),
        "screen": bool(w and h),
        "screen_width": w,
        "screen_height": h,
        "control_available": remote.control_available(),
        "allow_control": allow,
        "time": int(time.time()),
    }

def make_handler(state):
    class Handler(BaseHTTPRequestHandler):
        server_version = "SchoolShieldNet/" + VERSION
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def _send(self, code, obj):
            body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)

        def _send_bytes(self, code, data, ctype, extra=None):
            self.send_response(code)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(data)))
            self.send_header("Cache-Control", "no-store")
            for k, v in (extra or {}).items():
                self.send_header(k, v)
            self.end_headers()
            try:
                self.wfile.write(data)
            except (BrokenPipeError, ConnectionResetError):
                pass

        def _key_ok(self):
            got = (self.headers.get(KEY_HEADER) or "").encode("utf-8")
            return bool(got) and secrets.compare_digest(got, state.key)

        def _json_body(self):
            try:
                n = int(self.headers.get("Content-Length", "0"))
                if n <= 0 or n > 65536:
                    return {}
                data = json.loads(self.rfile.read(n).decode("utf-8"))
                return data if isinstance(data, dict) else {}
            except (ValueError, OSError):
                return {}

        def do_GET(self):
            if not self._key_ok():
                return self._send(403, {"ok": False, "error": "Неверный ключ сети."})
            path, _, qs = self.path.partition("?")
            try:
                if path == "/api/ping":
                    return self._send(200, {"ok": True, "name": state.name, "fp": state.fp})
                if path == "/api/status":
                    return self._send(200, {"ok": True, "status": _status(state)})
                if path == "/api/log":
                    n = 40
                    if "n=" in qs:
                        try:
                            n = max(1, min(400, int(qs.split("n=", 1)[1].split("&", 1)[0])))
                        except ValueError:
                            n = 40
                    log_path = os.path.join(paths.user_state_dir(), "guard.log")
                    lines = []
                    try:
                        with io.open(log_path, encoding="utf-8", errors="replace") as f:
                            lines = f.read().splitlines()[-n:]
                    except (IOError, OSError):
                        lines = []
                    return self._send(200, {"ok": True, "lines": lines})
                if path == "/api/screen":
                    quality = 60
                    if "q=" in qs:
                        try:
                            quality = int(qs.split("q=", 1)[1].split("&", 1)[0])
                        except ValueError:
                            quality = 60
                    data, mime, err = remote.capture(quality=quality, max_width=1280)
                    if data is None:
                        return self._send(503, {"ok": False, "error": err})
                    w, h = remote.screen_size()
                    return self._send_bytes(200, data, mime, {"X-SS-Screen": "%dx%d" % (w, h)})
            except Exception as e:
                return self._send(500, {"ok": False, "error": str(e)})
            return self._send(404, {"ok": False, "error": "Неизвестный запрос."})

        def do_POST(self):
            if not self._key_ok():
                return self._send(403, {"ok": False, "error": "Неверный ключ сети."})
            path = self.path.split("?", 1)[0]
            body = self._json_body()
            try:
                if path == "/api/games":
                    prefs = config.load_prefs()
                    prefs["block_games"] = bool(body.get("block"))
                    config.save_prefs(prefs)
                    remote.log("игры: " + ("запрещены" if prefs["block_games"] else "разрешены") + " с консоли администратора")
                    return self._send(200, {"ok": True, "status": _status(state)})
                if path == "/api/filter":
                    action = "apply" if bool(body.get("on")) else "remove"
                    return self._send(200, {"ok": False, "error": "Фильтр 18+ меняется только на самом компьютере: "
                                                                   "в Центре учителя, раздел «Защита 18+».",
                                            "needs_local": True, "wanted": action})
                if path == "/api/update":
                    return self._send(200, {"ok": False, "error": "Обновление ставится на самом компьютере: "
                                                                   "Центр учителя → Настройки → Обновления.",
                                            "needs_local": True})
                if path == "/api/input":
                    _key, _port, allow = net_settings()
                    if not allow:
                        return self._send(403, {"ok": False, "error": "Управление с консоли выключено в настройках "
                                                                       "этого компьютера (net.allow_control=false)."})
                    ok, err = remote.apply_input(body)
                    if ok:
                        remote.log("ввод с консоли администратора: " + str(body.get("type") or "?"))
                    return self._send(200, {"ok": bool(ok), "error": err})
            except Exception as e:
                return self._send(500, {"ok": False, "error": str(e)})
            return self._send(404, {"ok": False, "error": "Неизвестный запрос."})

    return Handler

def run_agent():
    key, port, allow = net_settings()
    if not key:
        sys.stderr.write(
            "Ключ сети не задан. Впишите его в /etc/schoolshield/config.json:\n"
            '  "net": {"key": "длинная-фраза", "port": %d, "allow_control": true}\n'
            "и запустите снова: schoolshield-teacher netagent\n" % DEFAULT_PORT)
        return 2
    state = NetState(key, port, allow)
    responder = DiscoveryResponder(state.name, port, state.fp)
    ok, err = responder.start()
    if not ok:
        sys.stderr.write("Не удалось занять UDP-порт %d для поиска: %s\n" % (DISCOVERY_PORT, err))
    try:
        httpd = ThreadingHTTPServer(("0.0.0.0", port), make_handler(state))
    except OSError as e:
        responder.stop()
        sys.stderr.write("Не удалось открыть порт %d: %s\n" % (port, e))
        return 2
    httpd.daemon_threads = True
    print("Агент SchoolShield слушает порт %d, поиск по UDP %d. Удалённый ввод: %s." % (
        port, DISCOVERY_PORT, "разрешён" if allow else "выключен в настройках"), flush=True)
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        responder.stop()
        httpd.shutdown()
    return 0

# --------------------------------------------------------------------------- клиент: поиск и запросы

def broadcast_targets():
    """Куда слать поиск: общий широковещательный адрес и свой сегмент."""
    targets = {"255.255.255.255"}
    try:
        host = socket.gethostbyname(socket.gethostname())
        parts = host.split(".")
        if len(parts) == 4 and not host.startswith("127."):
            targets.add(".".join(parts[:3] + ["255"]))
    except OSError:
        pass
    return sorted(targets)

def discover(timeout=2.5, key=None):
    """Ищет компьютеры SchoolShield в локальной сети. Возвращает список словарей."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
    sock.settimeout(0.3)
    found = {}
    deadline = time.time() + max(0.5, timeout)
    wanted_fp = fingerprint(key) if key else ""
    try:
        next_send = 0.0
        while time.time() < deadline:
            now = time.time()
            if now >= next_send:
                for t in broadcast_targets():
                    try:
                        sock.sendto(DISCOVERY_MAGIC, (t, DISCOVERY_PORT))
                    except OSError:
                        pass
                next_send = now + 0.6
            try:
                data, addr = sock.recvfrom(2048)
            except socket.timeout:
                continue
            except OSError:
                break
            try:
                info = json.loads(data.decode("utf-8", "replace"))
            except ValueError:
                continue
            if not isinstance(info, dict) or info.get("ss") != 1:
                continue
            host = addr[0]
            found[host] = {
                "host": host, "name": str(info.get("name") or host), "version": str(info.get("version") or ""),
                "edition": str(info.get("edition") or ""), "port": int(info.get("port") or DEFAULT_PORT),
                "fp": str(info.get("fp") or ""), "key_ok": (not wanted_fp) or info.get("fp") == wanted_fp,
            }
    finally:
        try:
            sock.close()
        except OSError:
            pass
    return sorted(found.values(), key=lambda r: r["name"].lower())

def call(host, port, key, path, method="GET", body=None, timeout=6):
    """Запрос к агенту. Возвращает dict; при ошибке — {"ok": False, "error": ...}."""
    url = "http://%s:%d%s" % (host, int(port), path)
    data = None
    headers = {KEY_HEADER: key or ""}
    if body is not None:
        data = json.dumps(body, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json; charset=utf-8"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            raw = r.read(400000)
            screen = r.headers.get("X-SS-Screen") or ""
        obj = json.loads(raw.decode("utf-8", "replace"))
        if isinstance(obj, dict) and screen:
            obj["_screen"] = screen
        return obj if isinstance(obj, dict) else {"ok": False, "error": "Странный ответ."}
    except urllib.error.HTTPError as e:
        if e.code == 403:
            return {"ok": False, "error": "Компьютер отклонил ключ сети."}
        try:
            obj = json.loads(e.read().decode("utf-8", "replace"))
            if isinstance(obj, dict):
                obj.setdefault("ok", False)
                return obj
        except (ValueError, OSError):
            pass
        return {"ok": False, "error": "Ответ %d" % e.code}
    except (urllib.error.URLError, socket.timeout, OSError, ValueError) as e:
        return {"ok": False, "error": str(e)}

def fetch_screen(host, port, key, quality=60, timeout=8):
    """Снимок экрана с управляемого компьютера. Возвращает (bytes | None, mime, ошибка)."""
    url = "http://%s:%d/api/screen?q=%d" % (host, int(port), int(quality))
    req = urllib.request.Request(url, headers={KEY_HEADER: key or ""})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            data = r.read(4000000)
            ctype = r.headers.get("Content-Type") or "image/jpeg"
        if data[:2] == b"\xff\xd8" or data[:8] == b"\x89PNG\r\n\x1a\n":
            return data, ctype, ""
        return None, "", "Пустой ответ."
    except urllib.error.HTTPError as e:
        if e.code == 403:
            return None, "", "Компьютер отклонил ключ сети."
        try:
            obj = json.loads(e.read().decode("utf-8", "replace"))
            return None, "", str(obj.get("error") or ("Ответ %d" % e.code))
        except (ValueError, OSError):
            return None, "", "Ответ %d" % e.code
    except (urllib.error.URLError, socket.timeout, OSError) as e:
        return None, "", str(e)

def scan_cli(argv):
    """schoolshield-teacher scan [--key КЛЮЧ] [--seconds 2.5] — список из терминала."""
    key, _port, _allow = net_settings()
    timeout = 2.5
    i = 0
    while i < len(argv):
        if argv[i] == "--key" and i + 1 < len(argv):
            key = argv[i + 1]
            i += 2
        elif argv[i] == "--seconds" and i + 1 < len(argv):
            try:
                timeout = float(argv[i + 1])
            except ValueError:
                pass
            i += 2
        else:
            i += 1
    found = discover(timeout, key or None)
    if not found:
        print("Компьютеров SchoolShield в сети не найдено.")
        return 1
    for r in found:
        mark = "ключ верный" if r["key_ok"] else "ключ НЕ подходит"
        print("%-15s  %-22s  версия %-8s  редакция %-7s  %s" % (
            r["host"], r["name"], r["version"] or "?", r["edition"] or "?", mark))
    return 0

def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    if argv and argv[0] == "scan":
        return scan_cli(argv[1:])
    return run_agent()

if __name__ == "__main__":
    sys.exit(main())
