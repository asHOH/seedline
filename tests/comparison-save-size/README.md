# Comparison save-size study

Candidate records added **52–63 KiB per full-run history (+36–66%)**. Vanilla's **5 MiB / 100-file cloud limit** reduces homogeneous-workload retention from **33–53 to 24–32 runs**, without deleting local files.

Compact JSON with identical fields reduces added data to **26–32 KiB**. Compacting whole histories would retain **46–67 runs** in these workloads.

Measurements use 21 v0.114.0 histories, including three modded full runs. Boundaries, addresses and coordinates were modeled, not captured live. [Results](results.json), [model](model.cjs), [serializer](measure.ps1) and [tests](model.test.cjs) retain evidence. Re-measure actual recorder output.
