# Qwen4 server arguments

The [launcher](../scripts/llm.cs) serves one request at a time (`--parallel 1`) on `0.0.0.0:8080` with chat templates (`--jinja`) and the browser UI (`--webui`). CUDA targets 2 GiB of free GPU memory (`--fit on --fit-target 2048`); CPU uses `--device none --fit off`.

| Setting | [Q3](qwen4-35b-a3b.json) | [Q4](qwen4-35b-a3b-q4.json) |
|---|---|---|
| `--ctx-size` | 16,384 | 131,072 |
| `--cache-type-k`, `--cache-type-v` | Server defaults | `q8_0` to reduce long-context memory use |

Both recipes use `--reasoning off` and the same sampling settings: `--temp 0.7 --top-p 0.8 --top-k 20 --min-p 0 --presence-penalty 1.5`.

## Design decisions and observations

- **Direct I/O:** Both recipes request [`--load-mode dio`](https://github.com/ggml-org/llama.cpp/pull/26014) to avoid [keeping GPU-offloaded weights in the Windows working set](https://github.com/ggml-org/llama.cpp/issues/32373).
- **Lazy loading:** `--lazy-mode on` keeps the n-gram embeddings memory-mapped so the server reads only what it needs.
- **Windows memory:** On the Surface Laptop Ultra, separate Q3 runs showed a 17.85 GiB working set with `mmap` and 0.82 GiB with `dio`. System commit stayed high; the counters alone don't establish how much came from GPU allocations.
