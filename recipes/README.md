# Qwen4 server arguments

The [launcher](../scripts/llm.cs) serves one request at a time (`--parallel 1`) on `0.0.0.0:8080` with chat templates (`--jinja`) and the browser UI (`--webui`). CUDA targets 2 GiB of free GPU memory (`--fit on --fit-target 2048`); CPU uses `--device none --fit off`.

Both [Q3](qwen4-35b-a3b.json) and [Q4](qwen4-35b-a3b-q4.json) use:

| Setting | Purpose |
|---|---|
| `--ctx-size 65536` | Reserve a 64K context. Override with `LLM_CONTEXT_SIZE` before starting the server. |
| `--cache-type-k q8_0 --cache-type-v q8_0 --flash-attn on` | Reduce KV memory and enable Flash Attention. |
| `--cache-ram 4096` | Limit the host prompt cache to 4 GiB, separate from GPU KV memory. |
| `--reasoning auto` | Let clients choose effort per request. Pi's `thinkingLevelMap` maps off to `none`, offers low, high and xhigh, and hides unsupported levels with `null`. |
| `--spec-type draft-mtp` | Use the model's prediction head for speculative decoding. Set to `none` and restart if unsupported or slower. |

Sampling settings: `--temp 0.7 --top-p 0.8 --top-k 20 --min-p 0 --presence-penalty 1.5`.

The recipe `id` selects the server alias and Pi model. The optional `modelId` selects the weights directory. Keep it unchanged when creating another recipe for the same shards; Q3 and Q4 have different weights and use separate directories.

## Design decisions and observations

- **Direct I/O:** Both recipes request [`--load-mode dio`](https://github.com/ggml-org/llama.cpp/pull/26014) to avoid [keeping GPU-offloaded weights in the Windows working set](https://github.com/ggml-org/llama.cpp/issues/32373).
- **Lazy loading:** `--lazy-mode on` keeps the n-gram embeddings memory-mapped so the server reads only what it needs.
- **Windows memory:** On the Surface Laptop Ultra, separate Q3 runs showed a 17.85 GiB working set with `mmap` and 0.82 GiB with `dio`. System commit stayed high; the counters alone don't establish how much came from GPU allocations.
