// Stores encrypted duties for short links. The key that opens one never reaches this server.
const SharePath = /^\/v1\/([A-Za-z0-9_-]{22})$/;
const TagBytes = 16;
const MaxBytes = 1_900_000;
const KeepMs = 90 * 24 * 60 * 60 * 1000;

// The free D1 database stops taking writes at 500 MB, so the oldest links make room before that.
const BudgetBytes = 400_000_000;
const EvictBatch = 25;
const EvictRounds = 10;

export default {
  async fetch(request, env) {
    const match = new URL(request.url).pathname.match(SharePath);
    if (!match) {
      return reply(404);
    }

    const ip = request.headers.get("CF-Connecting-IP") ?? "";
    switch (request.method) {
      case "GET":
        return (await allowed(env.READS, ip)) ? get(env, match[1]) : reply(429, cors(env));
      case "PUT":
        return (await allowed(env.UPLOADS, ip)) ? put(request, env, match[1]) : reply(429);
      default:
        return reply(405);
    }
  },
};

function reply(status, headers = {}, body = null) {
  return new Response(body, {
    status,
    headers: { "X-Content-Type-Options": "nosniff", "Cache-Control": "no-store", ...headers },
  });
}

function cors(env) {
  return { "Access-Control-Allow-Origin": env.VIEWER_ORIGIN, Vary: "Origin" };
}

async function allowed(limiter, ip) {
  return !limiter || (await limiter.limit({ key: ip })).success;
}

async function get(env, id) {
  const row = await env.DB.prepare("SELECT box FROM shares WHERE id = ? AND created > ?")
    .bind(id, Date.now() - KeepMs)
    .first();
  if (!row) {
    return reply(404, cors(env));
  }

  return reply(200, { ...cors(env), "Content-Type": "application/octet-stream" }, new Uint8Array(row.box));
}

async function put(request, env, id) {
  // Only the plugin uploads. Browsers always send Origin, so no web page can use this as free storage.
  if (request.headers.has("Origin")) {
    return reply(403);
  }

  const box = await readCapped(request.body);
  if (!box) {
    return reply(413);
  }

  const now = Date.now();
  const kept = await env.DB.prepare("UPDATE shares SET created = ? WHERE id = ?").bind(now, id).run();
  if (kept.meta.changes > 0) {
    return reply(200);
  }

  try {
    await makeRoom(env, box.byteLength, now);
    await env.DB.prepare("INSERT OR IGNORE INTO shares (id, box, size, created) VALUES (?, ?, ?, ?)")
      .bind(id, box, box.byteLength, now)
      .run();
  } catch {
    return reply(503);
  }

  return reply(201);
}

async function readCapped(body) {
  if (!body) {
    return null;
  }

  const chunks = [];
  let size = 0;
  const reader = body.getReader();
  for (;;) {
    const { done, value } = await reader.read();
    if (done) {
      break;
    }

    size += value.byteLength;
    if (size > MaxBytes) {
      await reader.cancel();
      return null;
    }

    chunks.push(value);
  }

  if (size <= TagBytes) {
    return null;
  }

  const box = new Uint8Array(size);
  let at = 0;
  for (const chunk of chunks) {
    box.set(chunk, at);
    at += chunk.byteLength;
  }

  return box;
}

async function makeRoom(env, size, now) {
  await env.DB.prepare("DELETE FROM shares WHERE created <= ?").bind(now - KeepMs).run();
  for (let round = 0; round < EvictRounds; round++) {
    const { bytes } = await env.DB.prepare("SELECT bytes FROM usage").first();
    if (bytes + size <= BudgetBytes) {
      return;
    }

    await env.DB.prepare("DELETE FROM shares WHERE id IN (SELECT id FROM shares ORDER BY created LIMIT ?)")
      .bind(EvictBatch)
      .run();
  }
}
