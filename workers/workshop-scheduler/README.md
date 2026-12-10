# Workshop scheduler and subscriber history

Tracks Steam Workshop subscribers and Simplified Chinese rankings on the `stats` branch.

- **[subscribers.csv](https://github.com/asHOH/seedline/blob/stats/subscribers.csv):** hourly subscribers, lifetime subscriptions, views, and latest public change-note version (blank = unknown; UTC except date-only Shanghai entry). Ad-hoc sample: [workshop-stats.yml](https://github.com/asHOH/seedline/actions/workflows/workshop-stats.yml) on `main`.
- **Summary:** `./scripts/show-workshop-stats.ps1` (latest age + 1-/7-day net changes within 1h).
- **[ranks.csv](https://github.com/asHOH/seedline/blob/stats/ranks.csv):** 6-hour UTC scan. Total = distinct listings with Han-only (no kana/Hangul) `zhs` title/preview; rank = 1 + listings with more subscribers.

## Cloudflare Worker

`worker.mjs` runs every 15 minutes and dispatches the collector if the current UTC hour has no observation:

```powershell
npx wrangler@4 deploy
npx wrangler@4 secret put GITHUB_DISPATCH_TOKEN  # fine-grained repo token, Actions: write
```

Remove GitHub Actions' `schedule` trigger only after 3 consecutive UTC hours have `cloudflare` CSV rows matched to `dispatched` Worker logs.
