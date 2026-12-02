// Sezryn Node kernel: xanalar eyni kontekstdə, let/const/function qalır. Yalnız "işə sal" ilə başladılır.
const vm = require('vm');
const util = require('util');
const path = require('path');
const readline = require('readline');
const { createRequire } = require('module');

const emit = (t, text, extra = {}) => process.stdout.write(JSON.stringify({ t, text, ...extra }) + '\n');
const print = kind => (...args) => emit(kind, util.format(...args) + '\n');
const inspect = value => util.inspect(value, { depth: 4, colors: false, maxArrayLength: 200 });

const cwd = process.cwd();
const sandbox = {
  console: {
    log: print('out'), info: print('out'), debug: print('out'), warn: print('err'), error: print('err'),
    table: data => emit('out', inspect(data) + '\n'), dir: data => emit('out', inspect(data) + '\n'),
  },
  require: createRequire(path.join(cwd, 'xana.js')),
  module: { exports: {} },
  __dirname: cwd,
  __filename: path.join(cwd, 'xana.js'),
  process, Buffer, URL, URLSearchParams, TextEncoder, TextDecoder, structuredClone, fetch: globalThis.fetch,
  setTimeout, setInterval, clearTimeout, clearInterval, setImmediate, queueMicrotask,
};
vm.createContext(sandbox);

process.on('uncaughtException', e => emit('error', clean(e)));
process.on('unhandledRejection', e => emit('error', clean(e)));

function clean(e) {
  if (!e || !e.stack) return String(e);
  return e.stack.split('\n').filter(line => !line.includes('kernel.js') && !line.includes('node:')).join('\n');
}

async function run({ code, cell }) {
  const filename = `xana ${cell || 1}`;
  try {
    let value;
    // üst səviyyədə await: async funksiyaya bükülür (bu xananın let-ləri lokal qalır)
    if (/(^|[^.\w$])await\s/.test(code)) value = await vm.runInContext(`(async () => {\n${code}\n})()`, sandbox, { filename });
    else {
      value = vm.runInContext(code, sandbox, { filename });
      if (value && typeof value.then === 'function') value = await value;
    }
    if (value !== undefined) emit('value', inspect(value));
  } catch (e) {
    const hint = e instanceof SyntaxError && /import|export/.test(e.message) ? '\nXanalarda import əvəzinə require(...) yazın.' : '';
    emit('error', clean(e) + hint);
  }
  emit('done');
}

let chain = Promise.resolve();
readline.createInterface({ input: process.stdin }).on('line', line => {
  const request = JSON.parse(line);
  chain = chain.then(() => run(request));
});
emit('ready', process.version);
