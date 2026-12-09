import assert from "node:assert/strict";
import test from "node:test";
import { checkHour } from "./worker.mjs";

const time = new Date("2026-12-09T00:04:00Z");
const history = "observed_at,subscribers,workshop_notes_version,source,lifetime_subscriptions,views\n";

function mock(...responses) {
  const calls = [];
  return {
    calls,
    request: async (url, options) => {
      calls.push({ url, options });
      assert.ok(responses.length, "unexpected extra request");
      return responses.shift();
    },
  };
}

test("any timed observation in the UTC hour suppresses dispatch", async () => {
  const api = mock(new Response(history + "2026-12-09T00:01:00Z,12,,manual,,"));
  assert.equal(await checkHour(time, "test", api.request), "already sampled");
  assert.equal(api.calls.length, 1);
});

test("yesterday and date-only observations do not cover the new hour", async () => {
  const api = mock(new Response(history + "2026-12-08T23:59:59Z,8,,manual,,\n2026-12-09,9,,manual,,"),
    Response.json({ workflow_runs: [{ status: "completed", conclusion: "failure" }] }), new Response(null, { status: 204 }));
  assert.equal(await checkHour(time, "test", api.request), "dispatched");
  const { url, options } = api.calls[2];
  assert.match(url, /workshop-stats\.yml\/dispatches$/);
  assert.equal(options.method, "POST");
  assert.deepEqual(JSON.parse(options.body), { ref: "main", inputs: { cloudflare: true } });
});

test("queued work is allowed to finish before another attempt", async () => {
  const api = mock(new Response(history), Response.json({ workflow_runs: [{ status: "queued" }] }));
  assert.equal(await checkHour(time, "test", api.request), "collector active");
});

test("read and dispatch failures are not reported as success", async () => {
  const badHistory = mock(new Response("error", { status: 503 }));
  await assert.rejects(checkHour(time, "test", badHistory.request), /history: HTTP 503/);
  const rejected = mock(new Response(history), Response.json({ workflow_runs: [] }), new Response(null, { status: 403 }));
  await assert.rejects(checkHour(time, "test", rejected.request), /Dispatch collector: HTTP 403/);
});
