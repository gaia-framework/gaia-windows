// Explicitly invoked live probe. Uses only the disposable acceptance owner and the
// separately authorized 24-request/10-image ledger. Never retries a mutation.
import assert from 'node:assert/strict';
import { readFile, writeFile, mkdir, access } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { parseArgs } from 'node:util';
import { createHash } from 'node:crypto';
import { setTimeout as delay } from 'node:timers/promises';
import path from 'node:path';
import { resolveFrameworkRoot } from './acceptance-paths.mjs';

const { values: args } = parseArgs({ options: Object.fromEntries(
  ['bridge', 'backend', 'model', 'editor', 'source', 'media', 'conversation', 'prompt', 'label'].map(k => [k, { type: 'string' }]),
) });
assert(/^[a-z0-9-]+$/.test(args.label ?? ''), 'A unique evidence label is required');
assert(args.prompt && args.model);
assert(!(args.source && args.media), 'Choose a fresh upload or a saved reference');
const framework = resolveFrameworkRoot();
const output = path.join(framework, 'out/native-image-parity-supplemental');
await access(path.join(output, `${args.label}.json`)).then(
  () => assert.fail('Evidence label already exists; inspect the existing Run instead of repeating it'),
  error => { if (error.code !== 'ENOENT') throw error; },
);
const require = createRequire(path.join(framework, 'package.json'));
const sharp = require('sharp');
const budget = async () => {
  const value = await readFile(path.join(output, 'budget.json'), 'utf8').then(JSON.parse)
    .catch(error => {
      if (error.code !== 'ENOENT') {
        throw error;
      }
      return { requestLimit: 24, imageLimit: 10, requests: [] };
    });
  assert.equal(value.requestLimit, 24); assert.equal(value.imageLimit, 10);
  return value;
};
const before = await budget();
assert(before.requests.length < 21 && before.requests.reduce((n, r) => n + r.images, 0) < 10, 'Supplemental budget exhausted');
const bridge = new URL(args.bridge);
assert.equal(bridge.hostname, '127.0.0.1'); assert.equal(bridge.pathname, '/session');
assert.equal(bridge.protocol, 'http:');
const base = new URL(args.backend);
assert.equal(base.hostname, '127.0.0.1'); assert.equal(base.protocol, 'http:'); assert.notEqual(base.port, '3001');
let session = await fetch(bridge, { signal: AbortSignal.timeout(15000) }).then(r => { assert(r.ok); return r.json(); });
assert.equal(session.apiBaseUrl, new URL('/api/v1/', base).href);
async function api(route, body) {
  if (Date.parse(session.expiresAt) < Date.now() + 30000) {
    session = await fetch(bridge, { signal: AbortSignal.timeout(15000) }).then(r => r.json());
  }
  const response = await fetch(session.apiBaseUrl + route, {
    method: body === undefined ? 'GET' : 'POST', signal: AbortSignal.timeout(30000),
    headers: { Authorization: `Bearer ${session.accessToken}`, 'Content-Type': 'application/json' },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  });
  assert(response.ok, `Isolated GAIA API ${response.status}`);
  return response.json();
}
const conversationId = args.conversation ?? (await api('conversations', { title: `Native supplemental — ${args.label}`, model: args.model })).id;
const content = [{ type: 'text', text: args.prompt }];
if (args.media) content.push({ type: 'image', mediaId: args.media });
if (args.source) {
  const source = await readFile(args.source);
  assert(source.length <= 10 * 1024 * 1024);
  const metadata = await sharp(source).metadata();
  assert(['png', 'jpeg', 'webp'].includes(metadata.format));
  content.push({ type: 'image', url: `data:image/${metadata.format};base64,${source.toString('base64')}` });
}
const run = await api('runs', { conversationId, model: args.model, content,
  tools: args.editor ? [{ name: 'imageEditing' }] : [], providerStreamingEnabled: true, settings: { maxTokens: 8192 } });
console.log(JSON.stringify({ stage: 'started', conversationId, runId: run.runId, label: args.label }));
let terminal;
let approvals = 0;
for (const deadline = Date.now() + 480000; Date.now() < deadline;) {
  const status = await api(`runs/${run.runId}`);
  if (['completed', 'failed', 'cancelled'].includes(status.status)) { terminal = status; break; }
  if (status.statusDetail === 'waiting_for_approval') {
    assert(args.editor && approvals === 0, 'Unexpected additional operation; manual inspection required');
    const recovery = await api(`runs/${run.runId}/recovery`);
    const approval = recovery.pendingApproval;
    assert(approval?.approvalRequestId);
    // Verify the requested editor before approving; never authorize another model silently.
    const serialized = JSON.stringify(recovery.partialAssistantMessage?.content ?? recovery);
    assert(serialized.includes(args.editor), 'Approval does not identify the requested editor');
    await api(`runs/${run.runId}/approvals/${approval.approvalRequestId}/approve`, {});
    approvals++;
    console.log(JSON.stringify({ stage: 'approved-once', label: args.label }));
  }
  await delay(1000);
}
assert(terminal, 'Observation deadline reached: inspect existing Run; do not repeat');
const result = await api(`runs/${run.runId}/result`);
const history = await api(`conversations/${conversationId}/messages`);
const items = result.message?.content ?? [];
const tools = items.filter(i => i.type === 'tool_invocation');
const images = items.flatMap(item => {
  if (item.type === 'image') return [item];
  if (item.type === 'tool_invocation' && item.status === 'completed') {
    return item.displayResult?.value?.images ?? [];
  }
  return [];
});
const report = { at: new Date().toISOString(), label: args.label, conversationId, runId: run.runId,
  model: args.model, editor: args.editor, status: terminal.status, errorCode: terminal.errorCode, approvals,
  resultMessageId: result.message?.id, historyContainsResult: !!result.message?.id && JSON.stringify(history).includes(result.message.id),
  hasAssistantText: items.some(i => i.type === 'text' && i.text?.trim()),
  toolFunctions: tools.map(i => i.functionName), images: [] };
await mkdir(output, { recursive: true });
for (const [index, image] of images.entries()) {
  const media = await api(`media/${image.mediaId}`);
  // No GAIA authorization headers on delivery requests.
  const response = await fetch(media.signedUrl, { signal: AbortSignal.timeout(30000) });
  assert(response.ok); assert(Number(response.headers.get('content-length') ?? 0) <= 40 * 1024 * 1024);
  const chunks = [];
  let length = 0;
  const reader = response.body.getReader();
  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      length += value.byteLength;
      assert(length <= 40 * 1024 * 1024, 'Image response exceeds the bounded download limit');
      chunks.push(value);
    }
  } finally { await reader.cancel(); reader.releaseLock(); }
  const bytes = Buffer.concat(chunks, length);
  const info = await sharp(bytes).metadata();
  const fileName = `${args.label}-${index}.${info.format}`;
  await writeFile(path.join(output, fileName), bytes);
  report.images.push({ mediaId: image.mediaId, bytes: bytes.length, format: info.format, width: info.width,
    height: info.height, hasAlpha: info.hasAlpha, sha256: createHash('sha256').update(bytes).digest('hex'), fileName });
}
const after = await budget();
report.budget = { requests: after.requests.length, images: after.requests.reduce((n, r) => n + r.images, 0) };
await writeFile(path.join(output, `${args.label}.json`), JSON.stringify(report, null, 2));
console.log(JSON.stringify(report));
// Let Windows drain the evidence output before exiting on an invalid result.
try {
  assert.equal(terminal.status, 'completed');
  assert(report.historyContainsResult);
  assert.equal(images.length, 1, 'Expected exactly one generated image in the completed run');
  if (args.editor) assert.deepEqual(report.toolFunctions, ['edit_image']);
  else assert.deepEqual(report.toolFunctions, [], 'Native image models must not execute editing tools');
} catch (error) {
  if (!import.meta.main || !(error instanceof assert.AssertionError)) throw error;
  console.error(error);
  process.exitCode = 1;
}
