# Introduction

This repository holds 'recipes' I can use to run local AI models on my Surface Laptop Ultra with 64 GB RAM.

> [!IMPORTANT]
> A large majority of the code here is written by AI

# Notes

- [Unsloth Qwen4 Guide](https://unsloth.ai/docs/models/qwen4)

# Local LLM

Run a local OpenAI-compatible endpoint with llama.cpp and connect [Pi](https://pi.dev/) to it for coding. Both launchers use the same [C# file-based app](scripts/llm.cs) and recipes. By default, llama.cpp and standalone Pi come from pinned GitHub releases; model weights come directly from Hugging Face. Downloads, tools, weights, and Pi state stay in `%USERPROFILE%\Llm` on Windows and `~/llm` on Linux.

**Prerequisites:** The latest [.NET SDK](https://dotnet.microsoft.com/download) (11 or newer) must already be installed and on `PATH` in each OS you use. Check with `dotnet --list-sdks`. The launchers do not install .NET. See [`dotnetup`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnetup/) to install .NET.

## Surface Laptop Ultra recipe

The default is [Qwen4-35B-A3B UD-Q3_K_XL](https://huggingface.co/unsloth/Qwen4-35B-A3B-GGUF). Both Q3 and Q4 are text-only and use a 65,536-token context, one request slot, Q8 KV caches, Flash Attention, a 4 GiB prompt cache limit and MTP speculative decoding. To disable speculation, change `"draft-mtp"` to `"none"` in the recipe and restart the server.

The two Q3 GGUF shards total **30.9 GB (28.8 GiB) on disk**; reserve at least 35 GiB per OS. The large n-gram embedding stays memory-mapped on disk and is read on demand. Q3 leaves more GPU headroom than Q4. The 2 GiB CUDA fit target is not a guarantee of free dedicated memory on a unified-memory system. Under WSL, the VM's RAM limit also affects fit.

The default backend is native ARM64 CUDA on the Surface, using a driver that supports CUDA 13.5. On Ubuntu 26.04 under WSL 2, check `nvidia-smi` before using CUDA (try `/usr/lib/wsl/lib/nvidia-smi` if it is not on `PATH`). Use the Windows host GPU driver; do not install a Linux NVIDIA display driver in WSL. Run the server and agent on the same side of WSL to keep loopback and storage predictable. Avoid running two model servers at once on this machine.

Generally, the server is run on Windows and the agent is run on either Windows or WSL 2, wherever coding is needed. WSL's 'mirrored' networking mode allows seamless access to the API endpoint.

## Windows (PowerShell)

From the repository, using the Windows copies of PowerShell, `curl.exe`, and `tar.exe`:

```powershell
.\llm.ps1 install-server
.\llm.ps1 download-model qwen4-35b-a3b
.\llm.ps1 install-agent
.\llm.ps1 start-server qwen4-35b-a3b
```

In another terminal, **from the project you want Pi to work on**, run:

```powershell
& 'C:\path\to\local-llm\llm.ps1' start-agent qwen4-35b-a3b
```

## Linux / WSL 2 (Bash)

From the repository, using `curl` and `tar`:

```bash
bash ./llm.sh install-server
bash ./llm.sh download-model qwen4-35b-a3b
bash ./llm.sh install-agent
bash ./llm.sh start-server qwen4-35b-a3b
```

In another terminal, **from the project you want Pi to work on**, run:

```bash
bash /path/to/local-llm/llm.sh start-agent qwen4-35b-a3b
```

The endpoint binds to `0.0.0.0:8080` (all IPv4 interfaces), with no server API key by default. From another LAN machine, use `http://<server-lan-ip>:8080/v1` if the host firewall permits it. Restrict inbound access to trusted clients and do not forward the port to the internet. On the host, open [http://127.0.0.1:8080](http://127.0.0.1:8080) for the built-in chat page. Once `curl http://127.0.0.1:8080/v1/models` lists `qwen4-35b-a3b`, Pi can connect. Its `local` API key is a placeholder for the client, not authentication. Pi can read/edit files and run commands with your permissions; launch it only in a project you trust. Stop the foreground server with Ctrl+C.

### Choose thinking effort

Pi starts with thinking off. Pass `--thinking low`, `--thinking high` or `--thinking xhigh` to `start-agent`, or use `/thinking` in Pi. For example: `.\llm.ps1 start-agent qwen4-35b-a3b-q4 --thinking high`. Other OpenAI-compatible clients can send `reasoning_effort` per request (`none`, `low`, `high` or `xhigh`). Omitting it leaves the choice to the template, which defaults to high.

### Resume a Pi session

Both launchers pass arguments after `start-agent` and its optional recipe to Pi. Use `--resume` to open the session picker or `--continue` to reopen the latest session for the current directory:

```bash
bash /path/to/local-llm/llm.sh start-agent --resume
bash /path/to/local-llm/llm.sh start-agent qwen4-35b-a3b --continue
```

In PowerShell, use `.\llm.ps1 start-agent --resume` or `.\llm.ps1 start-agent --continue`. Use `--` before a positional Pi argument if you are omitting the recipe, for example `start-agent -- "Explain this project"`.

To connect Pi directly to llama-server on another machine, run `start-agent [recipe] --host <hostname-or-ip>` from your project directory. For example: `.\llm.ps1 start-agent qwen4-35b-a3b --host 10.0.0.50 --resume`. Put `--host` before any Pi arguments. The server must be running the same recipe and reachable on TCP port `8080`. Omit `--host` to use `127.0.0.1`.

## Backends and recipes

See [server arguments and recipe choices](recipes/README.md) for the Q3 and Q4 settings.

- **Temporarily override a recipe's context:** set `LLM_CONTEXT_SIZE` before running `start-server`. `start-agent` reads the actual context from the running server. Larger contexts reserve more memory; unset `LLM_CONTEXT_SIZE` and restart to return to the recipe default.
- **Per-recipe environment:** Add variable names and string values to `serverEnv` for llama-server or `agentEnv` for Pi. The values override inherited settings and are passed without path or variable expansion. The launcher still prepends bundled library directories to the server's `PATH` (Windows) or `LD_LIBRARY_PATH` (Linux).
- **Server logging:** In `serverEnv`, set `"LLAMA_ARG_LOG_VERBOSITY": "3"` for info instead of the default trace level (`"4"`). Omit `LLAMA_ARG_LOG_FILE` for a new timestamped path under the data directory's `logs` folder. If you set it, llama.cpp receives the value as written: relative paths are relative to the launch directory, the parent directory must exist, and an existing log at that path is overwritten. Logs can contain local paths and request details.
- **Try the four-bit Qwen4 recipe:** use `download-model qwen4-35b-a3b-q4`, then `start-server qwen4-35b-a3b-q4`. It uses the same llama.cpp installation as the three-bit recipe but downloads **36.2 GB (33.8 GiB)** into a separate directory and needs more GPU memory. Stop the other model server before starting it on the same port.
- **Change backend without re-downloading the model:** `install-server cpu`, then `start-server qwen4-35b-a3b cpu`. CPU inference is slower and may need more WSL RAM. Windows and Linux ARM64/x64 are supported by the launchers; CUDA requires a compatible NVIDIA driver on either architecture.
- **Update llama.cpp:** run `.\llm.ps1 install-server --update` on Windows or `bash ./llm.sh install-server --update` on Linux. Use `install-server cpu --update` for CPU. The launcher checks recent upstream builds for matching archives, verifies their SHA-256 digests, and selects the new build for the next server start. Older builds, model files, and Pi are left untouched.
- **Add a model without reinstalling llama.cpp or Pi:** add a JSON file in [`recipes/`](recipes/) using the Qwen recipe as a template. Set the recipe filename and `id` to the same value. Pin the Hugging Face revision, list the GGUF shards in load order, and include each size and SHA-256. The launcher passes the first shard to llama.cpp, and Pi uses the same recipe ID and context settings.
- **Reuse weights:** Copy a recipe and change its filename and `id`, but keep `modelId`, repository, variant, revision and file manifest unchanged. Both recipes use the same downloaded shards. Without `modelId`, the storage directory defaults to the recipe ID as before.
- **Resume or remove:** rerun `download-model` to resume interrupted GGUF transfers. New downloads are verified before being put into use. To uninstall, delete the `Llm`/`llm` data directory after stopping both processes; this also removes Pi's saved sessions. Windows and WSL have separate data directories.
