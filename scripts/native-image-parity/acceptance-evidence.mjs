const uuid = /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i;
const models = /^(?:openai\/(?:gpt-image-2(?:\.5-(?:flare|sunburst))?|gpt-6-astra)|meta\/(?:muse-image-1\.0|muse-spark)|google\/gemini-(?:3\.1-flash(?:-lite)?|3-pro)-image)$/;
const categories = new Set(['pass', 'fail', 'blocked', 'unverified', 'completed', 'failed', 'cancelled', 'running', 'queued', 'requires_approval', 'ready', 'generate_image', 'edit_image', 'GET', 'POST', 'image/png', 'image/jpeg', 'image/webp', 'png', 'jpeg', 'webp', 'openai', 'google', 'meta']);
const structures = new Set(['evidence', 'upstream', 'results', 'images', 'tools', 'checks', 'models']);
const counters = new Set(['width', 'height', 'bytes', 'fileSize', 'count', 'images', 'requests', 'imageParts', 'sequence', 'outputs', 'outputCompression']);
const flags = new Set(['passed', 'editLabels', 'transparent', 'approved', 'reopened', 'byteExact', 'stable']);
const strings = new Set(['status', 'outcome', 'tool', 'functionName', 'tools', 'mimeType', 'format', 'outputFormat', 'method', 'provider']);

/** Report evidence is data, not a free-text log: unknown keys/strings are deliberately omitted. */
export function sanitizeAcceptanceEvidence(value, key = 'evidence', depth = 0) {
  if (depth > 8) return undefined;
  if (Array.isArray(value)) return value.slice(0, 100).map(item => sanitizeAcceptanceEvidence(item, key, depth + 1)).filter(item => item !== undefined);
  if (value && typeof value === 'object') {
    if (!structures.has(key)) return undefined;
    return Object.fromEntries(Object.entries(value).flatMap(([name, item]) => {
      const safe = sanitizeAcceptanceEvidence(item, name, depth + 1);
      return safe === undefined ? [] : [[name, safe]];
    }));
  }
  return sanitizeScalar(value, key);
}

function sanitizeScalar(value, key) {
  if (typeof value === 'number') return counters.has(key) && Number.isSafeInteger(value) && value >= 0 ? value : undefined;
  if (typeof value === 'boolean') return flags.has(key) ? value : undefined;
  if (typeof value !== 'string') return undefined;
  return sanitizeLabel(value, key);
}

function sanitizeLabel(value, key) {
  if (/^(?:runId|conversationId|messageId|mediaId|toolInvocationId)$/.test(key)) return uuid.test(value) ? value : undefined;
  if (key === 'sha256') return /^[a-f0-9]{64}$/i.test(value) ? value : undefined;
  if (key === 'model' || key === 'models') return models.test(value) ? value : undefined;
  return strings.has(key) && categories.has(value) ? value : undefined;
}
