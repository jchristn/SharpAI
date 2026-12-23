# Changelog

## Current Version

v5.0.0

- Version aligned with the SharpAI 5.0.0 platform.
- Breaking: `SharpAI.Sdk` targets .NET 10 only, because it uses request and response types from the `SharpAI`
  package, which dropped .NET 8 for the LLamaSharp 1.1.2 engine. .NET 8 applications can keep using SDK 4.1.1
  against a 5.0.0 server. `SharpAI.Client` still targets .NET 8 and .NET 10.

## Previous Versions

v4.1.1

- Version aligned with the SharpAI 4.1.1 platform

v4.1.0

- Version aligned with the SharpAI 4.1.0 platform (Ollama and OpenAI compatibility release)
- Model `capabilities` are an Ollama-style string array; delete and show send the model name as both `model` and `name`

v4.0.1

- Version aligned with the SharpAI platform
- Fix installation: the required SharpAI.Client package is now published (SDK 2.0.1 could not be restored)
- Update System.Text.Json and System.Security.Cryptography.Pkcs to 10.0.16 (CVE-2026-128145, CVE-2026-136570)

v1.0.0

- Initial release of SharpAI SDK
- C# SDK for interacting with SharpAI server
- Support for both Ollama and OpenAI compatible API endpoints
- Model management capabilities
  - Pull models with streaming progress updates
  - List local models
  - Delete models
- AI Operations (Ollama API)
  - Text completion (non-streaming and streaming)
  - Chat completion (non-streaming and streaming)
  - Embeddings generation (single and multiple texts)
- AI Operations (OpenAI API)
  - Text completion (non-streaming and streaming)
  - Chat completion (non-streaming and streaming)
  - Embeddings generation (single and multiple texts)
- HTTP client functionality
  - GET, POST, DELETE request support
  - Streaming response handling
  - Chunked transfer encoding support
  - Configurable timeouts and logging
- JSON serialization
  - Built-in JSON serialization with customizable options
  - Support for enum string conversion
  - Case-insensitive property matching
- Logging and debugging
  - Request/response logging
  - Custom logger support
  - Debug mode for detailed output
- Dependencies
  - SharpAI (1.0.14) - Core SharpAI functionality
  - RestWrapper (3.1.8) - HTTP client wrapper
  - System.Text.Json (9.0.9) - JSON serialization
- Platform support
  - .NET 8.0 minimum requirement
  - Cross-platform compatibility


Notes from previous versions will be placed here.
