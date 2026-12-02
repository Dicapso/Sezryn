// Statik yoxlama: kod yalnız parse edilir, icra olunmur.
const vm = require('vm');

const KEYWORDS = 'async await break case catch class const continue default delete else export extends false finally for from function if import instanceof let new null return static super switch this throw true try typeof undefined var void while yield'.split(' ');
const ALSO_VALID = 'do in of as get set debugger arguments constructor with'.split(' ');
const BROWSER = 'window document navigator location localStorage sessionStorage alert confirm prompt requestAnimationFrame history require module exports process __dirname __filename'.split(' ');
const GLOBALS = [...new Set([...Object.getOwnPropertyNames(globalThis), ...BROWSER])];
const OWNERS = { console, Math, JSON, Object, Number, Promise, Reflect, Array, String, Date };
const DOCUMENT = 'getElementById getElementsByClassName getElementsByTagName querySelector querySelectorAll createElement createTextNode addEventListener removeEventListener body head title cookie documentElement'.split(' ');

function distance(a, b) {
  const d = Array.from({ length: a.length + 1 }, (_, i) => [i]);
  for (let j = 0; j <= b.length; j++) d[0][j] = j;
  for (let i = 1; i <= a.length; i++) for (let j = 1; j <= b.length; j++) {
    d[i][j] = Math.min(d[i-1][j] + 1, d[i][j-1] + 1, d[i-1][j-1] + (a[i-1] === b[j-1] ? 0 : 1));
    if (i > 1 && j > 1 && a[i-1] === b[j-2] && a[i-2] === b[j-1]) d[i][j] = Math.min(d[i][j], d[i-2][j-2] + 1);
  }
  return d[a.length][b.length];
}

function similar(word, pool) {
  const limit = word.length <= 4 ? 1 : word.length <= 8 ? 2 : 3;
  return [...new Set(pool)]
    .filter(w => w !== word && w.length > 1 && Math.abs(w.length - word.length) <= limit)
    .map(w => [w, distance(word.toLowerCase(), w.toLowerCase()), distance(word, w), Math.abs(w.length - word.length)])
    .filter(x => x[1] <= limit)
    .sort((a, b) => a[1] - b[1] || a[2] - b[2] || a[3] - b[3])
    .slice(0, 3).map(x => x[0]);
}

function parseError(source) {
  const text = source.replace(/^#!/, '//');
  // CommonJS-də üst səviyyədə return, ES modulda import/export qanunidir
  const asScript = () => vm.compileFunction(text, [], { filename: 'user.js' });
  const asModule = () => new vm.SourceTextModule(text, { identifier: 'user.js' });
  const order = /^\s*(import\s+[\w{*"']|export\s)/m.test(text) ? [asModule, asScript] : [asScript, asModule];
  let first = null;
  for (const parse of order) {
    try { parse(); return null; } catch (e) { first ??= e; }
  }
  const stack = String(first.stack).split('\n');
  const line = Number(/user\.js:(\d+)/.exec(stack[0])?.[1] ?? 1);
  return { message: first.message, line, column: Math.max(0, stack[2]?.indexOf('^') ?? 0) };
}

function declaredNames(code) {
  const names = new Set();
  const add = s => (s.match(/[\p{L}_$][\p{L}\p{N}_$]*/gu) ?? []).forEach(w => names.add(w));
  for (const pattern of [
    /\b(?:const|let|var|function\*?|class)\s+([\p{L}_$][\p{L}\p{N}_$]*)/gu,
    /\b(?:const|let|var)\s*([{[][^;]*?[}\]])\s*=(?!=)/gu,
    /\(([^()]*)\)\s*(?:=>|\{)(?<!\b(?:if|while|switch|for)\s*\([^()]*\)\s*\{)/gu,
    /([\p{L}_$][\p{L}\p{N}_$]*)\s*=>/gu,
    /\bimport\s+([^;\n]*?)\s+from\b/gu,
    /(?:^|[;{}])[ \t]*([\p{L}_$][\p{L}\p{N}_$]*)\s*=(?!=)/gmu,
    /([\p{L}_$][\p{L}\p{N}_$]*)[ \t]*\((?:[^()]|\([^()]*\))*\)[ \t]*\{/gu,
    /\b(?:static|get|set)\s+(?:async\s+)?([\p{L}_$][\p{L}\p{N}_$]*)/gu,
    /^[ \t]+([\p{L}_$][\p{L}\p{N}_$]*);?[ \t]*\r?$/gmu,
    /\bcatch\s*\(([^)]*)\)/gu,
    /(?:\bfunction\b[^(\n]*|[\p{L}_$][\p{L}\p{N}_$]*[ \t]*)\(((?:[^()]|\([^()]*\))*)\)\s*\{/gu,
    /\(((?:[^()]|\([^()]*\))*)\)\s*=>/gu,
  ]) for (const m of code.matchAll(pattern)) add(m[1]);
  return names;
}

function analyze(text, code) {
  const found = [];
  const declared = declaredNames(code);
  const valid = new Set([...KEYWORDS, ...ALSO_VALID, ...GLOBALS]);
  const error = parseError(text);

  // sıxılmış faylda yalnız sintaksis yoxlanılır
  const minified = text.split('\n').some(l => l.length > 1000);
  for (const m of minified ? [] : code.matchAll(/[\p{L}_$][\p{L}\p{N}_$]*/gu)) {
    const word = m[0], start = m.index;
    if (word.length < 2 || /\d/.test(code[start - 1] ?? '')) continue;
    let back = start;
    while (back > 0 && /\s/.test(code[back - 1])) back--;
    const before = code.slice(Math.max(0, back - 80), back);
    const after = code.slice(start + word.length).trimStart();
    let options = [], message = `“${word}” yazı səhvinə oxşayır`;

    if (before.endsWith('.') && !before.endsWith('...')) {
      const owner = /(?:^|[^.\w$])([\w$]+)\s*\.$/.exec(before)?.[1];
      if (!owner || declared.has(owner)) continue;
      const members = owner === 'document' ? DOCUMENT
        : Object.hasOwn(OWNERS, owner) ? Object.getOwnPropertyNames(OWNERS[owner]) : null;
      if (!members || members.includes(word) || word in Object.prototype) continue;
      options = similar(word, members);
      message = `“${owner}” daxilində “${word}” yoxdur`;
    } else {
      if (valid.has(word) || before.endsWith('#')) continue;
      const key = after.startsWith(':') && /[{,]$/.test(before);
      if (key) continue;
      if (!error && (after.startsWith(':') && !before.endsWith('?') || /\b(break|continue)$/.test(before))) continue;
      // elan yerində yalnız parse xətası varsa açar sözü yoxlayırıq
      if (declared.has(word)) {
        if (!error) continue;
        options = similar(word, KEYWORDS).filter(w => {
          const next = parseError(text.slice(0, start) + w + text.slice(start + word.length));
          return !next || next.line > error.line;
        });
      } else {
        options = similar(word, [...KEYWORDS, ...declared, ...GLOBALS]);
      }
    }
    if (!options.length) continue;

    // parse-ı düzəldən variant birinci gəlir
    if (error && options.length > 1) {
      const score = w => parseError(text.slice(0, start) + w + text.slice(start + word.length))?.line ?? 1e9;
      options = options.map(w => [w, score(w)]).sort((a, b) => b[1] - a[1]).map(x => x[0]);
    }
    found.push({ start, length: word.length, warning: !error && !before.endsWith('.'), message, options, safe: distance(word, options[0]) <= 2 });
    if (found.length >= 100) break;
  }

  let fixed = text;
  for (const p of [...found].sort((a, b) => b.start - a.start))
    fixed = fixed.slice(0, p.start) + p.options[0] + fixed.slice(p.start + p.length);
  const rest = error && parseError(fixed);
  if (rest) {
    const lines = text.split('\n');
    const index = Math.min(rest.line, lines.length) - 1;
    const base = lines.slice(0, index).reduce((n, s) => n + s.length + 1, 0);
    found.push({
      start: Math.min(base + Math.min(rest.column, lines[index].trimEnd().length), Math.max(0, text.length - 1)),
      length: 1, options: [],
      message: rest.message.includes('Unexpected end') ? 'Kod yarımçıqdır: bağlayan simvol çatışmır' : `Sintaksis səhvi: ${rest.message}`,
    });
  }
  return found;
}

module.exports = { KEYWORDS, GLOBALS, DOCUMENT, declaredNames, analyze };

if (require.main === module) {
let input = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', d => (input += d));
process.stdin.on('end', () => {
  const { text, code } = JSON.parse(input);
  process.stdout.write(JSON.stringify(analyze(text, code)));
});
}
