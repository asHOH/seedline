const workflow = "https://api.github.com/repos/asHOH/seedline/actions/workflows/workshop-stats.yml";
const history = "https://raw.githubusercontent.com/asHOH/seedline/stats/subscribers.csv";

export async function checkHour(now, token, request = fetch) {
  const hour = now.toISOString().slice(0, 13);
  const response = await request(history, { cache: "no-store" });
  if (!response.ok) throw new Error(`Read subscriber history: HTTP ${response.status}`);
  const csv = await response.text();
  if (!csv.startsWith("observed_at,subscribers,")) throw new Error("Unexpected subscriber history header");
  if (csv.split("\n").some(line => line.startsWith(hour + ":"))) return "already sampled";

  if (!token) throw new Error("Missing GITHUB_DISPATCH_TOKEN secret");
  const headers = {
    Authorization: `Bearer ${token}`,
    Accept: "application/vnd.github+json",
    "User-Agent": "seedline-workshop-scheduler",
  };
  const runs = await request(`${workflow}/runs?branch=main&per_page=10`, { headers, cache: "no-store" });
  if (!runs.ok) throw new Error(`Read collector runs: HTTP ${runs.status}`);
  if ((await runs.json()).workflow_runs.some(run => run.status !== "completed")) return "collector active";

  const dispatch = await request(`${workflow}/dispatches`, {
    method: "POST",
    headers: { ...headers, "Content-Type": "application/json" },
    body: JSON.stringify({ ref: "main", inputs: { cloudflare: true } }),
  });
  if (!dispatch.ok) throw new Error(`Dispatch collector: HTTP ${dispatch.status}`);
  return "dispatched";
}

export default {
  async scheduled(_event, env) {
    console.log(await checkHour(new Date(), env.GITHUB_DISPATCH_TOKEN));
  },
};
