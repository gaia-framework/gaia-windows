// Isolated acceptance composition only. Never imported by the installed app or normal backend.
import assert from 'node:assert/strict';
import path from 'node:path';
import { acceptanceModule, resolveFrameworkRoot } from './acceptance-paths.mjs';

const framework = resolveFrameworkRoot();
const { createAcceptanceBudget } = await import(acceptanceModule(
  framework, 'image-editing-acceptance-budget.mjs', 'packages/backend-core/test/acceptance/providers/support/ProviderRequestBudget.ts',
));
const supplemental = process.env.GAIA_NATIVE_ACCEPTANCE_PROFILE === 'supplemental';
assert(['supplemental', undefined].includes(process.env.GAIA_NATIVE_ACCEPTANCE_PROFILE), 'Unknown acceptance profile');
const reserve = createAcceptanceBudget(
  path.join(framework, supplemental ? 'out/native-image-parity-supplemental' : 'out/native-image-parity'),
  { requestLimit: supplemental ? 24 : 70, imageLimit: supplemental ? 10 : 28 },
);
const upstream = globalThis.fetch;
const providers = new Set(['api.openai.com', 'api.meta.ai', 'generativelanguage.googleapis.com']);
function parseBody(raw) {
  if (typeof raw !== 'string') return undefined;
  try {
    return JSON.parse(raw);
  } catch {
    // Only JSON requests expose tool declarations and inline images.
    return undefined;
  }
}

function describeRequest(url, method, raw) {
  const payload = parseBody(raw);
  const multipart = raw instanceof FormData ? raw : undefined;
  const model = payload?.model ?? multipart?.get('model') ?? /models\/([^/:]+)/.exec(url.pathname)?.[1] ?? 'discovery';
  const imageCall = method === 'POST' && (/\/images\/(generations|edits)$/.test(url.pathname) || /-image/.test(model));
  const images = imageCall ? Number(payload?.n ?? multipart?.get('n') ?? 1) : 0;
  const names = (payload?.tools ?? []).flatMap(tool => tool.functionDeclarations?.map(value => value.name) ?? [tool.name ?? tool.function?.name]).filter(Boolean);
  const serialized = payload ? JSON.stringify(payload) : '';
  return {
    model, method, host: url.hostname, path: url.pathname, images, tools: names,
    imageParts: (serialized.match(/"(?:inlineData|inline_data|input_image)"/g) ?? []).length,
    editLabels: serialized.includes('[GAIA image reference:'),
  };
}

globalThis.fetch = async (input, init) => {
  const request = input instanceof Request ? input : undefined;
  const url = new URL(request?.url ?? String(input));
  if (url.protocol === 'https:' && providers.has(url.hostname)) {
    const method = (init?.method ?? request?.method ?? 'GET').toUpperCase();
    const raw = init?.body ?? (request ? await request.clone().text() : undefined);
    const metadata = describeRequest(url, method, raw);
    const { model, images, tools } = metadata;
    if (/gemini-.*-image/.test(model)) {
      assert(!tools.includes('edit_image') && !metadata.editLabels, 'Native image routing protection failed before upstream dispatch');
    }
    await reserve(model, images, `native-parity ${method} ${url.hostname}${url.pathname}`);
    process.send?.({ type: 'native-image-upstream', ...metadata });
  }
  return upstream(input, init);
};
await import(acceptanceModule(framework, 'gemini-acceptance-backend.mjs', 'apps/backend/build/start.js'));
