#!/usr/bin/env python3
# Статические проверки безопасности SchoolShield: пути, диалоги, окна. Запускается на любой ОС, без Windows.
import io, os, sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
S = os.path.join(ROOT, "src", "SchoolShield")

def read(rel):
    return io.open(os.path.join(ROOT, rel), encoding="utf-8").read()

fails = 0
def need(cond, text):
    global fails
    print(("ok   " if cond else "FAIL ") + text)
    if not cond:
        fails += 1

dlg = read("src/SchoolShield/OwnFileDialogForm.cs")
need("RootOf(folder) == null) return;" in dlg, "Navigate: выход за разрешённые папки запрещён")
need("if (root.ReadOnly)" in dlg, "Сохранить: только чтение не перезаписывается")
need("DialogLogic.CheckSaveName" in dlg, "Сохранить: имя и тип проверяются DialogLogic")
need("FileFilter.Allowed" in dlg and "FileFilter.IsHidden" in dlg, "Список: только разрешённые учебные файлы")
need("RootOf(Path.GetDirectoryName(path)) == null" in dlg, "Сохранить: конечный путь проверяется по корням")
need("RootOf(p) == null || !FileFilter.Allowed(p, cfg)" in dlg, "Открыть: выбранный файл проверяется по корням и фильтру")
need("FileRoots.ResolveAll(cfg)" in dlg, "Список мест: только FileRoots.ResolveAll (разрешённые папки и USB)")

proxy = read("src/SchoolShield/FileDialogProxy.cs")
need('#32770' in proxy, "Перехват диалогов: только окна класса #32770")
need("DialogLogic.ModeOf" in proxy, "Перехват: режим окна определяется по кнопке")
need("if (!cfg.OwnFileDialogs || State.Privileged || State.Soft) return;" in proxy, "Перехват выключается в привилегированном и пробном режиме")
need("Restore(d.Dlg, origEx);" in proxy and "стандартное окно возвращено" in proxy, "Ошибка перехвата возвращает стандартное окно (fail open к политикам)")

main = read("src/SchoolShield/MainForm.cs")
need("Array.IndexOf(Guard.Untouchable, exe) < 0" in main, "Разворачивание: защищённые процессы не трогаются")
need("Native.IsWindowVisible(fg)" in main and "Native.GetWindow(fg, Native.GW_OWNER) == IntPtr.Zero" in main, "Разворачивание: только видимые самостоятельные окна")
need("SetImmersive(!immersive)" in main, "F11/кнопка: своё окно — полноэкранный вид лаунчера")

dock = read("src/SchoolShield/DockForm.cs")
need("ToggleActiveWindow" in dock, "Кнопка разворачивания есть в доке")

cfg = read("src/SchoolShield/Config.cs")
for w in ("этот компьютер", "проводник", "панель управления", "recycle bin"):
    need(w in cfg, "Скрытые системные элементы каталога: " + w)

brow = read("src/SchoolShield/BrowserPanel.cs")
need(brow.count("policy.Check(") >= 4, "Встроенный браузер: политика проверяется на навигации, фреймах и новых окнах")
need("if (!e.IsUserInitiated) return;" in brow, "Всплывающие окна без действия пользователя не открываются")
need("e.Cancel = true;" in brow and "Ui.Violation(ViolationKind.Download" in brow, "Скачивания блокируются с сообщением")

# вкладки WebView2 (2.14.1)
need("if (tabs.Count == 1) { StartTab(t); }" not in brow, "Вкладки: StartTab не только для первой вкладки")
need("else EnsureStarted();" in brow, "Вкладки: новая вкладка запускает среду при необходимости")
need(brow.count("Configure(t)") >= 1 and "policy.Check(" in brow, "Вкладки: у каждой вкладки своя политика")
need("SwitchTab(tabs[Math.Max(0, Math.Min(idx, tabs.Count - 1))])" in brow, "Вкладки: закрытие переключает на соседнюю")

print("\nИтого:", "OK" if fails == 0 else str(fails) + " FAIL")
sys.exit(1 if fails else 0)
