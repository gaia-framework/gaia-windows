import assert from 'node:assert/strict';
import { test } from 'node:test';
import { mkdir, mkdtemp, writeFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { acceptanceModule, resolveFrameworkRoot, nativeAuthOutput, winuiRoot } from './acceptance-paths.mjs';
import { sanitizeAcceptanceEvidence } from './acceptance-evidence.mjs';

test('an explicitly selected checkout is portable and validated without starting a provider', async () => {
  const root = await mkdtemp(path.join(tmpdir(), 'gaia-acceptance-path-test-'));
  try {
    assert.throws(() => resolveFrameworkRoot('relative-checkout'));
    assert.throws(() => resolveFrameworkRoot(root));
    await writeFile(path.join(root, 'package.json'), '{}');
    assert.equal(resolveFrameworkRoot(root), path.resolve(root));
  } finally { await rm(root, { recursive: true, force: true }); }
});

test('test helpers use the moved module when the legacy entry is absent', async () => {
  const root = await mkdtemp(path.join(tmpdir(), 'gaia-acceptance-module-test-'));
  try {
    const resolve = () => acceptanceModule(root, 'auth.mjs', 'packages/test/auth.ts');
    assert.ok(resolve().pathname.endsWith('/packages/test/auth.ts'));
    await mkdir(path.join(root, 'scripts'));
    await writeFile(path.join(root, 'scripts', 'auth.mjs'), 'export {};');
    assert.ok(resolve().pathname.endsWith('/scripts/auth.mjs'));
  } finally { await rm(root, { recursive: true, force: true }); }
});

test('auth files remain inside this checkout output tree', () => {
  const valid = path.join(winuiRoot, 'out', 'fixture', 'acceptance-auth.json');
  assert.equal(nativeAuthOutput(valid), valid);
  for (const invalid of [
    path.join(winuiRoot, 'out-other', 'acceptance-auth.json'),
    path.join(winuiRoot, 'out', '..', 'acceptance-auth.json'),
    path.join(winuiRoot, 'out', 'wrong-name.json'),
  ]) assert.throws(() => nativeAuthOutput(invalid));
});

test('reports allow only categorical evidence and validated identifiers, never arbitrary strings', () => {
  const mediaId = '8f0592d1-7097-45bf-a9cd-ecc93a43b8d4';
  const value = {
    status: 'pass', model: 'openai/gpt-image-2.5-sunburst', mediaId, width: 1024, transparent: true,
    prompt: 'private prompt', token: 'private token', url: 'https://storage.invalid/?sig=private',
    notes: 'private text', unknown: { status: 'private token' },
    results: [{ status: 'secret', model: 'private model', mediaId: 'private-id', bytes: -1 },
      { status: 'completed', mimeType: 'image/webp', sha256: 'a'.repeat(64) }],
    tools: ['edit_image', 'private tool'],
  };
  assert.deepEqual(sanitizeAcceptanceEvidence(value), {
    status: 'pass', model: 'openai/gpt-image-2.5-sunburst', mediaId, width: 1024, transparent: true,
    results: [{}, { status: 'completed', mimeType: 'image/webp', sha256: 'a'.repeat(64) }], tools: ['edit_image'],
  });
  assert(!JSON.stringify(sanitizeAcceptanceEvidence(value)).includes('private'));
});

test('report traversal and arrays are bounded', () => {
  assert.equal(sanitizeAcceptanceEvidence(Array.from({ length: 120 }, () => ({ status: 'pass' }))).length, 100);
  const deep = Array.from({ length: 12 }).reduce(value => ({ evidence: value }), { status: 'pass' });
  assert(!JSON.stringify(sanitizeAcceptanceEvidence(deep)).includes('pass'));
});
