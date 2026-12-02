// Daimi analiz serveri: analyze.js və complete.js bir dəfə yüklənir.
// Protokol: stdin-dən hər sətirdə JSON {op: "analyze"|"complete", ...}; stdout-a hər sətirdə bir JSON cavab.
const path = require('path');
const readline = require('readline');
const { analyze } = require(path.join(__dirname, 'analyze.js'));
const { complete } = require(path.join(__dirname, 'complete.js'));

const write = process.stdout.write.bind(process.stdout);
// modulların təsadüfi console.log-u protokolu pozmasın
console.log = console.info = console.debug = (...a) => process.stderr.write(a.join(' ') + '\n');

function handle(request) {
  if (request.op === 'analyze') return analyze(request.text, request.code);
  if (request.op === 'complete') return complete(request);
  throw new Error(`naməlum əməliyyat: ${request.op}`);
}

readline.createInterface({ input: process.stdin, crlfDelay: Infinity }).on('line', line => {
  if (!line.trim()) return;
  let reply;
  try { reply = { ok: handle(JSON.parse(line)) }; }
  catch (e) { reply = { error: `${e.name}: ${e.message}` }; }
  write(JSON.stringify(reply) + '\n');
});
