# Comparison save-size study

Candidate records added **52–63 KiB per full-run history (+36–66%)**. Vanilla's **5 MiB / 100-file cloud limit** reduces homogeneous-workload retention from **33–53 to 24–32 runs**, without deleting local files.

Compact JSON with identical fields reduces added data to **26–32 KiB**. Compacting whole histories would retain **46–67 runs** in these workloads.

Projections use 21 v0.114.0 histories, including three modded full runs. Boundaries, addresses and coordinates were modeled. [Results](results.json), [model](model.cjs), [serializer](measure.ps1) and [tests](model.test.cjs) retain evidence.

## Recorder fixtures

In-engine fixtures measure actual recorder output, not complete-run growth. Added bytes include the JSON field. [Recorded results](recorded-results.json) and [checks](recorded.test.cjs).

| Fixture | Offers | Added history bytes | Added checkpoint bytes |
|---|---:|---:|---:|
| Rewards, shop, transformations, grid and chest | 21 | 13,989 | 13,920 |
| Wongos bargain bin | 2 | 1,535 | 1,466 |
| Wongos featured item | 2 | 1,519 | 1,450 |
| Wongos mystery box | 2 | 1,568 | 1,499 |
| Wongos leave | 1 | 1,104 | 1,035 |
| Fake Merchant purchase and reloaded loot | 2 | 1,838 | 1,769 |
| Ancient with Sea Glass | 1 | 1,430 | 1,361 |
| Relic Trader | 1 | 1,349 | 1,280 |
