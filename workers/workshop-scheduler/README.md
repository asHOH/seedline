# Workshop scheduler and subscriber history

Tracks Steam Workshop subscriber counts and Simplified Chinese mod rankings on the `stats` branch.

## Data series

- **[Hourly observations](https://github.com/asHOH/seedline/blob/stats/subscribers.csv):** current subscribers, lifetime subscriptions, Workshop views, and the newest public change note's version. Blank fields mean unknown. Times are UTC except the date-only manual entry (Shanghai). To take an extra sample, run the [workshop-stats workflow](https://github.com/asHOH/seedline/actions/workflows/workshop-stats.yml) on `main`.
- **Summary script:** run `./scripts/show-workshop-stats.ps1` from the repo root for the latest sample's age and 1- and 7-day net subscriber changes (comparing against the closest timestamp within one hour of the target).
- **[Rank history](https://github.com/asHOH/seedline/blob/stats/ranks.csv):** one scan per six-hour UTC window after a successful collector run. Total counts distinct Workshop listings whose Simplified Chinese title or description preview contains Han characters without kana or Hangul in that field; rank is one plus the number with more current subscribers than Seedline.

## Cloudflare Worker deployment

`worker.mjs` checks every 15 minutes and dispatches the GitHub collector workflow if the current UTC hour has no observation.

From this directory:

```powershell
npx wrangler@4 deploy
npx wrangler@4 secret put GITHUB_DISPATCH_TOKEN
```

Use a fine-grained token for this repository with `Actions: write`. Remove GitHub Actions' `schedule` trigger only after three consecutive UTC hours each have a `cloudflare` CSV row matched to a scheduled Worker log of `dispatched`.
