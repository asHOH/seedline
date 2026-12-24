# Archiving floor checkpoints

Three full Ironclad wins produced 148 floor entries and 67 combat victories. Compressing each run as one stream saved **95.1%** over compressing each checkpoint independently for entries alone, and **96.3%** with victories included.

Victories preserve the state after combat, before rewards. Including them added just 4.4–4.5 KiB per finished archive, but required **45% more checkpoint writes** and **47% more space** for the loose files across the three runs. Only storage size was measured for entries alone. All timings include victories.

## Storage

Sizes are in bytes. Each compressed layout uses one file per run with the same index for a given set of checkpoints. The columns differ in where the compressor starts a new stream. Ordinary history and Continue saves are separate.

### Entries only

| Seed | Entries | Per checkpoint | Per act | Whole run |
|---|---:|---:|---:|---:|
| CANDYGEM2330 | 48 | 810,039 | 72,361 | 40,141 |
| DELIVERY2802 | 51 | 822,578 | 71,089 | 40,251 |
| DOCKS2819 | 49 | 793,190 | 69,771 | 38,597 |
| Total | 148 | 2,425,807 | 213,221 | 118,989 |

### Entries and victories

| Seed | Entries + victories | Raw JSON | Per checkpoint | Per act | Whole run |
|---|---:|---:|---:|---:|---:|
| CANDYGEM2330 | 48 + 22 | 10,004,608 | 1,203,700 | 77,841 | 44,697 |
| DELIVERY2802 | 51 + 22 | 9,531,280 | 1,193,505 | 75,862 | 44,805 |
| DOCKS2819 | 49 + 23 | 9,271,900 | 1,175,841 | 75,170 | 43,209 |
| Total | 148 + 67 | 28,807,788 | 3,573,046 | 228,873 | 132,711 |

Each whole-run archive would occupy 44 KiB rounded up to 4 KiB blocks, or about 43 MiB for 1,000 similar wins. This excludes filesystem metadata, future checkpoint IDs inside saves and production integrity checks.

Omitting just the Act 3 boss victories saved 368, 537 and 560 bytes respectively. The Ascension 10 runs have two Act 3 boss victories each. Omitting both would lose the first boss's pre-reward state. The second boss's entry would still be available.

## During play

Independent streams let an unfinished run keep adding saves without recompressing earlier floors. At run end, separate files for entries alone would occupy 876–900 KiB per run, rising to 1,300–1,308 KiB with victories. These estimates round each stream and a separate index up to 4 KiB blocks. They exclude backups, abandoned branches and filesystem metadata.

### Checkpoint write strategies

**Write each checkpoint independently and pack the run once after history commits.** This had the lowest latency during play and the least total work, even including finalization. It needs temporary space for separate files. If packing is interrupted, the loose files remain usable. All three strategies produced byte-identical finished archives for each run.

| Strategy | Median write | 95th percentile | Last ten writes, median | Finish | Total per run |
|---|---:|---:|---:|---:|---:|
| Separate files, pack once | 3.12 ms | 3.85 ms | 3.65 ms | 66 ms | 289 ms |
| Reopen and recompress on every write | 11.33 ms | 24.75 ms | 23.86 ms | — | 895 ms |
| Retain raw saves and recompress on every write | 9.75 ms | 21.48 ms | 20.79 ms | — | 777 ms |

The two whole-run strategies save space during play. Reopening the archive needs no persistent raw cache. Retaining the saves avoids reading prior files but keeps 8.84–9.54 MiB of raw data alive by the final checkpoint. Both repeatedly compress the same earlier floors.

| Strategy | Compressor input | Archive bytes read | Archive bytes written | Peak disk space |
|---|---:|---:|---:|---:|
| Separate files, pack once | 18.32 MiB | 1.18 MiB | 1.18 MiB | 1,356 KiB |
| Reopen and recompress | 253.39 MiB | 1.74 MiB | 1.78 MiB | 88 KiB |
| Retain and recompress | 253.39 MiB | 0 | 1.78 MiB | 88 KiB |

Byte counts are means per run including finalization. Disk space is the largest simultaneous footprint including temporary files, rounded per file to 4 KiB blocks. The write experiment stores an index row and count inside each separate file, unlike the separate-index estimate above. Counts exclude filesystem metadata, the ordinary saves and the source recordings.

In fresh processes, separate files raised the peak working set by a median **7.0 MiB during play** and **15.1 MiB including finalization**. Reopening raised it by 22.7 MiB and retaining the raw saves by 23.4 MiB. These are high-water marks, including first-use and temporary allocations. They do not measure how much memory stays live between saves. Each strategy ran five times per seed, loading just the next save on demand.

#### Write experiment

Replay all 215 checkpoints from the three recordings in order, starting each run empty. Use the [same encoder and index](#method) for all strategies. Generate checkpoint IDs once per recording and share them across strategies. Archive bytes match within a study invocation. New invocations generate fresh IDs. Supply one frozen save at a time. For the reopen case, read the last compressed archive once and stream its decoded checkpoints through a reusable buffer. For the memory case, pass the retained bytes to the encoder directly.

Each update includes encoding and publication. Model the successful `ModStorage.WriteBytes` path with a temporary file, `Flush(true)` and same-directory replacement. Separate-file finalization reads each checkpoint, writes and publishes the packed archive, compares the file to the encoded bytes and deletes the loose files. The two whole-run strategies already have their final output on these uninterrupted wins. Rewind or backup recovery may require filtering the archive to match the committed route. These are local file timings, excluding game callbacks, path validation, retries, background scheduling and recovery from a restart.

Check every published save and index against the recordings in an untimed pass. Then run 12 rounds per seed and strategy, rotating seed and strategy order, with no delays between saves. Preload the source recordings outside the timers. Check every timed final archive against the verified output. Write statistics pool 2,580 updates per strategy. Finish and total times are medians over 36 runs each. Total time sums the individual operations in a run. A slow write is not necessarily a dropped frame, since the study ran outside the game.

The main experiment ran on Windows 11's Balanced power plan. An independent BenchmarkDotNet ShortRun check under High Performance also favored separate files on DELIVERY2802. Mean totals were 147 ms for separate files, 557 ms for reopening and 463 ms for retaining the saves. The longer default job measured 460 ms for reopening. Use the ordering as evidence, not the exact timings on another machine.

## Retrieval and finalization

On DELIVERY2802, reading the last entry took about 1.7 ms from the whole run versus 0.23 ms independently. The read stopped at that entry, before the last victory. A longer measurement of the same read averaged 1.80 ms (standard deviation 0.13 ms). A single stream trades direct access and isolation from earlier corruption for a smaller archive.

| Layout | Floor 1 | Floor 26 | Floor 51 | Peak increase, floor 51 | Repack time | Peak increase, repack |
|---|---:|---:|---:|---:|---:|---:|
| Per checkpoint | 0.09 ms | 0.19 ms | 0.23 ms | 2.1 MiB | — | — |
| Per act | 0.25 ms | 0.87 ms | 1.35 ms | 4.7 MiB | 23 ms | 11.6 MiB |
| Whole run | 1.10 ms | 1.15 ms | 1.68 ms | 4.7 MiB | 21 ms | 15.1 MiB |

Reads open the file, parse the index, seek to the stream, skip earlier bytes with a 32 KiB buffer and return the target JSON. Repacking in the table opens one indexed file of independent streams, decompresses one checkpoint at a time and writes a new indexed file.

Starting from **73 separate files** and their index instead produced a byte-identical whole-run archive in **26 ms** with a **14.6 MiB** peak increase. Both repack measurements exclude publication, durable flush, verification and deletion.

Times are warm-cache means from BenchmarkDotNet 0.15.8 ShortRun (three measured iterations) on Windows 11, Ryzen 9 8940HX, .NET 10.0.15 Release. The longer measurement used its default job. Treat small differences as noise. Memory is the median increase in process peak working set for one operation across five fresh processes, including first-use overhead. Neither measure includes game loading.

## Method

Use the [isolated recorder](../../tests/comparison-fixtures/generation.md#record-floor-checkpoints) with the following playthrough arguments. These were standard solo wins on v0.115.0 (`5b7e59a8`), Seedline 0.3.1, SpireAdvisor 1.9.0 and `ironclad-4m-ema.pt`. All three used Underdocks, Hive and Glory. The sample excludes larger mod payloads, reloads and other characters.

```powershell
& "$tool/run.ps1" @paths -RecordEntries -Seed CANDYGEM2330 -Ascension 1
& "$tool/run.ps1" @paths -RecordEntries -Seed DELIVERY2802 -Ascension 10 -Pick '1/event/WINGED_BOOTS.title','18/event/GOLDEN_COMPASS.title'
& "$tool/run.ps1" @paths -RecordEntries -Seed DOCKS2819 -Ascension 10 -Pick 'any/event/THE_LEGENDS_WERE_TRUE.pages.INITIAL.options.NAB_THE_MAP.title','18/event/DRIFTWOOD.title','19/alternative/REROLL'
```

The fixed-width index below let the benchmark compare three layouts with the same metadata cost. It does not specify a replay file format.

1. Match the ordered files to the finished history's entry and victory inventory rows. Use the original bytes without reserializing. Filter before compression for the two omission cases.
2. Write one uncompressed 4-byte count and 32 bytes per checkpoint. Each row holds a 16-byte ID, 2-byte floor, 1-byte kind, 1-byte act and three 4-byte integers for original length, stream start and uncompressed offset.
3. Write one checkpoint at a time to `BrotliStream` at `CompressionLevel.Optimal`. Close only at the chosen boundary, with no intermediate flush. Repack from independent streams for the other two layouts.
4. Read every indexed checkpoint in every layout and compare it byte-for-byte with the source. All matched. This checks storage fidelity, not in-game restoration.
