"""Сеть SchoolShield: поиск компьютеров в локальной сети и вызовы их агента из Центра учителя.

Локальный сервер Центра учителя (server.py) вызывает функции отсюда. Ключ сети берётся из
/etc/schoolshield/config.json (раздел net) и целиком наружу не отдаётся: интерфейс получает только
отпечаток ключа, чтобы было видно, что ключ прочитан, но сам он по сети и в браузер не уходит.
Агента на управляемом компьютере запускает команда `schoolshield-teacher netagent`.
"""

import re

from . import netagent

_HOST_RE = re.compile(r"^\d{1,3}(\.\d{1,3}){3}$")

def _target(host, port):
    """Проверяет адрес и порт из запроса. Возвращает (host, port) или None."""
    if not isinstance(host, str):
        return None
    host = host.strip()
    if not _HOST_RE.match(host):
        return None
    try:
        port = int(port)
    except (TypeError, ValueError):
        port = netagent.DEFAULT_PORT
    if not (1 <= port <= 65535):
        port = netagent.DEFAULT_PORT
    return host, port

def _key():
    key, _port, _allow = netagent.net_settings()
    return key

def settings():
    """Что известно о ключе сети. Сам ключ не возвращается — только отпечаток."""
    key, port, allow = netagent.net_settings()
    return {
        "key_set": bool(key),
        "fingerprint": netagent.fingerprint(key) if key else "",
        "port": port,
        "allow_control": allow,
        "discovery_port": netagent.DISCOVERY_PORT,
    }

def scan(timeout=2.5):
    """Широковещательный поиск компьютеров SchoolShield в сети."""
    key = _key()
    return {"key_set": bool(key), "computers": netagent.discover(timeout, key or None)}

def status(host, port):
    """Состояние управляемого компьютера."""
    t = _target(host, port)
    if not t:
        return {"ok": False, "error": "Неверный адрес компьютера."}
    return netagent.call(t[0], t[1], _key(), "/api/status")

def log(host, port, n=40):
    """Последние строки журнала охраны управляемого компьютера."""
    t = _target(host, port)
    if not t:
        return {"ok": False, "error": "Неверный адрес компьютера."}
    n = max(1, min(400, int(n or 40)))
    return netagent.call(t[0], t[1], _key(), "/api/log?n=%d" % n)

def games(host, port, block):
    """Запретить или разрешить игры на управляемом компьютере."""
    t = _target(host, port)
    if not t:
        return {"ok": False, "error": "Неверный адрес компьютера."}
    return netagent.call(t[0], t[1], _key(), "/api/games", method="POST", body={"block": bool(block)})

def input_action(host, port, action):
    """Передать одно действие мыши или клавиатуры: {type: move|click|down|up|wheel|key|type, ...}."""
    t = _target(host, port)
    if not t:
        return {"ok": False, "error": "Неверный адрес компьютера."}
    if not isinstance(action, dict):
        return {"ok": False, "error": "Неверное действие."}
    return netagent.call(t[0], t[1], _key(), "/api/input", method="POST", body=action, timeout=8)

def screen(host, port, quality=60):
    """Снимок экрана управляемого компьютера: (bytes | None, mime, ошибка)."""
    t = _target(host, port)
    if not t:
        return None, "", "Неверный адрес компьютера."
    return netagent.fetch_screen(t[0], t[1], _key(), quality=quality)
