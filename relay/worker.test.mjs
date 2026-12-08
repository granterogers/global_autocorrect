// D236: node relay/worker.test.mjs
import assert from "node:assert/strict";
import worker, { clean, fence, issue } from "./worker.js";

const ok = { Id: "abc123def456", CreatedUtc: "2026-12-08T18:00:00Z", AppVersion: "2.16.0", Program: "WhatsApp",
  Description: "It changed my word", Wrote: "teh", Wanted: "the", RecentEvents: ["layer=instant result=fixed"] };

assert.equal(clean({ ...ok, Id: "../x" }), null);
assert.equal(clean({ Id: "abc123def456" }), null);                         // nothing to report
assert.equal(clean({ ...ok, ScreenshotPng: "AAAA" }).png, null);            // not a picture
assert.equal(clean({ ...ok, Description: "x".repeat(9000) }).description.length, 4000);

// Text a reporter writes can't break out of its fence or mention anyone.
assert.ok(fence("a ``` b").startsWith("````text"));
const i = issue(clean({ ...ok, Description: "@someone ```\n# heading" }), null);
assert.ok(!i.title.includes("@"));
assert.ok(i.body.includes("````text\n@someone ```"));

const env = { REPORTS_TOKEN: "t", REPORTS_REPO: "o/r" };
const post = (body, type = "application/json") =>
  worker.fetch(new Request("https://relay.example/report", { method: "POST", headers: { "content-type": type }, body }), env);
assert.equal((await post("{}", "text/plain")).status, 415);
assert.equal((await post("nope")).status, 400);
assert.equal((await post("{}")).status, 422);
assert.equal((await worker.fetch(new Request("https://relay.example/"), env)).status, 404);

const calls = [];
globalThis.fetch = async (url, init) => { calls.push([url, JSON.parse(init.body)]); return new Response("{}", { status: 201 }); };
const res = await post(JSON.stringify({ ...ok, ScreenshotPng: "iVBORw0KGgoAAAA=" }));
assert.equal(res.status, 202);
assert.match(calls[0][0], /repos\/o\/r\/contents\/screenshots\/2026-12-08\/abc123def456\.png$/);
assert.match(calls[1][0], /repos\/o\/r\/issues$/);
assert.ok(calls[1][1].body.includes("teh"));

globalThis.fetch = async () => new Response("", { status: 500 });
assert.equal((await post(JSON.stringify(ok))).status, 502);   // the app tries again later
console.log("relay: all tests passed");
