import assert from 'node:assert/strict';
import { randomBytes, randomUUID, createHash } from 'node:crypto';
import { spawn } from 'node:child_process';
import { createServer } from 'node:net';
import { createServer as createHttpServer } from 'node:http';
import { createRequire } from 'node:module';
import { readFile, writeFile, mkdtemp, rm, mkdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';
import { acceptanceModule, resolveFrameworkRoot } from './acceptance-paths.mjs';
import { sanitizeAcceptanceEvidence } from './acceptance-evidence.mjs';

const framework = resolveFrameworkRoot();
const requireFramework = createRequire(path.join(framework, 'package.json'));
const { parse } = requireFramework('dotenv');
const { createAcceptanceAuthEnvironment } = await import(acceptanceModule(
  framework, 'acceptanceAuthEnvironment.mjs', 'packages/backend-core/test/acceptance/approvals/support/acceptanceAuthEnvironment.ts',
));
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));

function acceptanceEnvironment(template) {
  const inherited = {};
  for (const key of ['PATH', 'Path', 'SystemRoot', 'SYSTEMROOT', 'WINDIR', 'TEMP', 'TMP', 'COMSPEC', 'PATHEXT', 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA']) {
    if (process.env[key]) inherited[key] = process.env[key];
  }
  for (const match of template.matchAll(/\$\{([A-Z0-9_]+)(?::-.*?)?\}/g)) {
    if (match[1].endsWith('_ENABLED')) inherited[match[1]] = 'false';
    if (match[1].endsWith('_API_KEY') && !match[1].endsWith('_ALLOW_API_KEY')) inherited[match[1]] = 'acceptance-unused';
  }
  // An API key alone would enable partial validation of an otherwise disabled LiveKit connection.
  delete inherited.VOICE_MEDIA_LIVEKIT_API_KEY;
  return inherited;
}

function startupDiagnostic(startup, env) {
  for (const value of Object.values(env)) {
    if (typeof value === 'string' && value.length > 8) startup = startup.replaceAll(value, '[REDACTED]');
  }
  return startup.replace(/https?:\/\/[^\s"<>]+/g, '[URL]').split('\n').filter(line => /error|fail|exception/i.test(line)).slice(-6).join('\n');
}

async function waitForBackend(child, base, env, readStartup) {
  const until = Date.now() + 180_000;
  while (true) {
    if (child.exitCode !== null) throw new Error(`Isolated backend exited (${child.exitCode})`);
    try { if ((await fetch(`${base}/health/ready`, { signal: AbortSignal.timeout(1500) })).ok) break; } catch {}
    if (Date.now() >= until) {
      const diagnostic = startupDiagnostic(readStartup(), env);
      throw new Error(`Isolated backend startup timed out. ${diagnostic}`);
    }
    await delay(300);
  }
}

async function exchangeNativeCode(base, request) {
  const verifier = randomBytes(48).toString('base64url');
  const state = randomBytes(24).toString('base64url');
  const redirectUri = 'http://127.0.0.1:49152/callback';
  const authorization = await request('/api/v1/oauth/authorize/complete', {
    client_id: 'gaia-winui', response_type: 'code', redirect_uri: redirectUri, scope: 'openid', state,
    code_challenge: createHash('sha256').update(verifier).digest('base64url'), code_challenge_method: 'S256',
  });
  const redirect = new URL(authorization.redirectTo);
  assert.equal(redirect.origin + redirect.pathname, redirectUri);
  assert.equal(redirect.searchParams.get('state'), state);
  const response = await fetch(`${base}/api/v1/oauth/token`, { method: 'POST', signal: AbortSignal.timeout(15000),
    body: new URLSearchParams({ client_id: 'gaia-winui', grant_type: 'authorization_code', redirect_uri: redirectUri,
      code: redirect.searchParams.get('code'), code_verifier: verifier }) });
  assert(response.ok, `Disposable OAuth exchange failed (${response.status})`);
  const result = await response.json();
  return { accessToken: result.access_token, refreshToken: result.refresh_token,
    expiresAt: new Date(JSON.parse(Buffer.from(result.access_token.split('.')[1], 'base64url')).exp * 1000).toISOString() };
}

async function writeReport(name, evidence, upstream) {
  assert(/^[a-z0-9-]+$/.test(name));
  const folder = path.join(framework, 'out/native-image-parity');
  await mkdir(folder, { recursive: true });
  await writeFile(path.join(folder, `${name}.json`), JSON.stringify({ at: new Date().toISOString(),
    evidence: sanitizeAcceptanceEvidence(evidence), upstream: sanitizeAcceptanceEvidence(upstream, 'upstream') }, null, 2));
}

/** A disposable database, storage root and user. No normal services/settings are changed. */
export async function startNativeImageAcceptance() {
  assert.equal(process.versions.node.split('.')[0], '24', 'Use the canonical backend Node 24 runtime; SQLite native bindings depend on it');
  const listener = createServer();
  await new Promise(resolve => listener.listen(0, '127.0.0.1', resolve));
  const port = listener.address().port;
  await new Promise(resolve => listener.close(resolve));
  assert.notEqual(port, 3001);
  const base = `http://127.0.0.1:${port}`;
  // Discovery needs a canonical HTTPS origin. All traffic still uses the disposable loopback listener.
  const origin = 'https://native-images.example.test';
  const template = await readFile(path.join(framework, 'apps/backend/config.yaml'), 'utf8');
  const credentials = parse(await readFile(path.join(framework, 'apps/backend/.env')));
  const tempRoot = await mkdtemp(path.join(tmpdir(), 'gaia-native-image-'));
  const email = `native-images-${randomUUID()}@example.test`;
  const password = `Fixture-${randomBytes(24).toString('hex')}!`;
  const env = {
    ...acceptanceEnvironment(template), ...createAcceptanceAuthEnvironment(base), HOST: '127.0.0.1', PORT: String(port), API_BASE_URL: origin,
    PUBLIC_API_BASE_URL: `${base}/api/v1`, AUTH_CLIENT_ENABLED_NATIVE_APPS: 'windows', AUTH_CLIENT_WEB_ALLOWED_ORIGIN_PRIMARY: origin,
    ALLOWED_ORIGINS: origin, FRONTEND_BASE_URL: origin, FRONTEND_ALLOWED_URLS: origin, NODE_ENV: 'development', GAIA_ENV: 'development',
    TMP: tempRoot, TEMP: tempRoot, TMPDIR: tempRoot,
    GAIA_FRAMEWORK_CONFIG_DIR: tempRoot, GAIA_DEPLOYMENT_MODE: 'standalone', GAIA_PROCESS_ROLE: 'combined',
    DATABASE_TYPE: 'sqlite', SQLITE_FILENAME: path.join(tempRoot, 'gaia.sqlite'), DATABASE_MIGRATIONS_MODE: 'auto',
    REDIS_ENABLED: 'false', QUEUE_PROVIDER: 'memory', DEFAULT_MODEL: 'openai/gpt-6-astra',
    GAIA_MAX_TOOL_CALL_ITERATIONS: '4', RUNS_QUEUE_ENABLED: 'true', RUNS_RECOVERY_PROJECTION_ENABLED: 'true',
    META_LLM_PROVIDER_ENABLED: 'true', META_IMAGES_PROVIDER_ENABLED: 'true', META_API_KEY: credentials.META_API_KEY,
    OPENAI_LLM_PROVIDER_ENABLED: 'true', OPENAI_API_KEY: credentials.OPENAI_API_KEY,
    GOOGLE_LLM_PROVIDER_ENABLED: 'true', GOOGLE_AI_API_KEY: credentials.GOOGLE_AI_API_KEY,
    IMAGE_EDITING_ENABLED: 'true', IMAGE_EDITING_TOOL_ENABLED: 'true', IMAGE_GENERATION_TOOL_ENABLED: 'true',
    AZURE_SPEECH_KEY: 'acceptance-unused', AZURE_SPEECH_REGION: 'eastus', AWS_DEFAULT_REGION: 'us-east-1',
    AWS_ACCESS_KEY_ID: 'acceptance-unused', AWS_SECRET_ACCESS_KEY: 'acceptance-unused',
    INITIAL_OWNER_EMAIL: email, INITIAL_OWNER_PASSWORD: password, GAIA_AUTH_EMAIL_ENABLED: 'true',
    PASSWORD_RESET_TOKEN_HMAC_KEY: randomBytes(48).toString('base64url'), EMAIL_CONFIRMATION_TOKEN_HMAC_KEY: randomBytes(48).toString('base64url'),
    IDENTITY_LINK_TOKEN_HMAC_KEY: randomBytes(48).toString('base64url'), TOOL_APPROVALS_ENABLED: 'true',
    TOOL_APPROVALS_PROVIDER_CONTINUATION_ENCRYPTION_KEY: randomBytes(32).toString('hex'),
    BLOB_STORAGE_ENABLED: 'true', BLOB_STORAGE_PROVIDER: 'filesystem', BLOB_STORAGE_FILESYSTEM_ROOT: path.join(tempRoot, 'blobs'),
    BLOB_STORAGE_DELIVERY_SIGNING_KEY: randomBytes(48).toString('base64url'), MAINTENANCE_ENABLED: 'false', MAINTENANCE_RUN_ON_STARTUP: 'false',
    OTEL_SDK_DISABLED: 'true', LOG_LEVEL: 'warn', GAIA_NATIVE_FRAMEWORK_ROOT: framework,
    ...(process.env.GAIA_NATIVE_ACCEPTANCE_PROFILE ? { GAIA_NATIVE_ACCEPTANCE_PROFILE: process.env.GAIA_NATIVE_ACCEPTANCE_PROFILE } : {}),
  };
  await writeFile(path.join(tempRoot, 'config.yaml'), template);
  const child = spawn(process.execPath, [fileURLToPath(new URL('provider-budget-hook.mjs', import.meta.url))], {
    cwd: tempRoot, env, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe', 'ipc'],
  });
  const upstream = [];
  // Retain only pre-listen diagnostics; provider/auth logs are never surfaced or saved.
  let startup = '';
  let listening = false;
  const recordStartup = chunk => { if (!listening) startup = (startup + chunk).slice(-8000); };
  child.stdout.on('data', recordStartup); child.stderr.on('data', recordStartup);
  child.on('message', value => { if (value?.type === 'native-image-upstream') upstream.push(value); });
  const cookies = new Map();
  let csrf;
  let refreshing;
  let androidBridge;
  async function request(route, body, expected = 200, method) {
    assert(route.startsWith('/api/v1/'), 'Only GAIA API routes are permitted');
    // Refresh before dispatch, never retry a mutation whose outcome may be uncertain.
    const access = cookies.get('gaia_access');
    const expires = access ? JSON.parse(Buffer.from(access.split('.')[1], 'base64url')).exp * 1000 : Infinity;
    if (route !== '/api/v1/auth/session/refresh' && Date.now() + 90_000 >= expires) {
      refreshing ??= request('/api/v1/auth/session/refresh', {}).then(value => { csrf = value.csrfToken ?? csrf; }).finally(() => { refreshing = undefined; });
      await refreshing;
    }
    const response = await fetch(`${base}${route}`, {
      method: method ?? (body === undefined ? 'GET' : 'POST'), signal: AbortSignal.timeout(220_000),
      headers: { accept: 'application/json', origin, 'content-type': 'application/json', 'X-GAIA-Client': 'gaia-web',
        cookie: [...cookies].map(([name, value]) => `${name}=${value}`).join('; '), ...(csrf ? { 'X-GAIA-CSRF': csrf } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    for (const cookie of response.headers.getSetCookie()) {
      const pair = cookie.split(';', 1)[0]; const at = pair.indexOf('='); cookies.set(pair.slice(0, at), pair.slice(at + 1));
    }
    const result = await response.json().catch(() => ({}));
    assert.equal(response.status, expected, `GAIA ${response.status}: ${result.code ?? result.error?.code ?? 'request_failed'}`);
    return result;
  }
  async function close() {
    if (androidBridge) {
      androidBridge.closeAllConnections();
      await new Promise(resolve => androidBridge.close(resolve));
    }
    if (child.exitCode === null && child.signalCode === null) {
      child.kill();
      await Promise.race([new Promise(resolve => child.once('exit', resolve)), delay(5000)]);
      if (child.exitCode === null && child.signalCode === null) child.kill('SIGKILL');
    }
    assert(path.resolve(tempRoot).startsWith(path.join(path.resolve(tmpdir()), 'gaia-native-image-')));
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 3, retryDelay: 500 });
  }
  try {
    await waitForBackend(child, base, env, () => startup);
    listening = true;
    startup = '';
    csrf = (await request('/api/v1/auth/login', { email, password })).csrfToken;
    assert(csrf && cookies.has('gaia_access'), 'Disposable sign-in failed');
    const catalogs = {
      chat: await request('/api/v1/models?type=llm'), images: await request('/api/v1/models?type=image'),
      editing: await request('/api/v1/images/edits/capabilities'), tools: await request('/api/v1/tools'),
    };
    assert(catalogs.editing.enabled, 'Backend image editing is not enabled');
    const nativeAuth = () => exchangeNativeCode(base, request);
    return { base, catalogs, upstream, request, nativeAuth, close,
      async openAndroidBridge() {
        assert(!androidBridge, 'Only one disposable Android fixture bridge is permitted');
        // This grants access ONLY to this disposable owner/database. Never uses retained app credentials.
        androidBridge = createHttpServer(async (req, res) => {
          if (req.method !== 'GET' || req.url !== '/session') { res.writeHead(404).end(); return; }
          try {
            const auth = await nativeAuth();
            res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
            res.end(JSON.stringify({ ...auth, apiBaseUrl: `${base}/api/v1/` }));
          } catch { res.writeHead(503).end(); }
        });
        await new Promise(resolve => androidBridge.listen(0, '127.0.0.1', resolve));
        return { bridgePort: androidBridge.address().port, backendPort: port };
      },
      writeReport: (name, evidence) => writeReport(name, evidence, upstream),
    };
  } catch (error) { await close(); throw error; }
}
