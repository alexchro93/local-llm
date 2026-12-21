#:property TargetFramework=net11.0
#:property PublishAot=false
#:property NuGetAudit=false

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

const string defaultRecipe = "qwen4-35b-a3b";
const string bindHost = "0.0.0.0";
const string clientHost = "127.0.0.1";
const string port = "8080";
const string usage = "Commands: generate-codex-catalog, install-server [cuda|cpu] [--update], download-model [recipe], start-server [recipe] [cuda|cpu], install-agent, start-agent [recipe] [--host <hostname-or-ip>] [--] [Pi arguments...].";
const string llamaRepo = "ggml-org/llama.cpp";
var windows = OperatingSystem.IsWindows();
var scripts = SourceDirectory();
var home = Environment.GetEnvironmentVariable(windows ? "USERPROFILE" : "HOME");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var curl = windows ? "curl.exe" : "curl";
var tar = windows ? "tar.exe" : "tar";
var serverName = windows ? "llama-server.exe" : "llama-server";
var piName = windows ? "pi.exe" : "pi";

try
{
  if ((!windows && !OperatingSystem.IsLinux()) || RuntimeInformation.ProcessArchitecture is not (Architecture.Arm64 or Architecture.X64))
    throw new InvalidOperationException("Use the native ARM64 or x64 .NET SDK on Windows or Linux.");

  if (string.IsNullOrWhiteSpace(home))
    throw new InvalidOperationException("The current user must have a home directory.");

  var root = Path.Combine(home, windows ? "Llm" : "llm");
  var platform = $"{(windows ? "win32" : "linux")}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
  var release = ReadJson<JsonElement>(Path.Combine(scripts, "llama-release.json"));
  var llamaTag = release.GetProperty("tag").GetString() ?? throw new JsonException("Missing llama.cpp release tag.");
  var pi = ReadJson<PiRelease>(Path.Combine(scripts, "pi-release.json"));
  var piDir = Path.Combine(root, "tools", $"pi-{pi.Tag}-{platform}");

  switch (args)
  {
    case ["generate-codex-catalog"]:
      GenerateCodexCatalog();
      break;
    case ["install-server", .. var installArgs]:
      var update = installArgs.Any(arg => arg is "--update" or "-update");
      var installBackend = installArgs switch
      {
        [] or ["--update" or "-update"] => "cuda",
        [var backend] => backend,
        [var backend, "--update" or "-update"] => backend,
        ["--update" or "-update", var backend] => backend,
        _ => throw new InvalidOperationException("Usage: install-server [cuda|cpu] [--update]"),
      };
      await InstallServer(installBackend, update);
      break;
    case ["download-model"]:
    case ["download-model", _]:
      var recipe = GetRecipe(args.ElementAtOrDefault(1));
      foreach (var file in recipe.Files)
      {
        var url = $"https://huggingface.co/{recipe.Repo}/resolve/{recipe.Revision}/{recipe.Variant}/{file.Name}";
        await Download(url, ModelPath(recipe, file), file.Sha256, file.Bytes);
      }

      Console.WriteLine($"Model ready in {Path.GetDirectoryName(ModelPath(recipe, recipe.Files[0]))}");
      break;
    case ["start-server", ..] when args.Length <= 3:
      await StartServer(GetRecipe(args.ElementAtOrDefault(1)), args.ElementAtOrDefault(2) ?? "cuda");
      break;
    case ["install-agent"]:
      await InstallTool(piDir, "earendil-works/pi", pi.Tag, pi.Archives[platform], piName);
      break;
    case ["start-agent", .. var piArgs]:
      var recipeId = piArgs.FirstOrDefault() is { } first && !first.StartsWith('-') ? first : null;
      if (recipeId is not null)
        piArgs = piArgs[1..];

      var agentHost = clientHost;
      if (piArgs is ["--host", var remoteHost, .. var remaining])
      {
        if (Uri.CheckHostName(remoteHost) == UriHostNameType.Unknown)
          throw new InvalidOperationException("start-agent --host requires a hostname or IP address, without a URL scheme or port.");
        agentHost = remoteHost;
        piArgs = remaining;
      }
      else if (piArgs is ["--host"])
        throw new InvalidOperationException("start-agent --host requires a hostname or IP address.");

      if (piArgs is ["--", .. var forwarded])
        piArgs = forwarded;

      await StartAgent(GetRecipe(recipeId), agentHost, piArgs);
      break;
    case []:
    case ["--help"]:
      Console.WriteLine(usage);
      break;
    default:
      throw new InvalidOperationException(usage);
  }

  string ServerDir(string backend, string tag) => Path.Combine(root, "tools", $"llama-{tag}-{platform}-{backend}");
  string ServerSelection(string backend) => Path.Combine(root, "tools", $"llama-{platform}-{backend}-selected.json");
  string ModelPath(Recipe recipe, ModelFile file) => Path.Combine(root, "models", recipe.ModelId ?? recipe.Id, recipe.Variant, recipe.Revision, file.Name);

  string SelectedServerTag(string backend)
  {
    var selection = ServerSelection(backend);
    if (File.Exists(selection))
    {
      var tag = ReadJson<string>(selection);
      if (BuildNumber(tag) is not null) return tag;
      throw new InvalidOperationException($"Invalid llama.cpp build tag in {selection}: {tag}");
    }

    return llamaTag;
  }

  async Task InstallServer(string backend, bool update)
  {
    ValidateBackend(backend);
    var tag = SelectedServerTag(backend);
    if (update)
    {
      var pinnedArchives = PinnedServerArchives(backend);
      var minimum = Math.Max(BuildNumber(tag) ?? 0, BuildNumber(llamaTag) ?? 0);
      var newer = await FindServerUpdate(llamaTag, pinnedArchives.Keys, minimum);
      if (newer is { } build)
      {
        await InstallTool(ServerDir(backend, build.Tag), llamaRepo, build.Tag, build.Archives, serverName, "server.json");
        var selection = ServerSelection(backend);
        var stage = $"{selection}-{Guid.NewGuid():N}.tmp";
        try
        {
          WriteJson(stage, build.Tag);
          File.Move(stage, selection, overwrite: true);
        }
        finally
        {
          File.Delete(stage);
        }

        Console.WriteLine($"Selected llama.cpp {build.Tag} for {backend}.");
        return;
      }

      Console.WriteLine("No newer compatible llama.cpp build found in the 30 most recent GitHub releases.");
    }

    if (tag == llamaTag)
      await InstallTool(ServerDir(backend, tag), llamaRepo, tag, PinnedServerArchives(backend), serverName, "server.json");
    else
    {
      var dir = ServerDir(backend, tag);
      GetTool(dir, $"install-server {backend} --update", "server.json");
      Console.WriteLine($"Already installed in {dir}");
    }
  }

  Dictionary<string, string> PinnedServerArchives(string backend) =>
      release.GetProperty(platform).GetProperty(backend).Deserialize<Dictionary<string, string>>(json)
      ?? throw new JsonException("Missing llama.cpp release archives.");

  async Task StartServer(Recipe recipe, string backend)
  {
    ValidateBackend(backend);

    var contextWindow = recipe.ContextWindow;
    if (Environment.GetEnvironmentVariable("LLM_CONTEXT_SIZE") is { } contextOverride &&
        (!int.TryParse(contextOverride, NumberStyles.None, CultureInfo.InvariantCulture, out contextWindow) ||
         contextWindow <= recipe.MaxTokens))
      throw new InvalidOperationException($"LLM_CONTEXT_SIZE must be a whole number greater than {recipe.MaxTokens}.");

    var dir = ServerDir(backend, SelectedServerTag(backend));
    var tool = GetTool(dir, $"install-server {backend}", "server.json");
    foreach (var file in recipe.Files)
      if (!HasSize(ModelPath(recipe, file), file.Bytes))
        throw new InvalidOperationException($"Missing or incomplete model shard: {file.Name}. Run download-model {recipe.Id}.");

    var server = Path.Combine(dir, tool.Binary);
    var libraryPath = windows ? "PATH" : "LD_LIBRARY_PATH";
    var env = RecipeEnvironment(recipe, "serverEnv", recipe.ServerEnv);
    var libraryDirs = tool.Libraries.Select(path => Path.Combine(dir, path))
        .Append(env.GetValueOrDefault(libraryPath) ?? Environment.GetEnvironmentVariable(libraryPath));
    env[libraryPath] = string.Join(Path.PathSeparator, libraryDirs.Where(path => !string.IsNullOrEmpty(path)));
    env.TryAdd("LLAMA_ARG_LOG_VERBOSITY", "4");

    if (backend == "cuda")
    {
      var probeEnv = new Dictionary<string, string>(env, env.Comparer);
      probeEnv.Remove("LLAMA_ARG_LOG_FILE");
      var devices = await Run(server, ["--list-devices"], probeEnv, capture: true);
      if (!Regex.IsMatch(devices, @"\bCUDA\d+:"))
        throw new InvalidOperationException("llama.cpp found no CUDA device. Check the NVIDIA host driver and WSL GPU support, or use the cpu backend.");
    }

    if (!env.TryGetValue("LLAMA_ARG_LOG_FILE", out var logFile))
    {
      var logDir = Path.Combine(root, "logs");
      Directory.CreateDirectory(logDir);
      logFile = Path.Combine(logDir, $"llama-server-{recipe.Id}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
      env.Add("LLAMA_ARG_LOG_FILE", logFile);
    }

    string[] offload = backend == "cuda" ? ["--fit", "on", "--fit-target", "2048"] : ["--device", "none", "--fit", "off"];
    Console.WriteLine($"Starting {recipe.Id} on {bindHost}:{port} ({backend}, {contextWindow} token context)");
    Console.WriteLine($"llama-server log: {logFile}");
    await Run(server, [
        "--host", bindHost, "--port", port, "--alias", recipe.Id,
            "--model", ModelPath(recipe, recipe.Files[0]),
            "--ctx-size", contextWindow.ToString(CultureInfo.InvariantCulture), "--parallel", "1",
            "--jinja", "--webui", .. offload, .. recipe.ServerArgs,
        ], env);
  }

  async Task StartAgent(Recipe recipe, string agentHost, string[] piArgs)
  {
    var endpoint = new UriBuilder("http", agentHost, int.Parse(port, CultureInfo.InvariantCulture)).Uri;
    var propertiesUrl = new Uri(endpoint, "props");
    var env = RecipeEnvironment(recipe, "agentEnv", recipe.AgentEnv);
    var tool = GetTool(piDir, "install-agent");
    using var handler = new HttpClientHandler { UseProxy = false };
    using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
    ServerProperties? properties;
    try
    {
      properties = await client.GetFromJsonAsync<ServerProperties>(propertiesUrl, json);
    }
    catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
    {
      throw new InvalidOperationException($"Cannot query llama-server properties at {propertiesUrl}. Check that the server is ready. {error.Message}", error);
    }

    if (properties?.ModelAlias != recipe.Id)
      throw new InvalidOperationException($"The endpoint is not serving {recipe.Id}. Start the server with that recipe.");

    if (properties.DefaultGenerationSettings?.ContextSize is not int contextWindow || contextWindow <= recipe.MaxTokens)
      throw new InvalidOperationException($"llama-server did not report a usable context size (must exceed {recipe.MaxTokens} tokens).");

    var state = env.GetValueOrDefault("PI_CODING_AGENT_DIR") ?? Path.Combine(root, "pi");
    var temp = Path.Combine(root, "tmp");
    Directory.CreateDirectory(state);
    Directory.CreateDirectory(temp);
    var model = new PiModel(recipe.Id, recipe.Name, ["text"], contextWindow, recipe.MaxTokens, recipe.ThinkingLevelMap);
    if (model.Reasoning && !piArgs.Contains("--thinking"))
      piArgs = ["--thinking", "off", .. piArgs];

    WriteJson(Path.Combine(state, "models.json"), new
    {
      Providers = new Dictionary<string, object>
      {
        ["local-llama"] = new
        {
          BaseUrl = new Uri(endpoint, "v1").AbsoluteUri,
          Api = "openai-completions",
          ApiKey = "local",
          Models = new[] { model },
        },
      },
    });

    env.TryAdd("PI_CODING_AGENT_DIR", state);
    env.TryAdd("PI_CODING_AGENT_SESSION_DIR", Path.Combine(state, "sessions"));
    env.TryAdd("TMP", temp);
    env.TryAdd("TEMP", temp);
    env.TryAdd("TMPDIR", temp);
    await Run(Path.Combine(piDir, tool.Binary), ["--provider", "local-llama", "--model", recipe.Id, .. piArgs], env);
  }

  return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or JsonException)
{
  Console.Error.WriteLine(error.Message);
  return 1;
}

static string SourceDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

Dictionary<string, string> RecipeEnvironment(Recipe recipe, string section, Dictionary<string, string>? entries)
{
  var env = new Dictionary<string, string>(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
  foreach (var (key, value) in entries ?? [])
  {
    if (key.Length == 0 || key.Contains('=') || key.Contains('\0') || value is null || value.Contains('\0'))
      throw new InvalidOperationException($"Recipe {recipe.Id}: {section} must contain valid environment variable names and string values.");
    if (!env.TryAdd(key, value))
      throw new InvalidOperationException($"Recipe {recipe.Id}: duplicate variable '{key}' in {section}.");
  }

  return env;
}

static void ValidateBackend(string backend)
{
  if (backend is not ("cuda" or "cpu"))
    throw new InvalidOperationException($"Unknown backend '{backend}'; use cuda or cpu.");
}

static int? BuildNumber(string tag) =>
    tag.StartsWith('b') && int.TryParse(tag.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var build) ? build : null;

async Task<ServerBuild?> FindServerUpdate(string pinnedTag, IReadOnlyCollection<string> pinnedFiles, int minimum)
{
  using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
  client.DefaultRequestHeaders.UserAgent.ParseAdd("local-llm");
  GitHubRelease[] releases;
  try
  {
    // The upstream binary builds are prereleases, not the GitHub "latest" release.
    releases = await client.GetFromJsonAsync<GitHubRelease[]>($"https://api.github.com/repos/{llamaRepo}/releases?per_page=30", json)
        ?? throw new JsonException("Missing llama.cpp GitHub releases.");
  }
  catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
  {
    throw new InvalidOperationException($"Cannot check for llama.cpp updates: {error.Message}", error);
  }

  ServerBuild? best = null;
  foreach (var candidate in releases)
  {
    if (BuildNumber(candidate.Tag) is not int number || number <= minimum) continue;

    var archives = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var pinnedFile in pinnedFiles)
    {
      var name = pinnedFile.Replace(pinnedTag, candidate.Tag, StringComparison.Ordinal);
      var asset = candidate.Assets.FirstOrDefault(asset => asset.Name == name);
      if (asset?.Digest is not { } digest || !Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z")) break;
      archives.Add(name, digest[7..]);
    }

    if (archives.Count == pinnedFiles.Count)
    {
      best = new(candidate.Tag, archives);
      minimum = number;
    }
  }

  return best;
}

T ReadJson<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), json)
    ?? throw new JsonException($"Missing JSON value in {path}.");

void WriteJson<T>(string path, T data) => File.WriteAllText(path, JsonSerializer.Serialize(data, json) + "\n");

void GenerateCodexCatalog()
{
  var recipes = Directory.EnumerateFiles(Path.Combine(scripts, "..", "recipes"), "*.json")
      .Select(path => GetRecipe(Path.GetFileNameWithoutExtension(path)))
      .OrderBy(recipe => recipe.Id, StringComparer.Ordinal);
  var models = recipes.Select((recipe, priority) =>
  {
    var efforts = (recipe.ThinkingLevelMap?.Values ?? Enumerable.Empty<string?>())
        .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
    return new
    {
      slug = recipe.Id,
      display_name = recipe.Name,
      description = $"Local {recipe.Variant} via llama-server",
      context_window = recipe.ContextWindow,
      max_context_window = recipe.ContextWindow,
      default_reasoning_level = efforts.Contains("low") ? "low" : efforts.FirstOrDefault(),
      supported_reasoning_levels = efforts.Select(effort => new
      {
        effort,
        description = effort switch
        {
          "none" => "Disable thinking",
          "low" => "Light reasoning for routine tasks",
          "high" => "Deeper reasoning for complex tasks",
          "xhigh" => "Extra reasoning for difficult tasks",
          _ => throw new InvalidOperationException($"Unsupported Codex effort '{effort}' in {recipe.Id}."),
        },
      }).ToArray(),
      input_modalities = new[] { "text" },
      shell_type = "shell_command",
      visibility = "list",
      supported_in_api = true,
      priority,
      base_instructions = "You are a coding agent. Follow the user's instructions and repository guidance. Inspect relevant files before editing, preserve unrelated changes, and verify your work.",
      supports_reasoning_summaries = false,
      supports_reasoning_summary_parameter = false,
      support_verbosity = false,
      supports_parallel_tool_calls = true,
      truncation_policy = new { mode = "tokens", limit = 10000 },
      experimental_supported_tools = Array.Empty<string>(),
    };
  }).ToArray();

  var directory = Directory.CreateDirectory(Path.Combine(scripts, "..", "codex"));
  var path = Path.Combine(directory.FullName, "models.json");
  WriteJson(path, new { models });
  Console.WriteLine($"Generated {path}");
}

Recipe GetRecipe(string? id)
{
  id ??= defaultRecipe;
  if (!Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]*\z"))
    throw new InvalidOperationException($"Invalid recipe name: {id}.");

  var path = Path.Combine(scripts, "..", "recipes", $"{id}.json");
  if (!File.Exists(path))
    throw new InvalidOperationException($"Unknown recipe: {id}. See recipes/ for available names.");

  var recipe = ReadJson<Recipe>(path);
  if (recipe.ModelId is { } modelId && !Regex.IsMatch(modelId, @"\A[a-z0-9][a-z0-9-]*\z"))
    throw new InvalidOperationException($"Invalid model ID: {modelId}.");
  return recipe;
}

static bool HasSize(string path, long? bytes) => File.Exists(path) && (bytes is null || new FileInfo(path).Length == bytes);

async Task Download(string url, string path, string sha256, long? bytes = null)
{
  if (HasSize(path, bytes)) return;
  Directory.CreateDirectory(Path.GetDirectoryName(path)!);
  var partial = path + ".part";
  if (bytes is null || !File.Exists(partial) || new FileInfo(partial).Length < bytes)
  {
    string[] resume = bytes is not null && File.Exists(partial) ? ["--continue-at", "-"] : [];
    Console.WriteLine($"Downloading {Path.GetFileName(path)}");
    await Run(curl, ["--disable", "--fail", "--location", "--retry", "3", "--progress-bar", .. resume, "--output", partial, url]);
  }

  string actual;
  await using (var stream = File.OpenRead(partial))
    actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));

  if (!HasSize(partial, bytes) || !string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
  {
    File.Delete(partial);
    throw new InvalidOperationException($"Verification failed for {Path.GetFileName(path)}; rerun to download a fresh copy.");
  }

  File.Move(partial, path, overwrite: true);
}

async Task InstallTool(string dir, string repo, string tag, Dictionary<string, string> archives, string executable, string manifest = "tool.json")
{
  if (File.Exists(Path.Combine(dir, manifest)))
  {
    Console.WriteLine($"Already installed in {dir}");
    return;
  }

  var stage = $"{dir}-{Guid.NewGuid():N}";
  Directory.CreateDirectory(stage);
  try
  {
    foreach (var (file, hash) in archives)
    {
      var archive = Path.Combine(stage, file);
      await Download($"https://github.com/{repo}/releases/download/{tag}/{file}", archive, hash);
      await Run(tar, ["-xf", archive, "-C", stage]);
      File.Delete(archive);
    }

    var files = Directory.GetFiles(stage, "*", SearchOption.AllDirectories);
    var binaries = files.Where(path => Path.GetFileName(path) == executable).ToArray();
    if (binaries.Length != 1)
      throw new InvalidOperationException($"Expected one {executable} in the release archive.");

    var libraries = files
        .Where(path => windows ? path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) : Regex.IsMatch(Path.GetFileName(path), @"\.so(?:\.|$)"))
        .Select(path => Path.GetRelativePath(stage, Path.GetDirectoryName(path)!)).Distinct().ToArray();
    WriteJson(Path.Combine(stage, manifest), new Tool(Path.GetRelativePath(stage, binaries[0]), libraries));
    Directory.Move(stage, dir);
  }
  finally
  {
    if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
  }

  Console.WriteLine($"Installed in {dir}");
}

Tool GetTool(string dir, string install, string manifest = "tool.json")
{
  var path = Path.Combine(dir, manifest);
  if (!File.Exists(path)) throw new InvalidOperationException($"Run {install} first.");
  return ReadJson<Tool>(path);
}

static async Task<string> Run(string file, string[] arguments, Dictionary<string, string>? env = null, bool capture = false)
{
  var start = new ProcessStartInfo(file) { RedirectStandardOutput = capture, RedirectStandardError = capture };
  foreach (var argument in arguments) start.ArgumentList.Add(argument);
  if (env is not null)
    foreach (var (key, value) in env) start.Environment[key] = value;

  using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");
  var outputTask = capture ? process.StandardOutput.ReadToEndAsync() : Task.FromResult("");
  var errorsTask = capture ? process.StandardError.ReadToEndAsync() : Task.FromResult("");
  await process.WaitForExitAsync();
  var text = await outputTask + await errorsTask;
  if (process.ExitCode != 0)
  {
    if (capture) Console.Error.Write(text);
    throw new InvalidOperationException($"{Path.GetFileName(file)} exited with status {process.ExitCode}.");
  }

  return text;
}

record PiRelease(string Tag, Dictionary<string, Dictionary<string, string>> Archives);
record GitHubRelease([property: System.Text.Json.Serialization.JsonPropertyName("tag_name")] string Tag, GitHubAsset[] Assets);
record GitHubAsset(string Name, string? Digest);
record ServerBuild(string Tag, Dictionary<string, string> Archives);
record Tool(string Binary, string[] Libraries);
record Recipe(string Id, string Name, string Repo, string Revision, string Variant, ModelFile[] Files, int ContextWindow, int MaxTokens, string[] ServerArgs,
    Dictionary<string, string>? ServerEnv = null, Dictionary<string, string>? AgentEnv = null,
    string? ModelId = null, Dictionary<string, string?>? ThinkingLevelMap = null);
record ModelFile(string Name, long Bytes, string Sha256);
record PiModel(string Id, string Name, string[] Input, int ContextWindow, int MaxTokens,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Dictionary<string, string?>? ThinkingLevelMap)
{
  public bool Reasoning => ThinkingLevelMap is not null;
}
record ServerProperties(
    [property: System.Text.Json.Serialization.JsonPropertyName("model_alias")] string? ModelAlias,
    [property: System.Text.Json.Serialization.JsonPropertyName("default_generation_settings")] GenerationSettings? DefaultGenerationSettings);
record GenerationSettings([property: System.Text.Json.Serialization.JsonPropertyName("n_ctx")] int? ContextSize);
