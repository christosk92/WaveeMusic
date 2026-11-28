// Wavee's anonymous daily "still in use" count. The app sends at most one ping a day (docs/guide/usage-count.md):
//
//   POST https://ping.cproducts.dev/v1/ping
//   Content-Type: application/json
//   {"v":"0.4.0","ch":"store","arch":"x64","w":1,"m":0,"n":0}
//
// and this Worker turns each valid one into ONE Analytics Engine data point. There is no install id, and nothing
// about the request is kept: the IP goes to the rate limiter only (`rateLimitKey`), headers and body are read for
// validation only, and nothing is ever logged (no console.* here; Workers Logs are off in wrangler.toml).
//
// Every answer has an empty body: 204 accepted, 400 anything malformed, 404 wrong path, 405 wrong method, 429 rate
// limited. No CORS headers: the caller is the desktop app, not a browser.

export interface Env {
  /** wrangler.toml [[analytics_engine_datasets]] — dataset `wavee_usage`. */
  USAGE: AnalyticsEngineDataset;
  /** wrangler.toml [[ratelimits]] — 10/min per IP. */
  RATE: RateLimiter;
}

/** The subset of the Cloudflare Rate Limiting binding this worker uses. */
export interface RateLimiter {
  limit(options: { key: string }): Promise<{ success: boolean }>;
}

/** A valid body is ~60 bytes; anything past this is not a ping. Checked on Content-Length AND on the bytes read. */
export const MAX_BODY_BYTES = 256;

const PATH = "/v1/ping";
const CHANNELS = ["store", "github", "zip"] as const;
const ARCHES = ["x64", "arm64"] as const;
const KEYS = ["v", "ch", "arch", "w", "m", "n"] as const;
/** Digits-only semver, each part 1–4 digits without a leading zero (just "0" is fine): 0.4.0, 12.0.1003. */
const VERSION = /^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$/;

type Channel = (typeof CHANNELS)[number];
type Arch = (typeof ARCHES)[number];
type Flag = 0 | 1;

export interface Ping {
  v: string;
  ch: Channel;
  arch: Arch;
  /** First ping this ISO week (UTC) on this install. */
  w: Flag;
  /** First ping this calendar month (UTC). */
  m: Flag;
  /** First ping ever — a new install. Implies w and m. */
  n: Flag;
}

function empty(status: number, headers?: Record<string, string>): Response {
  return new Response(null, { status, headers });
}

/** Rate limiting binding key. This is the ONLY place the connecting IP is read; it is handed straight to
 *  Cloudflare's own rate-limiting infrastructure and never appears in the data point, a log line, or anywhere
 *  else in this worker — see PRIVACY.md "Usage count". */
function rateLimitKey(request: Request): string {
  return request.headers.get("cf-connecting-ip") ?? "unknown";
}

function isFlag(x: unknown): x is Flag {
  return x === 0 || x === 1;
}

/** The whole contract: a JSON object with exactly the six keys, each of exactly its type and value set. Strings
 *  are never coerced ("1", true and 1.5 are not flags) and `n:1` without `w:1` and `m:1` is a contradiction. */
export function parsePing(value: unknown): Ping | null {
  if (typeof value !== "object" || value === null || Array.isArray(value)) return null;
  const o = value as Record<string, unknown>;
  const keys = Object.keys(o);
  if (keys.length !== KEYS.length || !KEYS.every((k) => Object.prototype.hasOwnProperty.call(o, k))) return null;
  const { v, ch, arch, w, m, n } = o;
  if (typeof v !== "string" || !VERSION.test(v)) return null;
  if (typeof ch !== "string" || !(CHANNELS as readonly string[]).includes(ch)) return null;
  if (typeof arch !== "string" || !(ARCHES as readonly string[]).includes(arch)) return null;
  if (!isFlag(w) || !isFlag(m) || !isFlag(n)) return null;
  if (n === 1 && (w !== 1 || m !== 1)) return null;
  return { v, ch: ch as Channel, arch: arch as Arch, w, m, n };
}

/** Reads at most `cap` bytes of the body; null when there are more (a missing or lying Content-Length must not
 *  get a large body through). */
async function readCapped(request: Request, cap: number): Promise<Uint8Array | null> {
  if (!request.body) return new Uint8Array(0);
  const reader = request.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > cap) {
      await reader.cancel();
      return null;
    }
    chunks.push(value);
  }
  const out = new Uint8Array(total);
  let at = 0;
  for (const c of chunks) {
    out.set(c, at);
    at += c.byteLength;
  }
  return out;
}

export async function handle(request: Request, env: Env): Promise<Response> {
  const url = new URL(request.url);
  if (url.pathname !== PATH) return empty(404);
  if (request.method !== "POST") return empty(405, { Allow: "POST" });

  const rl = await env.RATE.limit({ key: rateLimitKey(request) });
  if (!rl.success) return empty(429);

  const contentType = request.headers.get("content-type") ?? "";
  if (!contentType.toLowerCase().startsWith("application/json")) return empty(400);

  const contentLength = request.headers.get("content-length");
  if (contentLength !== null && (!/^[0-9]{1,6}$/.test(contentLength) || Number(contentLength) > MAX_BODY_BYTES)) {
    return empty(400);
  }

  const bytes = await readCapped(request, MAX_BODY_BYTES);
  if (bytes === null || bytes.byteLength === 0) return empty(400);

  let parsed: unknown;
  try {
    parsed = JSON.parse(new TextDecoder("utf-8", { fatal: true, ignoreBOM: false }).decode(bytes));
  } catch {
    return empty(400);
  }
  const ping = parsePing(parsed);
  if (!ping) return empty(400);

  // One data point, nothing else. Index = channel: Analytics Engine samples per index value, so a busy channel
  // (store) never thins out the small ones (github, zip); at Wavee's volume nothing is sampled at all (README).
  env.USAGE.writeDataPoint({
    indexes: [ping.ch],
    blobs: [ping.ch, ping.v, ping.arch],
    doubles: [1, ping.w, ping.m, ping.n],
  });
  return empty(204);
}

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    try {
      return await handle(request, env);
    } catch {
      // Deliberately silent: there is nothing to log that would not be about the request itself.
      return empty(500);
    }
  },
};
