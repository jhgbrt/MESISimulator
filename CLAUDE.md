# MESI Simulator

## Goal

An interactive tutorial and simulator for the MESI cache-coherence protocol, published as a
Blazor WebAssembly site on GitHub Pages (https://jhgbrt.github.io/MESISimulator/). A reader steps
through multi-core programs and watches each cache line change state, each bus transaction happen,
and where the data comes from.

## Commands

```sh
dotnet build MESISimulator.slnx
dotnet test  MESISimulator.slnx
dotnet run --project src/Mesi.Console             # every scenario: trace + expectations; exit code 0 = all hold
dotnet run --project src/Mesi.Console -- wikipedia  # one scenario by id
dotnet run --project src/Mesi.Web                 # the site on http://localhost:5043
dotnet publish src/Mesi.Web -c Release -o publish # what the Pages workflow deploys
```

The SDK is pinned in `global.json` (11.0.100, roll forward to the latest feature band).

## Layout

| Path | What |
|---|---|
| `src/Mesi.Core/Simulator.cs` | Options, programs, deterministic stepping, invariant checks |
| `src/Mesi.Core/Scheduling.cs` | `Actor` (program, store-buffer drain, invalidate-queue apply), round-robin and seeded random schedulers |
| `src/Mesi.Core/Processor.cs`, `StoreBuffer.cs` | Registers, `Load`/`Store`/`StoreValue`/`Fence`, store buffer modes and forwarding |
| `src/Mesi.Core/Cache/` | `Cache` (MESI/MSI transitions, snooping, eviction, invalidate queue), `CacheLine`, `CacheGeometry` |
| `src/Mesi.Core/Bus.cs`, `Memory.cs` | Atomic bus transactions with shared signal and data supplier; plain memory |
| `src/Mesi.Core/Trace.cs` | `TraceEvent` records: what the UI shows |
| `src/Mesi.Core/Programs/` | The assembly language (`Assembler`) and its interpreter (`ProgramExecution`, exposes the program counter) |
| `src/Mesi.Core/Scenarios/` | `Scenario`, `Expectation`, `ScenarioSession` (step, back, reset, ad-hoc actions), `Catalog` |
| `src/Mesi.Web/Pages/Learn/` | The eight tutorial chapters; `Chapters.cs` lists them in order |
| `src/Mesi.Web/Pages/` | Home, `SimulatorPage` (/simulator), `Playground` |
| `src/Mesi.Web/Components/` | `SimulatorView` (the interactive panel), `ScenarioDemo` (embeds a catalogue scenario), `StateDiagram`, `TransitionTables`, `TraceLine` |
| `src/Mesi.Console/Program.cs` | Runs the catalogue |
| `tests/Mesi.Core.Tests/` | NUnit 5 tests (`Assert.That` only; there is no classic `Assert.AreEqual`) |
| `.github/workflows/pages.yml` | Test, check scenarios, publish, rewrite base href, deploy |

Namespaces: `MESI_Simulator` (+ `.Programs`, `.Scenarios`) for the model, `Mesi.Web` for the site.

## Protocol reference (source of truth for the model)

From [Wikipedia: MESI protocol](https://en.wikipedia.org/wiki/MESI_protocol) (tables 1.1 and 1.2).
For a disputed point, the original source is Papamarcos & Patel, ISCA 1984 (the "Illinois protocol").

States: **M** only copy, dirty (memory stale). **E** only copy, clean. **S** clean, others may
hold it. **I** not valid. M or E in one cache means I in every other cache.

Processor requests:

| State | PrRd | PrWr |
|---|---|---|
| I | BusRd → **E** if no other cache has it, else **S** | BusRdX → **M** |
| E | hit, stays E | hit → **M**, no bus traffic |
| S | hit, stays S | BusUpgr → **M** (others → I) |
| M | hit, stays M | hit, stays M |

Snooped bus requests:

| State | BusRd | BusRdX | BusUpgr |
|---|---|---|---|
| I | ignore | ignore | ignore |
| E | → S, supply data | → I, supply data | cannot happen |
| S | stays S (may supply) | → I (may supply) | → I |
| M | → S, supply data, memory updated | → I, supply data, memory updated | cannot happen |

Also: evicting an M line writes it back; E and S lines are dropped silently. Memory has no state.
MSI mode (`Protocol.Msi`) is the same without E: a read miss always gives S.

## How the model works

- **Programs** are `Func<Processor, Task>`, one per CPU, or assembly text run by `ProgramExecution`.
  They may only await their own processor's operations; anything else is rejected.
- **Stepping**: every memory operation waits for a turn. `Step()` / `Step(actor)` gives one actor one
  atomic turn: a program runs one memory operation plus the register instructions up to its next
  one; a store buffer writes its oldest entry; an invalidate queue applies its oldest entry.
  Continuations run inline (the simulator clears the `SynchronizationContext`), which is what makes
  this work in Blazor too. Same scheduler and seed, same trace. No threads, no delays.
- **Bus**: one transaction at a time; the shared signal decides E vs S; a holding cache supplies data
  (lowest id wins), otherwise memory. A Modified supplier also updates memory.
- **Design choices**: Shared caches supply data; direct-mapped caches; 32-bit little-endian loads
  and stores, split across lines when unaligned; addresses are checked before they reach a buffer.
- **Store buffers**: `Fifo` keeps store order (TSO); `Unordered` lets a store to an owned line bypass
  the buffer (inspired by McKenney's "Memory Barriers: a Hardware View for Software Hackers"; the
  paper could not be fetched to check details, so the site cites Wikipedia for these claims).
  Loads forward from the buffer byte by byte.
- **Invalidate queues**: a snooped invalidation of a Shared line is acknowledged at once and applied
  later; meanwhile the line can be read (stale) but is invisible to the bus. A load fence applies them.
- **Invariants** (checked after every step unless `CheckInvariants = false`): a line in M or E is in no
  other cache; E and S copies equal memory. Lines with a queued invalidation are skipped.
- **Scenarios** (`Catalog`) are the single source for the console demo, the tests and the tutorial's
  embedded examples. Each has expectations; `ScheduleIndependent` ones are tested on 50 random
  schedules. A claim in the tutorial that a scenario demonstrates must be one of its expectations.

## Tests

`ProtocolTableTests` (one per table cell), `WikipediaTraceTests` (table 1.3),
`RandomizedCoherenceTests` (random programs vs a reference memory), `MemoryOrderingTests`
(forwarding, fences, litmus tests, false sharing under every buffer mode), `EvictionAndGeometryTests`,
`SimulatorTests` (scheduling API and errors), `AssemblerTests`/`ProgramExecutionTests`,
`ScenarioTests` (every catalogue scenario) and `ScenarioSessionTests` (step back, errors, playground).

## Working rules

- Protocol changes start with a failing test that names the transition from the tables above.
- A new tutorial example is a new `Catalog` scenario with expectations, embedded with `<ScenarioDemo Id="..."/>`.
- Keep the model deterministic: no wall-clock delays, no threads, no `Task.Run`.
- New behaviour needs a trace event if the UI should show it; `TraceLine.razor` renders each kind.
- Site links are relative (`href="learn/states"`, never `/learn/states`): the site lives under
  `/MESISimulator/`. The workflow rewrites `<base href>` and copies `index.html` to `404.html`.
- Tutorial text: plain and short, own words, cite the source section. Don't state hardware facts
  that no source in this file supports.
- Verify site changes in a browser: publish, serve `publish/wwwroot` under a `/MESISimulator/`
  sub-path (the browser here blocks `127.0.0.1`; use `localhost`), and click through.
- Do not commit or push unless asked. The default branch is `master`.
