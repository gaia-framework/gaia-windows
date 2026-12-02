// Local stdin-driven controller for the disposable native acceptance backend.
// Console output contains no tokens, cookies, delivery URLs or image bytes.
import { createInterface } from 'node:readline';
import { writeFile } from 'node:fs/promises';
import { startNativeImageAcceptance } from './isolated-backend.mjs';
import { nativeAuthOutput } from './acceptance-paths.mjs';

function sanitize(value) {
  if (typeof value === 'string' && /^(https?:|data:)/i.test(value)) return '[delivery omitted]';
  if (Array.isArray(value)) return value.map(sanitize);
  if (!value || typeof value !== 'object') return value;
  return Object.fromEntries(Object.entries(value)
    .filter(([key]) => !/url|token|cookie|secret|password|prompt|argument|b64|base64|encrypted|^text$/i.test(key))
    .map(([key, item]) => [key, sanitize(item)]));
}
console.log('Starting disposable native image acceptance; canonical services are unchanged.');
const fixture = await startNativeImageAcceptance();
console.log(JSON.stringify({ ready: true, base: fixture.base, editingModels: fixture.catalogs.editing.models.map(model => model.id) }));
const lines = createInterface({ input: process.stdin });
try {
  for await (const line of lines) {
    try {
      const command = JSON.parse(line);
      if (command.action === 'close') break;
      if (command.action === 'status') console.log(JSON.stringify({ upstream: fixture.upstream }));
      else if (command.action === 'android-bridge') console.log(JSON.stringify(await fixture.openAndroidBridge()));
      else if (command.action === 'api') {
        const result = await fixture.request(command.route, command.body, command.expected ?? 200, command.method);
        console.log(JSON.stringify({ result: sanitize(result), upstream: fixture.upstream }));
      } else if (command.action === 'native-auth-file') {
        const output = nativeAuthOutput(command.path);
        await writeFile(output, JSON.stringify(await fixture.nativeAuth()), { mode: 0o600 });
        console.log('Disposable native authentication file written; contents withheld.');
      } else if (command.action === 'report') {
        await fixture.writeReport(command.name, command.evidence);
        console.log('Sanitized acceptance report saved.');
      } else throw new Error('Unknown acceptance action');
    } catch (error) { console.log(JSON.stringify({ error: error.message })); }
  }
} finally { lines.close(); process.stdin.pause(); await fixture.close(); }
