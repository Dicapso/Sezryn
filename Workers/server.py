"""Daimi analiz serveri: analyze.py və complete.py bir dəfə yüklənir, hər sorğu üçün yeni proses açılmır.
Protokol: stdin-dən hər sətirdə JSON {"op": "analyze"|"complete", ...}; stdout-a hər sətirdə bir JSON cavab.
İstifadəçi kodu heç vaxt icra və ya import edilmir."""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I rejimində skript qovluğu yolda deyil
import analyze  # noqa: E402
import complete  # noqa: E402

_out = sys.stdout
# modul import edəndə təsadüfi print protokolu pozmasın
sys.stdout = sys.stderr


def handle(request):
    op = request.pop("op")
    if op == "analyze":
        return analyze.run(request)
    if op == "complete":
        return complete.complete(request["text"], request["code"], request["before"], request["line"], request["explicitly"])
    raise ValueError(f"naməlum əməliyyat: {op}")


for line in sys.stdin:
    if not line.strip():
        continue
    try:
        reply = {"ok": handle(json.loads(line))}
    except Exception as e:  # noqa: BLE001 - xəta cavab kimi qayıdır, server yaşamağa davam edir
        reply = {"error": f"{type(e).__name__}: {e}"}
    _out.write(json.dumps(reply) + "\n")
    _out.flush()
