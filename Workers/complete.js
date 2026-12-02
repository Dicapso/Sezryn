// Tamamlama: istifadəçi kodu icra olunmur, yalnız Node-un daxili obyektlərinə baxılır.
const path = require('path');
const { KEYWORDS, GLOBALS, DOCUMENT, declaredNames } = require(path.join(__dirname, 'analyze.js'));

const ID = '[\\p{L}_$][\\p{L}\\p{N}_$]*';
// getter çağırmamaq üçün yalnız bu obyektlər açılır
const STATIC = {
  console, Math, JSON, Object, Number, Promise, Reflect, Array, String, Date, BigInt,
  Symbol, RegExp, Map, Set, URL, Buffer,
};
const INSTANCE = { Map, Set, WeakMap, WeakSet, Date, RegExp, Array, Promise, URL, URLSearchParams, Error, String, Number };
const MODULES = new Set(['fs', 'path', 'os', 'util', 'crypto', 'events', 'url', 'zlib', 'querystring', 'readline', 'assert', 'http', 'https', 'fs/promises']);

const item = (label, kind, detail, priority = 0) => ({ label, kind, detail, priority });

function membersOf(object, owner) {
  const result = new Map();
  for (let current = object, depth = 0; current && depth < 4; current = Object.getPrototypeOf(current), depth++) {
    if (depth > 0 && (current === Object.prototype || current === Function.prototype)) break;
    for (const name of Object.getOwnPropertyNames(current)) {
      if (name === 'constructor' || name.startsWith('_') || !/^[\p{L}$]/u.test(name) || result.has(name)) continue;
      const value = Object.getOwnPropertyDescriptor(current, name)?.value;
      const method = typeof value === 'function';
      result.set(name, item(name, method ? 'method' : 'member', `${owner}.${name}${method ? '(...)' : ''}`));
    }
  }
  return [...result.values()];
}

/** open mövqeyindəki { üçün bağlayanın yeri; code-da sətir və şərhlər boşluqla əvəzlənib. */
function closing(code, open) {
  let depth = 0;
  for (let i = open; i < code.length; i++) {
    if (code[i] === '{') depth++;
    else if (code[i] === '}' && --depth === 0) return i;
  }
  return code.length;
}

function classes(code) {
  const found = [];
  for (const m of code.matchAll(new RegExp(`\\bclass\\s+(${ID})(?:\\s+extends\\s+(${ID}))?\\s*\\{`, 'gu'))) {
    const open = m.index + m[0].length - 1;
    found.push({ name: m[1], base: m[2], open, close: closing(code, open) });
  }
  return found;
}

function classMembers(code, all, cls, seen = new Set()) {
  seen.add(cls.name);
  const result = new Map();
  const body = code.slice(cls.open + 1, cls.close);
  let depth = 0;
  let top = '';
  for (const c of body) {
    if (c === '}') depth--;
    top += depth === 0 || c === '\n' ? c : ' ';
    if (c === '{') depth++;
  }
  for (const m of top.matchAll(new RegExp(`(?:^|[;{}\\n])[ \\t]*(?:(?:static|async|get|set)[ \\t]+)*(${ID})[ \\t]*(\\()?`, 'gu'))) {
    if (['constructor', 'static', 'async'].includes(m[1])) continue;
    result.set(m[1], item(m[1], m[2] ? 'method' : 'member', `${cls.name}.${m[1]}${m[2] ? '(...)' : ''}`));
  }
  for (const m of body.matchAll(new RegExp(`\\bthis\\.(${ID})\\s*=(?!=)`, 'gu'))) {
    result.set(m[1], item(m[1], 'member', `${cls.name}.${m[1]}`));
  }
  const base = all.find(c => c.name === cls.base && !seen.has(c.name));
  if (base) for (const i of classMembers(code, all, base, seen)) if (!result.has(i.label)) result.set(i.label, i);
  return [...result.values()];
}

function objectKeys(code, open, owner) {
  const close = closing(code, open);
  const result = [];
  let depth = 0;
  let top = '';
  for (let i = open + 1; i < close; i++) {
    if ('}])'.includes(code[i])) depth--;
    top += depth === 0 ? code[i] : ' ';
    if ('{[('.includes(code[i])) depth++;
  }
  for (const part of top.split(',')) {
    const key = new RegExp(`^\\s*(?:async\\s+)?(${ID})`, 'u').exec(part)?.[1];
    if (key) result.push(item(key, 'member', `${owner}.${key}`));
  }
  return result;
}

function memberItems(text, code, before, line) {
  const receiver = before.slice(0, -1).replace(/\?$/, '').trimEnd();
  if (/['"`]$/.test(receiver)) return membersOf(String.prototype, 'String');
  if (/(?:^|[\s(=,:])\[[^[\]]*\]$/.test(receiver)) return membersOf(Array.prototype, 'Array');

  const name = new RegExp(`(?:^|[^.\\p{L}\\p{N}_$])(${ID})$`, 'u').exec(receiver)?.[1];
  if (name) {
    const all = classes(code);
    if (name === 'this') {
      const at = code.split('\n').slice(0, line - 1).join('\n').length + before.length;
      const cls = all.filter(c => c.open < at && at <= c.close + 1).pop();
      if (cls) return classMembers(code, all, cls);
    }
    if (name === 'document') return DOCUMENT.map(m => item(m, 'method', `document.${m}`));

    const escaped = name.replace(/\$/g, '\\$');
    const assign = [...code.matchAll(new RegExp(`(?<![.\\p{L}\\p{N}_$])${escaped}\\s*=(?![=>])[ \\t]*`, 'gu'))].pop();
    if (assign) {
      // sətir dəyərləri code-da boşluqdur, ona görə əslinə baxırıq
      let at = assign.index + assign[0].indexOf('=') + 1;
      while (text[at] === ' ' || text[at] === '\t') at++;
      const value = text.slice(at, at + 200);
      if (/^['"`]/.test(value)) return membersOf(String.prototype, 'String');
      if (value.startsWith('[')) return membersOf(Array.prototype, 'Array');
      if (value.startsWith('{')) return objectKeys(code, at, name);
      if (/^-?\d/.test(value)) return membersOf(Number.prototype, 'Number');
      const created = new RegExp(`^new\\s+(${ID})`, 'u').exec(value)?.[1];
      if (created) {
        const cls = all.find(c => c.name === created);
        if (cls) return classMembers(code, all, cls);
        if (Object.hasOwn(INSTANCE, created)) return membersOf(INSTANCE[created].prototype, created);
      }
      const required = /^require\(\s*['"](?:node:)?([\w/]+)['"]\s*\)/.exec(value)?.[1];
      if (required && MODULES.has(required)) return membersOf(require(`node:${required}`), name);
    }

    const imported = new RegExp(`\\bimport\\s+(?:\\*\\s+as\\s+)?${escaped}\\s+from\\s+['"](?:node:)?([\\w/]+)['"]`, 'u').exec(text)?.[1];
    if (imported && MODULES.has(imported)) return membersOf(require(`node:${imported}`), name);
    if (Object.hasOwn(STATIC, name)) return membersOf(STATIC[name], name);
    const cls = all.find(c => c.name === name);
    if (cls) return classMembers(code, all, cls);
  }

  const used = new Set([...code.matchAll(new RegExp(`\\.(${ID})`, 'gu'))].map(m => m[1]));
  return [...used].map(w => item(w, 'word', 'bu faylda işlənir (tip bilinmir)', 2));
}

function complete({ text, code, before, line, explicitly }) {
  if (before.endsWith('.') && !before.endsWith('...')) return memberItems(text, code, before, line);
  if (!explicitly && /(?:^|[^\w$])(?:const|let|var|function\*?|class)\s+$/.test(before)) return [];

  const declared = declaredNames(code);
  const functions = new Set([...code.matchAll(new RegExp(`\\bfunction\\*?\\s+(${ID})`, 'gu'))].map(m => m[1]));
  const keywords = [...new Set([...KEYWORDS, 'do', 'in', 'of', 'true', 'false'])];
  return [
    ...[...declared].filter(n => !keywords.includes(n)).map(n => item(n, functions.has(n) ? 'method' : 'name', 'bu fayldakı ad', 0)),
    ...keywords.map(k => item(k, 'keyword', 'açar söz', 1)),
    ...GLOBALS.filter(n => /^[\p{L}$]/u.test(n)).map(n => item(n, /^[A-Z]/.test(n) ? 'type' : 'name', 'qlobal', 2)),
  ];
}

module.exports = { complete };

if (require.main === module) {
  let input = '';
  process.stdin.setEncoding('utf8');
  process.stdin.on('data', d => (input += d));
  process.stdin.on('end', () => process.stdout.write(JSON.stringify(complete(JSON.parse(input)))));
}
