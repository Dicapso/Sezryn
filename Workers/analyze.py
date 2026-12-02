"""Statik yoxlama. İstifadəçi kodu heç vaxt icra və ya import edilmir."""
import ast, builtins, importlib, importlib.util, io, json, keyword, re, sys

# yalnız yan təsiri olmayan standart modulların üzvlərinə baxırıq
SAFE_MODULES = set("math cmath random os sys re json time datetime itertools functools collections statistics string pathlib".split())
TYPES = {ast.List: list, ast.ListComp: list, ast.Dict: dict, ast.DictComp: dict, ast.Set: set, ast.JoinedStr: str}
# Windows-da olmayan, amma düzgün adlar
PLATFORM_ONLY = set("""abc pidfd_open fork forkpty openpty ttyname setsid getuid geteuid getgid getegid setuid setgid getgroups setgroups
uname confstr sysconf statvfs chown lchown fchown chroot lchmod fchmod mkfifo mknod killpg setpgid getpgid getpgrp nice
wait3 wait4 sendfile splice listxattr getxattr setxattr register_at_fork set_blocking get_blocking sched_getaffinity
pipe2 SEEK_HOLE SEEK_DATA O_NOCTTY O_NONBLOCK O_CLOEXEC O_DIRECTORY O_NOFOLLOW O_SYNC WNOHANG tzset clock_gettime
CLOCK_MONOTONIC ps1 ps2 last_value last_type last_traceback frozen real_prefix""".split())
KEYWORDS = [k for k in keyword.kwlist if len(k) > 1]
MESSAGES = {
    "expected ':'": "İki nöqtə (:) çatışmır",
    "expected an indented block": "Bu blokun içi boşluqla içəri çəkilməlidir",
    "unexpected indent": "Sətrin əvvəlində artıq boşluq var",
    "unindent does not match": "Boşluqların sayı yuxarıdakı bloka uyğun deyil",
    "unterminated string": "Dırnaq bağlanmayıb",
    "was never closed": "Mötərizə bağlanmayıb",
    "Maybe you meant '=='": "Müqayisə üçün == yazılmalıdır",
    "Missing parentheses in call to 'print'": "print mötərizə ilə yazılmalıdır",
    "invalid syntax": "Sintaksis səhvi",
}


def distance(a, b):
    older, old = None, list(range(len(b) + 1))
    for i in range(1, len(a) + 1):
        row = [i] + [0] * len(b)
        for j in range(1, len(b) + 1):
            row[j] = min(old[j] + 1, row[j-1] + 1, old[j-1] + (a[i-1] != b[j-1]))
            if i > 1 and j > 1 and a[i-1] == b[j-2] and a[i-2] == b[j-1]:
                row[j] = min(row[j], older[j-2] + 1)
        older, old = old, row
    return old[-1]


def similar(word, pool):
    if len(word) < 2:
        return []
    limit = 1 if len(word) <= 4 else 2 if len(word) <= 8 else 3
    found = []
    for w in set(pool):
        if w != word and len(w) > 1 and abs(len(w) - len(word)) <= limit:
            score = distance(word.lower(), w.lower())
            if score <= limit:
                found.append((score, distance(word, w), abs(len(w) - len(word)), w))
    return [x[-1] for x in sorted(found)[:3]]


def offsets(text):
    result = [0]
    for line in io.StringIO(text, newline="").readlines():
        result.append(result[-1] + len(line))
    return result


def line_at(text, number):
    lines = text.split("\n")
    return lines[number - 1].rstrip("\r") if 0 < number <= len(lines) else ""


def error_line(text):
    try:
        ast.parse(text)
    except SyntaxError as e:
        return e.lineno or 0
    return 10 ** 9


def syntax_problem(text, code, error):
    number = min(max(error.lineno or 1, 1), text.count("\n") + 1)
    base = offsets(text)
    start = base[min(number - 1, len(base) - 1)]
    line, masked = line_at(text, number), line_at(code, number)
    body = masked.rstrip()
    msg = error.msg
    column = min(max((error.offset or 1) - 1, 0), max(len(line) - 1, 0))
    item = dict(start=start + column, length=1, options=[], safe=True,
                message=next((az for en, az in MESSAGES.items() if en in msg), "Sintaksis səhvi: " + msg))

    def suggest(at, length, options, message=None, title=None, safe=True):
        item.update(start=start + at, length=length, options=options, title=title, safe=safe)
        if message:
            item["message"] = message
        return item

    old_print = re.match(r"(\s*)print\s+(.+?)\s*$", line)
    if "Missing parentheses" in msg and old_print:
        at = len(old_print[1])
        return suggest(at, len(line) - at, ["print(%s)" % old_print[2]])

    for pattern, good in ((r"&&", "and"), (r"\|\|", "or"), (r"===", "=="), (r"!==", "!="),
                          (r"\belse\s+if\b", "elif"), (r"=<", "<="), (r"!(?!=)", "not ")):
        m = re.search(pattern, masked)
        if m:
            return suggest(m.start(), len(m[0]), [good], "“%s” Python-da belə yazılmır" % m[0])

    for m in re.finditer(r"[^\W\d]\w*", masked):
        if keyword.iskeyword(m[0]):
            continue
        options = []
        for word in similar(m[0], KEYWORDS):
            changed = text[:start + m.start()] + word + text[start + m.end():]
            end = start + len(body) + len(word) - len(m[0])
            # iki nöqtə də unudula bilər: dfe f()
            if error_line(changed) > number or error_line(changed[:end] + ":" + changed[end:]) > number:
                options.append(word)
        if options:
            return suggest(m.start(), len(m[0]), options, "“%s” açar sözü səhv yazılıb" % m[0])

    if "expected ':'" in msg and body:
        return suggest(len(body), 0, [":"], title="“:” əlavə et")
    if "Maybe you meant '=='" in msg:
        m = re.search(r"(?<![=!<>])=(?!=)", masked)
        if m:
            return suggest(m.start(), 1, ["=="])
    if "expected an indented block" in msg and line.strip():
        space = len(line) - len(line.lstrip())
        return suggest(0, space, [" " * (space + 4)], title="Sətri içəri çək")
    if "unexpected indent" in msg:
        previous = next((p for p in reversed(text.split("\n")[:number - 1]) if p.strip()), "")
        return suggest(0, len(line) - len(line.lstrip()), [previous[:len(previous) - len(previous.lstrip())]],
                       title="Boşluğu düzəlt", safe=False)
    return item


def bindings(node):
    """Scope-un öz adları; daxili funksiyalara girmir."""
    names = set()
    todo = list(ast.iter_child_nodes(node))
    while todo:
        n = todo.pop()
        if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            names.add(n.name)
            continue
        if isinstance(n, ast.Name) and not isinstance(n.ctx, ast.Load):
            names.add(n.id)
        elif isinstance(n, ast.arg):
            names.add(n.arg)
        elif isinstance(n, ast.alias):
            names.add((n.asname or n.name).split(".")[0])
        elif isinstance(n, (ast.Global, ast.Nonlocal)):
            names.update(n.names)
        elif isinstance(n, (ast.ExceptHandler, ast.MatchAs, ast.MatchStar)) and n.name:
            names.add(n.name)
        elif isinstance(n, ast.MatchMapping) and n.rest:
            names.add(n.rest)
        todo.extend(ast.iter_child_nodes(n))
    return names


def name_problems(text, tree):
    base = offsets(text)
    found, modules, types = [], {}, {}
    standard = set(dir(builtins)) | {"__file__", "__builtins__", "__path__", "__annotations__"}

    def position(line, byte_col):
        return base[line - 1] + len(line_at(text, line).encode("utf-8")[:byte_col].decode("utf-8", "ignore"))

    def report(start, word, message, pool):
        options = similar(word, pool)
        found.append(dict(start=start, length=len(word), message=message, options=options, safe=len(options) == 1))

    star = False
    stores = {}
    shared = set()
    for n in ast.walk(tree):
        if isinstance(n, ast.Global):
            shared.update(n.names)
        elif isinstance(n, ast.ClassDef) and any(
                (d.id if isinstance(d, ast.Name) else getattr(d, "attr", None)) == "global_enum" for d in n.decorator_list):
            # @enum.global_enum üzvləri modulun qlobal adlarına çevirir
            shared.update(t.id for a in n.body if isinstance(a, ast.Assign) for t in a.targets if isinstance(t, ast.Name))
        elif isinstance(n, ast.Name) and n.id in ("globals", "exec"):
            star = True  # adlar icra zamanı yaranır
        if isinstance(n, ast.Import):
            for a in n.names:
                if a.name in SAFE_MODULES:
                    modules[a.asname or a.name] = importlib.import_module(a.name)
                elif a.name.isidentifier() and not a.name.startswith("_") and importlib.util.find_spec(a.name) is None:
                    options = similar(a.name, SAFE_MODULES)[:1]
                    if options and distance(a.name, options[0]) == 1:
                        found.append(dict(start=position(a.lineno, a.col_offset), length=len(a.name), warning=True,
                                          message="“%s” modul adı səhv ola bilər" % a.name, options=options, safe=False))
        elif isinstance(n, ast.ImportFrom):
            star = star or any(a.name == "*" for a in n.names)
        elif isinstance(n, ast.Name) and not isinstance(n.ctx, ast.Load):
            stores[n.id] = stores.get(n.id, 0) + 1
        elif isinstance(n, ast.arg):
            stores[n.arg] = stores.get(n.arg, 0) + 1
    for n in ast.walk(tree):
        if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name):
            kind = str if isinstance(n.value, ast.Constant) and isinstance(n.value.value, str) else TYPES.get(type(n.value))
            if kind and stores.get(n.targets[0].id) == 1:
                types[n.targets[0].id] = kind

    def visit(node, visible):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.Lambda)):
            visible = visible | bindings(node)
        elif isinstance(node, ast.ClassDef):
            visible = visible | bindings(node) | {"__class__"}
        if isinstance(node, ast.Name) and isinstance(node.ctx, ast.Load):
            if not star and node.id not in visible and node.id not in standard:
                special = {"true": "True", "false": "False", "null": "None"}.get(node.id)
                report(position(node.lineno, node.col_offset), node.id, "“%s” adı tanınmır" % node.id,
                       [special] if special else visible | standard | {"True", "False", "None"})
                if special:
                    found[-1].update(options=[special], safe=True)
        elif isinstance(node, ast.Attribute):
            v, owner = node.value, None
            if isinstance(v, ast.Name):
                owner = modules.get(v.id) or types.get(v.id)
            elif isinstance(v, ast.Constant) and isinstance(v.value, str):
                owner = str
            if (owner and isinstance(node.ctx, ast.Load) and not hasattr(owner, node.attr)
                    and not node.attr.startswith("_") and node.attr not in PLATFORM_ONLY):
                pool = [a for a in dir(owner) if not a.startswith("_")]
                # os/sys/time üzvləri platformadan asılıdır: yalnız bir hərflik səhvi göstəririk
                if getattr(owner, "__name__", "") in ("os", "sys", "time") and not any(
                        distance(node.attr, a) <= 1 for a in pool):
                    return visit(node.value, visible)
                end = position(node.end_lineno, node.end_col_offset)
                report(end - len(node.attr), node.attr, "“%s” daxilində “%s” yoxdur" % (owner.__name__, node.attr),
                       [a for a in dir(owner) if not a.startswith("_")])
        for child in ast.iter_child_nodes(node):
            visit(child, visible)

    visit(tree, bindings(tree) | shared)
    return found


def analyze(text, code):
    found, edits = [], []

    def original(pos):
        # düzəlişlər ardıcıl tətbiq olunub, tərsinə qayıdırıq
        for at, old, new in reversed(edits):
            if pos >= at + new:
                pos += old - new
            elif pos > at:
                pos = at
        return pos

    def keep(item):
        a, b = original(item["start"]), original(item["start"] + item["length"])
        found.append(dict(item, start=a, length=max(0, b - a)))

    # hər sintaksis səhvini virtual düzəldib növbətini axtarırıq
    for _ in range(25):
        try:
            tree = ast.parse(text)
        except SyntaxError as e:
            item = syntax_problem(text, code, e)
            keep(item)
            if not item["options"]:
                break
            s, n, good = item["start"], item["length"], item["options"][0]
            text, code = text[:s] + good + text[s+n:], code[:s] + good + code[s+n:]
            edits.append((s, n, len(good)))
            continue
        for item in name_problems(text, tree):
            keep(item)
        break
    return found


def run(request):
    source = request["text"]
    result = analyze(source, request["code"])
    # C# UTF-16, Python isə code point sayır
    if any(ord(c) > 0xFFFF for c in source):
        for r in result:
            a = len(source[:r["start"]].encode("utf-16-le")) // 2
            b = len(source[:r["start"] + r["length"]].encode("utf-16-le")) // 2
            r.update(start=a, length=b - a)
    return result


if __name__ == "__main__":
    print(json.dumps(run(json.load(sys.stdin))))
