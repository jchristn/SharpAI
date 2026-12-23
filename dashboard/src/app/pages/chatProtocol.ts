// Converts playground turns into Ollama (/api/chat) or OpenAI (/v1/chat/completions) requests and normalizes
// both protocols' response events. Turns with attachments use OpenAI content parts; others keep Ollama.
import type { GenerationConfiguration } from '../../api/library';
import { generationRequest } from '../../api/library';
import type { Attachment, ContentPart } from './attachments';
import { toContentParts } from './attachments';

export interface ChatTurn {
  role: 'system' | 'user' | 'assistant';
  content: string;
  attachments?: Attachment[];
}

export interface OpenAIMessage {
  role: 'system' | 'user' | 'assistant';
  content: string | ContentPart[];
}

/** One normalized response event: content and reasoning deltas plus terminal metadata when present. */
export interface ChatUpdate {
  content: string;
  reasoning: string;
  done: boolean;
  tokenLimit: boolean;
  error?: string;
  input?: number;
  output?: number;
  /** Server-reported first-token latency, milliseconds. */
  firstTokenMs?: number;
  /** Server-reported generation time, seconds. */
  generationSeconds?: number;
}

/** True when any turn carries attachments, so the request must use OpenAI content parts. */
export function needsContentParts(turns: ChatTurn[]): boolean {
  return turns.some(turn => (turn.attachments?.length ?? 0) > 0);
}

export function openAIMessages(turns: ChatTurn[]): OpenAIMessage[] {
  return turns.map(turn => turn.role === 'user' && turn.attachments?.length
    ? { role: turn.role, content: toContentParts(turn.content, turn.attachments) }
    : { role: turn.role, content: turn.content });
}

/** Map the playground's generation configuration to OpenAI chat completion parameters. */
export function openAIParameters(configuration: GenerationConfiguration): Record<string, unknown> {
  const parameters: Record<string, unknown> = {};
  if (configuration.Temperature != null) parameters.temperature = configuration.Temperature;
  if (configuration.MaxTokens != null) parameters.max_tokens = configuration.MaxTokens;
  if (configuration.TopP != null) parameters.top_p = configuration.TopP;
  if (configuration.PresencePenalty != null) parameters.presence_penalty = configuration.PresencePenalty;
  if (configuration.FrequencyPenalty != null) parameters.frequency_penalty = configuration.FrequencyPenalty;
  if (configuration.Seed != null) parameters.seed = configuration.Seed;
  if (configuration.Stop.length) parameters.stop = configuration.Stop;
  if (configuration.JsonOutput) parameters.response_format = { type: 'json_object' };
  parameters.stream = configuration.StreamResponse;
  return parameters;
}

export function openAIRequest(model: string, turns: ChatTurn[], configuration: GenerationConfiguration): Record<string, unknown> {
  return { model, messages: openAIMessages(turns), ...openAIParameters(configuration) };
}

export function ollamaRequest(model: string, turns: ChatTurn[], configuration: GenerationConfiguration): Record<string, unknown> {
  return { model, messages: turns.map(({ role, content }) => ({ role, content })), ...generationRequest(configuration) };
}

function errorText(value: unknown): string | undefined {
  if (!value) return undefined;
  if (typeof value === 'string') return value;
  if (typeof value === 'object') {
    const message = (value as Record<string, unknown>).message;
    return typeof message === 'string' ? message : JSON.stringify(value);
  }
  return String(value);
}

/** Normalize an Ollama /api/chat event (stream chunk or complete response). */
export function parseOllamaEvent(event: unknown): ChatUpdate {
  const record = (event ?? {}) as Record<string, unknown>;
  const message = (record.message ?? {}) as { content?: string; thinking?: string };
  return {
    content: message.content ?? '',
    reasoning: message.thinking ?? '',
    done: record.done === true,
    tokenLimit: record.done_reason === 'length',
    error: errorText(record.error),
    input: typeof record.prompt_eval_count === 'number' ? record.prompt_eval_count : undefined,
    output: typeof record.eval_count === 'number' ? record.eval_count : undefined,
    firstTokenMs: typeof record.first_token_duration === 'number' && record.first_token_duration > 0 ? record.first_token_duration / 1e6 : undefined,
    generationSeconds: typeof record.eval_duration === 'number' ? record.eval_duration / 1e9 : undefined,
  };
}

/** Normalize an OpenAI chat completion, or one streamed chat.completion.chunk. */
export function parseOpenAIEvent(event: unknown): ChatUpdate {
  const record = (event ?? {}) as Record<string, unknown>;
  const choices = Array.isArray(record.choices) ? record.choices as Record<string, unknown>[] : [];
  const choice = choices.find(item => (item.index ?? 0) === 0) ?? choices[0];
  const message = ((choice?.delta ?? choice?.message) ?? {}) as { content?: string | null; reasoning_content?: string | null };
  const finish = typeof choice?.finish_reason === 'string' ? choice.finish_reason : undefined;
  const usage = record.usage as { prompt_tokens?: number; completion_tokens?: number } | null | undefined;
  return {
    content: message.content ?? '',
    reasoning: message.reasoning_content ?? '',
    done: finish !== undefined,
    tokenLimit: finish === 'length',
    error: errorText(record.error),
    input: typeof usage?.prompt_tokens === 'number' ? usage.prompt_tokens : undefined,
    output: typeof usage?.completion_tokens === 'number' ? usage.completion_tokens : undefined,
  };
}
