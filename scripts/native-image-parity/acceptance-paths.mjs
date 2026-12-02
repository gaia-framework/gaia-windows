import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const winuiRoot = fileURLToPath(new URL('../../', import.meta.url));
export function resolveFrameworkRoot(configured = process.env.GAIA_NATIVE_FRAMEWORK_ROOT) {
  if (configured) assert(path.isAbsolute(configured), 'GAIA_NATIVE_FRAMEWORK_ROOT must be absolute.');
  const root = path.resolve(configured || path.join(winuiRoot, '..', 'gaia-framework'));
  assert(existsSync(path.join(root, 'package.json')), 'Set GAIA_NATIVE_FRAMEWORK_ROOT to a usable GAIA Framework checkout.');
  return root;
}

export function nativeAuthOutput(value) {
  const output = path.resolve(value);
  const relative = path.relative(path.join(winuiRoot, 'out'), output);
  assert(relative && !relative.startsWith(`..${path.sep}`) && relative !== '..' && !path.isAbsolute(relative), 'Authentication output must remain inside this checkout out directory.');
  assert.equal(path.basename(output), 'acceptance-auth.json');
  return output;
}
