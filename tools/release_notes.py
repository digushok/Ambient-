"""Печатает описание выпуска для текущей версии (из version.json) или CHANGELOG целиком: --all."""
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
with open(os.path.join(ROOT, "version.json"), encoding="utf-8") as f:
    DATA = json.load(f)
VERSION = DATA["version"]
CHANGES = DATA["changes"]


def block(c):
    date = ".".join(reversed(c["date"].split("-")))
    return f"## {c['version']} — {date}\n\n" + "\n".join(f"- {i}" for i in c["items"]) + "\n"


def out(text):
    """С --out ФАЙЛ пишем в файл в UTF-8 (консоль Windows может не уметь кириллицу)."""
    if "--out" in sys.argv:
        with open(sys.argv[sys.argv.index("--out") + 1], "w", encoding="utf-8") as f:
            f.write(text + "\n")
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        print(text)


if "--all" in sys.argv:
    out("# История изменений\n\n" + "\n".join(block(c) for c in CHANGES))
elif "--check-tag" in sys.argv:
    tag = sys.argv[-1].lstrip("vV")
    if tag != VERSION:
        sys.exit(f"Метка v{tag} не совпадает с version = {VERSION} в version.json")
    print(f"Версия {VERSION} совпадает с меткой")
else:
    current = next((c for c in CHANGES if c["version"] == VERSION), None)
    if current is None:
        sys.exit(f"В version.json нет записи changes для версии {VERSION}")
    out("\n".join(f"- {i}" for i in current["items"]) + "\n\nСкачайте архив ниже, распакуйте и запустите AmbiHub.exe. "
        "Настройки сохранятся: они хранятся отдельно, в %AppData%\\AmbiHub.")
