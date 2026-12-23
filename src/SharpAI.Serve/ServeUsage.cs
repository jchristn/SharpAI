namespace SharpAI.Serve
{
    internal static class ServeUsage
    {
        internal const string Text = """
SharpAI - Serve one GGUF model through familiar inference APIs

USAGE
  sharpai serve <model> [options]
  sharpai serve --settings <file.json> [options]
  sharpai serve --help
  sharpai /?
  sharpai usage
  sharpai --version

MODEL
  <model>                        A local .gguf file, a Hugging Face repository ID
                                 (unsloth/Qwen3-8B-GGUF), or a Hugging Face URL
                                 (.../tree/<revision> or .../resolve/<rev>/<file>.gguf).
                                 Repositories download once, verified, then are reused.
  --quant <name[,name...]>       Quantization to download, in order of preference,
                                 e.g. Q4_K_M or UD-Q4_K_XL. Default: automatic
  --models-dir <path>            Download cache. Default: $SHARPAI_HOME/models,
                                 or ~/.sharpai/models
  --hf-token <token>             Hugging Face token for gated/private repositories.
                                 Default: HF_TOKEN, HUGGING_FACE_HUB_TOKEN, or the
                                 'huggingface-cli login' token file
  --settings <file.json>         Read options from JSON ("port": 8080, "model": ...);
                                 command-line options override the file

SERVER
  --host <address>               IP address or localhost. Default: 127.0.0.1
  --port <number>                Listen port, 1-65535. Default: 8000
  --served-model-name <name>     API name. Default: filename without extension
  --api <ollama|openai|both>     Enabled API families. Default: both

INFERENCE
  --backend <auto|cpu|cuda|metal> Default: auto; explicit choices must load
  --context-size <tokens>       Default: model trained context, or 4096 if absent
  --max-tokens <tokens>         Default output budget: 2048 (includes reasoning)
  --threads <number>            Generation threads. Default: automatic
  --batch-threads <number>      Prompt threads. Default: automatic
  --gpu-layers <number|all>     Offload layers. Default: automatic
  --main-gpu <index>            CUDA device index. Default: 0
  --parallel <number>           Concurrent generation slots, 1-1024. Default: 1
  --temperature <number>        Default sampling temperature, 0-2. Default: 0.6
  --seed <number>               Default signed 32-bit sampling seed

FILES AND LOGGING
  --chat-template <path>        Override chat template; validated before serving
  --mmproj <path>               Multimodal projector for image/audio input.
                               Default: a sibling mmproj*.gguf, when present
  --native-library <path>       Backend library override; requires --backend
                               CUDA requires external matching native binaries
  --log-file <path>             Optional log file; no file logging by default
  --log-level <level>           debug, info, warning, error. Default: debug
  --log-format <text|json>      Text or compact JSON per line. Default: text
  --log-detail <depth>          off, minimal, standard, detailed. Default: standard
  --quiet                       Suppress application console logs
  -h, --help, /?, usage         Show help

BEHAVIOR
  No authentication, dashboard, management APIs, or database.
  One model per process; no model switching, copying, or deletion through the API.
  Downloads include split shards and a matching mmproj projector, and are tracked in
  <models-dir>/registry.json; delete a model's files and registry entry to remove it.
  Paths resolve relative to your working directory (settings-file paths, relative to
  the file); installed tools run anywhere.
  Inference requests may override generation defaults; context limits still apply.
  The model loads before the listener starts and /ready succeeds.
  Ctrl+C or SIGTERM cancels requests and gracefully releases the model.
  Exit codes: 0 normal/help, 2 invalid arguments, 1 startup/runtime failure.

EXAMPLES
  sharpai serve unsloth/Qwen3-8B-GGUF
  sharpai serve unsloth/Qwen3-8B-GGUF --quant Q4_K_M --port 8080
  sharpai serve ggml-org/SmolVLM-256M-Instruct-GGUF --models-dir /data/models
  sharpai serve --settings ./serve.json
  sharpai serve ./models/assistant.gguf
  sharpai serve ./models/assistant.gguf --port 8080 --served-model-name assistant
  sharpai serve /models/assistant.gguf --backend cuda --gpu-layers all --parallel 4
  sharpai serve ./models/embeddings.gguf --api openai --served-model-name embeddings

INSTALL / UPDATE / REMOVE (published package feed)
  dotnet tool install --global SharpAI.Serve
  dotnet tool update --global SharpAI.Serve
  dotnet tool uninstall --global SharpAI.Serve
""";
    }
}
