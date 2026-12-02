"""Tamamlama. İstifadəçi kodu icra olunmur; import yalnız analyze.py-dəki təhlükəsiz siyahıdan."""
import ast, builtins, importlib, importlib.util, inspect, json, keyword, os, re, sys, types

_spec = importlib.util.spec_from_file_location("kd_analyze", os.path.join(os.path.dirname(os.path.abspath(__file__)), "analyze.py"))
analyze = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(analyze)

SAFE = analyze.SAFE_MODULES
BUILTIN_TYPES = {name: getattr(builtins, name) for name in
                 "str int float bool bytes bytearray list dict set frozenset tuple complex range".split()}
RETURNS = {"input": str, "repr": str, "sorted": list, "len": int}
WORD = r"[^\W\d]\w*"


def parse(text, line, indent):
    """Kursor olan sətir yarımçıqdır, onu pass ilə əvəz edirik."""
    lines = text.replace("\r\n", "\n").split("\n")
    index = min(line - 1, len(lines) - 1)
    head, tail = lines[:index], lines[index + 1:]
    for attempt in (head + [indent + "pass"] + tail, head + [indent + "pass"], lines,
                    head + [indent + "    pass"] + tail, head):
        try:
            return ast.parse("\n".join(attempt))
        except (SyntaxError, ValueError):
            continue
    return ast.parse("")


def scopes(tree, line, column):
    found = []
    for node in ast.walk(tree):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            end = max(node.end_lineno, line if column > node.col_offset and node.end_lineno == line - 1 else 0)
            if node.lineno < line <= end and column > node.col_offset:
                found.append(node)
    return sorted(found, key=lambda n: n.lineno)


def describe(name, value, owner=""):
    if inspect.ismodule(value):
        return ("module", "modul")
    if inspect.isclass(value):
        kind = "type"
    elif callable(value):
        kind = "method"
    else:
        return ("member", type(value).__name__)
    try:
        detail = name + str(inspect.signature(value))
    except (ValueError, TypeError):
        detail = name + "(...)"
    return (kind, (owner + "." if owner else "") + detail[:200])


def members(owner, owner_name):
    result = []
    for name in dir(owner):
        if name.startswith("_"):
            continue
        try:
            kind, detail = describe(name, getattr(owner, name), owner_name)
        except Exception:
            kind, detail = "member", name
        result.append(dict(label=name, kind=kind, detail=detail, priority=0))
    return result


def class_members(tree, cls, seen=()):
    result = {}
    for node in cls.body:
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            args = ", ".join(a.arg for a in node.args.args if a.arg not in ("self", "cls"))
            is_property = any(isinstance(d, ast.Name) and d.id == "property" for d in node.decorator_list)
            if not node.name.startswith("__"):
                result[node.name] = ("member" if is_property else "method", "%s.%s(%s)" % (cls.name, node.name, args))
            for sub in ast.walk(node):
                if (isinstance(sub, ast.Attribute) and isinstance(sub.ctx, ast.Store)
                        and isinstance(sub.value, ast.Name) and sub.value.id == "self"):
                    result.setdefault(sub.attr, ("member", "%s.%s" % (cls.name, sub.attr)))
        elif isinstance(node, (ast.Assign, ast.AnnAssign)):
            for target in node.targets if isinstance(node, ast.Assign) else [node.target]:
                if isinstance(target, ast.Name):
                    result[target.id] = ("member", "%s.%s" % (cls.name, target.id))
    for base in cls.bases:
        for parent in ast.walk(tree):
            if (isinstance(base, ast.Name) and isinstance(parent, ast.ClassDef) and parent.name == base.id
                    and parent.name not in seen and parent is not cls):
                for name, value in class_members(tree, parent, seen + (cls.name,)).items():
                    result.setdefault(name, value)
    return result


def infer(tree, chain, line, column):
    """a.b.c -> həqiqi modul/tip obyekti və ya fayldakı sinif."""
    modules, classes = {}, {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for a in node.names:
                top = a.name.split(".")[0]
                if top not in SAFE:
                    continue
                if not a.asname:
                    modules[top] = importlib.import_module(top)
                elif "." not in a.name:
                    modules[a.asname] = importlib.import_module(top)
        elif isinstance(node, ast.ImportFrom) and node.module in SAFE and not node.level:
            module = importlib.import_module(node.module)
            for a in node.names:
                if a.name != "*" and hasattr(module, a.name):
                    modules[a.asname or a.name] = getattr(module, a.name)
        elif isinstance(node, ast.ClassDef):
            classes[node.name] = node

    def value_type(node):
        if isinstance(node, ast.Constant) and node.value is not None:
            return type(node.value)
        if type(node) in analyze.TYPES:
            return analyze.TYPES[type(node)]
        if isinstance(node, ast.Tuple):
            return tuple
        if isinstance(node, ast.Call):
            f = node.func
            if isinstance(f, ast.Name):
                if f.id in classes:
                    return classes[f.id]
                if f.id in RETURNS:
                    return RETURNS[f.id]
                if f.id in BUILTIN_TYPES:
                    return BUILTIN_TYPES[f.id]
                if inspect.isclass(modules.get(f.id)):
                    return modules[f.id]
            elif isinstance(f, ast.Attribute) and isinstance(f.value, ast.Name) and inspect.ismodule(modules.get(f.value.id)):
                made = getattr(modules[f.value.id], f.attr, None)
                if inspect.isclass(made):
                    return made
        return None

    def annotation_type(node):
        if isinstance(node, ast.Subscript):
            node = node.value
        if isinstance(node, ast.Name):
            return classes.get(node.id) or BUILTIN_TYPES.get(node.id) or modules.get(node.id)
        return None

    inside = scopes(tree, line, column)
    first, rest = chain[0], chain[1:]
    current = None
    if first in ("self", "cls"):
        current = next((s for s in reversed(inside) if isinstance(s, ast.ClassDef)), None)
    if current is None:
        best = -1
        for area in [tree] + inside:
            todo = list(ast.iter_child_nodes(area))
            while todo:
                node = todo.pop()
                if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef, ast.Lambda)):
                    continue
                todo.extend(ast.iter_child_nodes(node))
                found = None
                if isinstance(node, ast.arg) and node.arg == first and node.annotation:
                    found = annotation_type(node.annotation)
                elif isinstance(node, ast.Assign) and node.lineno < line and any(isinstance(t, ast.Name) and t.id == first for t in node.targets):
                    found = value_type(node.value)
                elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and node.target.id == first and node.lineno <= line:
                    found = annotation_type(node.annotation)
                if found is not None and node.lineno >= best:
                    current, best = found, node.lineno
        # funksiyanın parametrləri body-dən kənardadır
        for area in inside:
            if isinstance(area, (ast.FunctionDef, ast.AsyncFunctionDef)) and best < area.lineno:
                for a in area.args.args + area.args.kwonlyargs:
                    if a.arg == first and a.annotation:
                        current = annotation_type(a.annotation)
    if current is None:
        current = modules.get(first) or classes.get(first) or BUILTIN_TYPES.get(first)
    for part in rest:
        # getattr yalnız standart modul və tiplər üzərində
        if not (inspect.ismodule(current) or inspect.isclass(current)) or part.startswith("_"):
            return None
        current = getattr(current, part, None)
        if not (inspect.ismodule(current) or inspect.isclass(current)):
            return None
    return current


def complete(text, code, before, line, explicitly):
    indent = before[:len(before) - len(before.lstrip())]
    column = len(indent)

    m = re.match(r"\s*from\s+([\w.]+)\s+import\s+(?:[\w\s,()]*[,\s(])?$", before)
    if m:
        return members(importlib.import_module(m[1]), m[1]) if m[1] in SAFE else []
    if re.match(r"\s*(?:import|from)\s+(?:[\w.,\s]*,\s*)?$", before):
        return [dict(label=n, kind="module", detail="standart modul", priority=0 if n in SAFE else 1)
                for n in sys.stdlib_module_names if not n.startswith("_")]
    if not explicitly and re.search(r"(?:^|\s)(?:def|class|as|for)\s+$", before):
        return []

    tree = parse(text, line, indent)
    if before.endswith("."):
        receiver = before[:-1].rstrip()
        owner = None
        if re.search(r"['\"]$", receiver):
            owner = str
        elif receiver.endswith("]") and re.search(r"(?:^|[\s(=,:])\[[^\[\]]*\]$", receiver):
            owner = list
        elif receiver.endswith("}"):
            owner = dict
        else:
            m = re.search(r"((?:%s\.)*%s)$" % (WORD, WORD), receiver)
            if m and (m.start() == 0 or receiver[m.start() - 1] != "."):
                owner = infer(tree, m[1].split("."), line, column)
        if isinstance(owner, ast.ClassDef):
            return [dict(label=k, kind=v[0], detail=v[1], priority=0) for k, v in class_members(tree, owner).items()]
        if owner is not None:
            return members(owner, getattr(owner, "__name__", ""))
        # tip bilinmir: faylda nöqtədən sonra işlənən adlar
        return [dict(label=w, kind="word", detail="bu faylda işlənir (tip bilinmir)", priority=2)
                for w in set(re.findall(r"\.(%s)" % WORD, code))]

    result = []
    visible = {}
    for name in analyze.bindings(tree):
        visible[name] = 1
    for area in scopes(tree, line, column):
        if not isinstance(area, ast.ClassDef):
            for name in analyze.bindings(area):
                visible[name] = 0
    details = {}
    for node in ast.walk(tree):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            details[node.name] = ("method", "%s(%s)" % (node.name, ", ".join(a.arg for a in node.args.args)))
        elif isinstance(node, ast.ClassDef):
            details[node.name] = ("type", "class " + node.name)
    for name, priority in visible.items():
        kind, detail = details.get(name, ("name", "bu fayldakı ad"))
        result.append(dict(label=name, kind=kind, detail=detail, priority=priority))
    for word in keyword.kwlist + ["match", "case"]:
        result.append(dict(label=word, kind="keyword", detail="açar söz", priority=1))
    for name in dir(builtins):
        if not name.startswith("_") and name not in visible and not keyword.iskeyword(name):
            kind, detail = describe(name, getattr(builtins, name))
            error = name.endswith(("Error", "Warning"))
            result.append(dict(label=name, kind=kind, detail=detail, priority=3 if error else 2))
    return result


if __name__ == "__main__":
    r = json.load(sys.stdin)
    print(json.dumps(complete(r["text"], r["code"], r["before"], r["line"], r["explicitly"])))
