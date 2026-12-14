# MESI, step by step

An interactive tutorial and simulator for the MESI cache-coherence protocol, running in the browser
(Blazor WebAssembly).

**Live site:** https://jhgbrt.github.io/MESISimulator/

- **Tutorial**: eight short chapters, from "why caches need a protocol" to store buffers, fences and
  MOESI. Every chapter has runnable examples.
- **Simulator**: write a small assembly program for each of up to four CPUs, choose the hardware
  (MESI or MSI, store buffers, invalidate queues, cache size), and step through every bus
  transaction. Step back, reset, or choose which CPU goes next.
- **Playground**: click "read" and "write" on three CPUs and watch the states change.

## The model

- Up to four CPUs, each with a direct-mapped write-back cache, on one snooping bus.
- One bus transaction at a time: BusRd, BusRdX, BusUpgr, and Flush on eviction. The shared signal
  decides Exclusive or Shared. A cache that holds the line supplies the data, otherwise memory does.
- Optional store buffers (in order, like x86, or unordered) and invalidate queues, with store, load
  and full fences.
- Deterministic: a scheduler gives one actor (a CPU program, a store buffer or an invalidate queue)
  one atomic step at a time. The same schedule always gives the same run.
- The MESI invariants are checked after every step.

The transition rules follow the tables in the Wikipedia article
[MESI protocol](https://en.wikipedia.org/wiki/MESI_protocol). The worked example from that article is a
test.

## Build and run

You need the .NET 11 SDK (see `global.json`).

```sh
dotnet test MESISimulator.slnx              # 660+ tests
dotnet run --project src/Mesi.Console       # runs every tutorial scenario and checks its outcome
dotnet run --project src/Mesi.Web           # the site, on http://localhost:5043
```

## Layout

| Path | What |
|---|---|
| `src/Mesi.Core` | The model: caches, bus, processors, scheduler, assembly language, scenarios |
| `src/Mesi.Web` | The Blazor WebAssembly site: tutorial pages, simulator, playground |
| `src/Mesi.Console` | Runs every scenario in the terminal |
| `tests/Mesi.Core.Tests` | NUnit tests |
| `.github/workflows/pages.yml` | Tests, publishes and deploys the site to GitHub Pages |

## Deploying

Every push to `master` runs the tests and publishes the site. In the repository settings, under
**Pages**, set the source to **GitHub Actions**.
