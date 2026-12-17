const SharePath = /^\/v1\/([A-Za-z0-9_-]{22})$/;
const TagBytes = 16;
const MaxBytes = 1_900_000;
const KeepMs = 90 * 24 * 60 * 60 * 1000;

// The free D1 database stops taking writes at 500 MB.
const BudgetBytes = 400_000_000;
const NetworkDailyBytes = 10_000_000;
const DailyBytes = 200_000_000;
const Everyone = "*";
const DayMs = 24 * 60 * 60 * 1000;
const EvictBatch = 25;
const EvictRounds = 10;

export default {
  async fetch(request, env) {
    const match = new URL(request.url).pathname.match(SharePath);
    if (!match) {
      return reply(404);
    }

    const ip = request.headers.get("CF-Connecting-IP") ?? "";
    const key = network(ip, 4);
    switch (request.method) {
      case "GET":
        return (await allowed(env.READS, key)) ? get(env, match[1]) : reply(429, cors(env));
      case "PUT":
        return (await allowed(env.UPLOADS, key)) ? put(request, env, match[1], network(ip, 3)) : reply(429);
      default:
        return reply(405);
    }
  },

  async scheduled(controller, env) {
    await deleteExpired(env, controller.scheduledTime);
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

function network(ip, groups) {
  if (!ip.includes(":")) {
    return ip;
  }

  const [head, tail] = ip.toLowerCase().split("::");
  const left = head ? head.split(":") : [];
  const right = tail ? tail.split(":") : [];
  const zeros = tail === undefined ? [] : Array(8 - left.length - right.length).fill("0");
  return [...left, ...zeros, ...right].slice(0, groups).map((g) => g.replace(/^0+(?=.)/, "")).join(":");
}

async function allowed(limiter, key) {
  return Boolean(limiter) && (await limiter.limit({ key })).success;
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

async function put(request, env, id, uploader) {
  // Browsers always send Origin, so this keeps web pages from using the API as free storage.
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
    const day = Math.floor(now / DayMs);
    if (!(await reserve(env, day, uploader, box.byteLength, NetworkDailyBytes))) {
      return reply(429);
    }

    if (!(await reserve(env, day, Everyone, box.byteLength, DailyBytes))) {
      return reply(503);
    }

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

async function reserve(env, day, network, size, limit) {
  const counted = await env.DB.prepare(
    "INSERT INTO quota (day, network, bytes) VALUES (?1, ?2, ?3) " +
      "ON CONFLICT (day, network) DO UPDATE SET bytes = bytes + excluded.bytes WHERE quota.bytes + excluded.bytes <= ?4",
  )
    .bind(day, network, size, limit)
    .run();
  return counted.meta.changes > 0;
}

async function deleteExpired(env, now) {
  const today = Math.floor(now / DayMs);
  await env.DB.batch([
    env.DB.prepare("DELETE FROM shares WHERE created <= ?").bind(now - KeepMs),
    env.DB.prepare("DELETE FROM quota WHERE day < ?").bind(today),
  ]);
}

async function makeRoom(env, size, now) {
  await deleteExpired(env, now);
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
