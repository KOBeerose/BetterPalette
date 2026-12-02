# core/: the Rust core

A static library, `bp_core`, shared by the Mac and Windows apps. It does ranking, the item and bang indexes, the calculator, unit and currency conversion, URL detection and the web-search fallback, behind a C ABI. It never reads the disk or the system: the native shells (providers) push items in. No third-party crates, on purpose.

| File | What |
|---|---|
| `include/bp_core.h` | The C ABI the shells call (`lc_add_item`, `lc_add_bang`, `lc_finish_loading`, `lc_query`, `lc_record_launch`, `lc_set_rates`, ...). Keep it in step with `src/lib.rs` |
| `src/lib.rs` | The index, queries, ranking, bangs, frecency, aliases and the ABI functions |
| `src/matcher.rs` | The fuzzy scorer and its tiers (exact, prefix, initials, word start, fuzzy) |
| `src/calc.rs` | The calculator and discount and percentage maths |
| `src/convert/` | Units (`units.rs`) and currency (`currency.rs`) |
| `src/radix.rs`, `src/timestamp.rs` | Number bases and timestamps |
| `examples/stress.rs` | A load test: queries a bang file keystroke by keystroke |

Build and test:

```bash
cd core && cargo test --release     # the unit tests
```

The apps build it themselves: `scripts/build-macos.sh` builds the static library, and `windows/build.ps1` builds `bp_core.dll` by choosing the `cdylib` crate type on the command line (see `windows/README.md` for why `Cargo.toml` keeps `staticlib` and `rlib`).

Depth: [.agent/architecture.md](../.agent/architecture.md#from-keystroke-to-results), [.agent/conventions.md](../.agent/conventions.md#supply-chain).
