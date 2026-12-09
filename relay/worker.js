// D236: the bug-report relay. The app (BugOutbox) POSTs a report the user chose to send; this Worker files it as an
// issue in a private GitHub repository, with the screenshot as a file beside it. App users need no account of any
// kind: only the developer's Cloudflare account runs this, and only it holds the GitHub token (a Worker secret).
//
// Bindings (wrangler.toml, secrets set by .github/workflows/relay.yml):
//   REPORTS_TOKEN   fine-grained token: Issues and Contents read/write on REPORTS_REPO only
//   REPORTS_REPO   "owner/name" of the private repository reports go to
//   LIMITER        optional rate limit (per address)
//
// Answers, as BugOutbox reads them: 202 taken; 400/413/415/422 never acceptable (the app drops it); 429 and 5xx try
// again later. Nothing but the report is kept: no address, no headers.

const MAX_BODY = 6 * 1024 * 1024;          // a 4 MB picture in base64, plus text
const MAX_TEXT = 4000;
const MAX_EVENTS = 400;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname !== "/report") return new Response("Not found", { status: 404 });
    if (request.method !== "POST") return new Response("Method not allowed", { status: 405, headers: { Allow: "POST" } });
    if (!(request.headers.get("content-type") || "").toLowerCase().startsWith("application/json"))
      return new Response("JSON only", { status: 415 });
    if (Number(request.headers.get("content-length") || 0) > MAX_BODY) return new Response("Too large", { status: 413 });

    if (env.LIMITER) {
      const { success } = await env.LIMITER.limit({ key: request.headers.get("cf-connecting-ip") || "unknown" });
      if (!success) return new Response("Slow down", { status: 429 });
    }

    const raw = await request.arrayBuffer();
    if (raw.byteLength > MAX_BODY) return new Response("Too large", { status: 413 });
    let r;
    try { r = JSON.parse(new TextDecoder().decode(raw)); } catch { return new Response("Not JSON", { status: 400 }); }
    const report = clean(r);
    if (!report) return new Response("Not a report", { status: 422 });

    try {
      await file(report, env);
    } catch (e) {
      // Why, in our own words only ("issue 401", "relay not configured"): never the token or the report.
      const why = /^(relay not configured|screenshot \d{3}|issue \d{3})$/.test(e?.message || "") ? e.message : "GitHub unreachable";
      return new Response(`Could not file the report (${why})`, { status: 502 });
    }
    return new Response(JSON.stringify({ id: report.id }), { status: 202, headers: { "content-type": "application/json" } });
  },
};

/** The report's fields, typed and cut to their limits; null when it isn't one. */
export function clean(r) {
  if (!r || typeof r !== "object") return null;
  const text = (v, max = MAX_TEXT) => (typeof v === "string" ? v.slice(0, max) : null);
  const id = text(r.Id, 32);
  if (!id || !/^[A-Za-z0-9]{6,32}$/.test(id)) return null;
  const description = text(r.Description) || "";
  const wrote = text(r.Wrote);
  const wanted = text(r.Wanted);
  let png = typeof r.ScreenshotPng === "string" && /^[A-Za-z0-9+/=]+$/.test(r.ScreenshotPng) ? r.ScreenshotPng : null;
  if (png && !png.startsWith("iVBORw0KGgo") && !png.startsWith("/9j/")) png = null;   // PNG or JPEG only
  if (!description && !wrote && !png) return null;
  const events = Array.isArray(r.RecentEvents) ? r.RecentEvents.filter((e) => typeof e === "string").slice(-MAX_EVENTS).map((e) => e.slice(0, 300)) : [];
  return {
    id,
    created: text(r.CreatedUtc, 40) || "",
    version: text(r.AppVersion, 40) || "unknown",
    program: text(r.Program, 64),
    description, wrote, wanted, png, events,
  };
}

/** Text shown literally in Markdown: inside a fence it can't run, link, or mention anyone. */
export function fence(s) {
  const t = String(s);
  let ticks = "```";
  while (t.includes(ticks)) ticks += "`";
  return `${ticks}text\n${t}\n${ticks}`;
}

/** The issue: a title and a body (exported for the tests). */
export function issue(report, screenshotPath) {
  const one = (s) => String(s).replace(/[\r\n]+/g, " ").replace(/[@#`<>\[\]]/g, "").slice(0, 80);
  const title = `Report ${report.id}: ${one(report.description || report.wrote || "screenshot")}`;
  const parts = [
    `**App** ${one(report.version)} · **Program** ${one(report.program || "not known")} · **Sent** ${one(report.created)}`,
    "### What happened", fence(report.description || "(nothing written)"),
  ];
  if (report.wrote !== null) parts.push("### What it wrote", fence(report.wrote));
  if (report.wanted !== null) parts.push("### What they wanted", fence(report.wanted));
  if (screenshotPath) parts.push("### Screenshot", `\`${screenshotPath}\` in this repository`);
  parts.push(`### What the app did (${report.events.length} events, no typed text)`, fence(report.events.join("\n") || "(none)"));
  return { title, body: parts.join("\n\n"), labels: ["report"] };
}

async function file(report, env) {
  const repo = env.REPORTS_REPO;
  if (!env.REPORTS_TOKEN || !/^[\w.-]+\/[\w.-]+$/.test(repo || "")) throw new Error("relay not configured");
  const gh = (path, method, body) =>
    fetch(`https://api.github.com/repos/${repo}/${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${env.REPORTS_TOKEN}`,
        Accept: "application/vnd.github+json",
        "User-Agent": "global-autocorrect-relay",
        "X-GitHub-Api-Version": "2022-11-28",
      },
      body: JSON.stringify(body),
    });

  let shot = null;
  if (report.png) {
    const ext = report.png.startsWith("/9j/") ? "jpg" : "png";
    shot = `screenshots/${report.created.slice(0, 10) || "undated"}/${report.id}.${ext}`;
    const put = await gh(`contents/${shot}`, "PUT", { message: `Screenshot for report ${report.id}`, content: report.png });
    if (!put.ok && put.status !== 422) throw new Error(`screenshot ${put.status}`);   // 422: already there (a resend)
  }
  const res = await gh("issues", "POST", issue(report, shot));
  if (!res.ok) throw new Error(`issue ${res.status}`);
}
