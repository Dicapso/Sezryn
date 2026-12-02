"""Sezryn Python kernel: xanalar eyni ad sahəsində icra olunur, dəyişənlər qalır (Jupyter kimi).
Protokol: stdin-dən hər sətirdə JSON {"code", "cell"}; stdout-a JSON sətirləri {"t", "text"}.
Bu fayl yalnız istifadəçi "işə sal" basanda başladılır."""
import ast
import builtins
import io
import json
import os
import sys
import traceback

_out = sys.__stdout__
_in = sys.__stdin__


def emit(kind, text=None, **extra):
    message = {"t": kind}
    if text is not None:
        message["text"] = text
    message.update(extra)
    _out.write(json.dumps(message, ensure_ascii=False) + "\n")
    _out.flush()


class Stream(io.TextIOBase):
    def __init__(self, kind):
        self.kind = kind

    def write(self, text):
        if text:
            emit(self.kind, text)
        return len(text)

    def writable(self):
        return True

    def isatty(self):
        return False

    @property
    def encoding(self):
        return "utf-8"


def _input(prompt=""):
    prompt = str(prompt)
    emit("input", prompt)
    line = _in.readline()
    if not line:
        raise EOFError("giriş bağlandı")
    answer = json.loads(line).get("input")
    if answer is None:
        raise KeyboardInterrupt
    emit("out", prompt + answer + "\n")
    return answer


# Workers qovluğu yox, faylın öz qovluğu: python skript.py kimi
sys.path[0] = os.getcwd()
namespace = {"__name__": "__main__", "__builtins__": builtins}
builtins.input = _input
sys.stdout = Stream("out")
sys.stderr = Stream("err")
emit("ready", sys.version.split()[0])

while True:
    line = _in.readline()
    if not line:
        break
    request = json.loads(line)
    name = "<xana %s>" % request.get("cell", 1)
    try:
        tree = ast.parse(request["code"], name, "exec")
        last = tree.body.pop() if tree.body and isinstance(tree.body[-1], ast.Expr) else None
        exec(compile(tree, name, "exec"), namespace)
        if last is not None:
            value = eval(compile(ast.Expression(last.value), name, "eval"), namespace)
            if value is not None:
                emit("value", repr(value))
    except KeyboardInterrupt:
        emit("error", "Dayandırıldı")
    except SystemExit as e:
        emit("err", "Proqram exit(%s) ilə bitdi\n" % (e.code,))
    except BaseException:
        kind, value, tb = sys.exc_info()
        frames = [f for f in traceback.extract_tb(tb) if f.filename.startswith("<xana")]
        text = "".join(traceback.format_list(frames)) + "".join(traceback.format_exception_only(kind, value))
        line_no = frames[-1].lineno if frames else getattr(value, "lineno", None)
        emit("error", text, line=line_no)
    sys.stdout.flush()
    emit("done")
