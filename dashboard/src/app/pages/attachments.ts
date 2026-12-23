// Playground attachments: classification, capability gating, size limits, and conversion to OpenAI chat
// content parts. Pure helpers (apart from FileReader) so they are unit-tested without the page.

export type AttachmentKind = 'image' | 'audio' | 'text' | 'file';
export type AudioFormat = 'wav' | 'mp3' | 'flac';

/** One attachment on a user turn. Exactly one payload field is set, according to kind. */
export interface Attachment {
  id: string;
  kind: AttachmentKind;
  name: string;
  size: number;
  mimeType: string;
  /** image: a data: URL. */
  dataUrl?: string;
  /** audio: base64 without the data: prefix. */
  data?: string;
  format?: AudioFormat;
  /** text: decoded UTF-8 content. */
  text?: string;
  /** file: an id from /v1/files; referencedKind says how the server will treat it. */
  fileId?: string;
  referencedKind?: AttachmentKind;
}

export interface TextContentPart { type: 'text'; text: string; }
export interface ImageContentPart { type: 'image_url'; image_url: { url: string }; }
export interface AudioContentPart { type: 'input_audio'; input_audio: { data: string; format: AudioFormat }; }
export interface FileContentPart { type: 'file'; file: { file_id: string }; }
export type ContentPart = TextContentPart | ImageContentPart | AudioContentPart | FileContentPart;

export interface ModelCapabilities {
  vision: boolean;
  audio: boolean;
}

/** Why an attachment is not allowed for the selected model, or allowed. */
export interface AttachmentGate {
  allowed: boolean;
  /** Translation key explaining a refusal. */
  reasonKey?: string;
}

export const MAX_ATTACHMENTS = 8;
export const MAX_IMAGE_BYTES = 10 * 1024 * 1024;
export const MAX_AUDIO_BYTES = 25 * 1024 * 1024;
export const MAX_TEXT_BYTES = 1024 * 1024;

const IMAGE_TYPES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
const IMAGE_EXTENSIONS = ['png', 'jpg', 'jpeg', 'gif', 'webp'];
const AUDIO_TYPES: Record<string, AudioFormat> = {
  'audio/wav': 'wav', 'audio/x-wav': 'wav', 'audio/wave': 'wav', 'audio/vnd.wave': 'wav',
  'audio/mpeg': 'mp3', 'audio/mp3': 'mp3', 'audio/flac': 'flac', 'audio/x-flac': 'flac',
};
const AUDIO_EXTENSIONS: Record<string, AudioFormat> = { wav: 'wav', mp3: 'mp3', flac: 'flac' };
const TEXT_EXTENSIONS = [
  'txt', 'text', 'md', 'markdown', 'csv', 'tsv', 'json', 'jsonl', 'ndjson', 'xml', 'yaml', 'yml', 'toml', 'ini', 'cfg', 'conf', 'env', 'log',
  'html', 'htm', 'css', 'scss', 'less', 'js', 'mjs', 'cjs', 'jsx', 'ts', 'tsx', 'py', 'cs', 'csproj', 'java', 'kt', 'kts', 'scala', 'go', 'rs', 'rb',
  'php', 'c', 'h', 'cc', 'cpp', 'hpp', 'm', 'swift', 'sh', 'bash', 'zsh', 'ps1', 'bat', 'cmd', 'sql', 'r', 'lua', 'pl', 'dart', 'vue', 'svelte',
  'graphql', 'proto', 'tf', 'gradle', 'dockerfile', 'makefile', 'rst', 'tex', 'srt', 'vtt', 'svg',
];
const TEXT_TYPES = /^(text\/|application\/(json|x-ndjson|xml|javascript|x-javascript|typescript|x-typescript|x-sh|x-yaml|yaml|toml|sql|x-python|graphql)|image\/svg\+xml)/i;

function extension(name: string): string {
  const base = name.toLowerCase().split(/[\\/]/).pop() ?? '';
  if (base === 'dockerfile' || base === 'makefile') return base;
  const index = base.lastIndexOf('.');
  return index >= 0 ? base.slice(index + 1) : '';
}

/** The audio format for an audio file name or type, or null when unsupported. */
export function audioFormat(name: string, type: string): AudioFormat | null {
  return AUDIO_TYPES[type.toLowerCase()] ?? AUDIO_EXTENSIONS[extension(name)] ?? null;
}

/** Classify a file by its type and name. Returns null for unsupported types. */
export function classifyFile(name: string, type: string): Exclude<AttachmentKind, 'file'> | null {
  const mime = type.toLowerCase();
  const ext = extension(name);
  if (mime !== 'image/svg+xml' && (IMAGE_TYPES.includes(mime) || (!mime && IMAGE_EXTENSIONS.includes(ext)) || (mime === 'application/octet-stream' && IMAGE_EXTENSIONS.includes(ext)))) return 'image';
  if (audioFormat(name, mime)) return 'audio';
  if (TEXT_TYPES.test(mime) || TEXT_EXTENSIONS.includes(ext)) return 'text';
  return null;
}

/** Read the vision/audio capabilities from an Ollama capability string array (or the legacy object form). */
export function capabilitiesOf(capabilities: unknown): ModelCapabilities {
  if (Array.isArray(capabilities)) {
    const names = capabilities.map(item => String(item).toLowerCase());
    return { vision: names.includes('vision'), audio: names.includes('audio') };
  }
  if (capabilities && typeof capabilities === 'object') {
    const record = capabilities as Record<string, unknown>;
    return { vision: record.vision === true, audio: record.audio === true };
  }
  return { vision: false, audio: false };
}

/** Images need the vision capability and audio needs the audio capability; text is always allowed. */
export function attachmentGate(kind: AttachmentKind, capabilities: ModelCapabilities, referencedKind?: AttachmentKind): AttachmentGate {
  const effective = kind === 'file' ? referencedKind : kind;
  if (effective === 'image' && !capabilities.vision) return { allowed: false, reasonKey: 'chat.imageDisabled' };
  if (effective === 'audio' && !capabilities.audio) return { allowed: false, reasonKey: 'chat.audioDisabled' };
  if (kind === 'file' && effective === undefined) return { allowed: false, reasonKey: 'chat.pickUnsupported' };
  return { allowed: true };
}

/** The size limit in bytes for an attachment kind. */
export function sizeLimit(kind: Exclude<AttachmentKind, 'file'>): number {
  return kind === 'image' ? MAX_IMAGE_BYTES : kind === 'audio' ? MAX_AUDIO_BYTES : MAX_TEXT_BYTES;
}

/** A fence longer than any backtick run in the text, so inlined content cannot close it early. */
function fence(text: string): string {
  let longest = 0;
  for (const match of text.matchAll(/`+/g)) longest = Math.max(longest, match[0].length);
  return '`'.repeat(Math.max(3, longest + 1));
}

/** Inline a text file as a fenced block labelled with its name. */
export function inlineText(name: string, text: string): string {
  const marker = fence(text);
  return `${name}:\n${marker}\n${text}${text.endsWith('\n') ? '' : '\n'}${marker}`;
}

/** Convert a user turn's text and attachments into OpenAI chat content parts. */
export function toContentParts(text: string, attachments: Attachment[]): ContentPart[] {
  const parts: ContentPart[] = [];
  if (text.trim()) parts.push({ type: 'text', text });
  for (const attachment of attachments) {
    if (attachment.kind === 'image' && attachment.dataUrl) parts.push({ type: 'image_url', image_url: { url: attachment.dataUrl } });
    else if (attachment.kind === 'audio' && attachment.data && attachment.format) parts.push({ type: 'input_audio', input_audio: { data: attachment.data, format: attachment.format } });
    else if (attachment.kind === 'text' && attachment.text !== undefined) parts.push({ type: 'text', text: inlineText(attachment.name, attachment.text) });
    else if (attachment.kind === 'file' && attachment.fileId) parts.push({ type: 'file', file: { file_id: attachment.fileId } });
  }
  return parts;
}

/** A failure to add a file, as a translation key with interpolation values. */
export class AttachmentError extends Error {
  public readonly key: string;
  public readonly values: Record<string, string | number>;

  constructor(key: string, values: Record<string, string | number>) {
    super(key);
    this.name = 'AttachmentError';
    this.key = key;
    this.values = values;
  }
}

function readAs(file: Blob, mode: 'dataUrl' | 'text'): Promise<string> {
  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = (): void => resolve(String(reader.result ?? ''));
    reader.onerror = (): void => reject(reader.error ?? new Error('read failed'));
    if (mode === 'dataUrl') reader.readAsDataURL(file); else reader.readAsText(file);
  });
}

let sequence = 0;
function nextId(): string {
  sequence += 1;
  return `attachment-${Date.now().toString(36)}-${sequence}`;
}

/**
 * Read a local file into an attachment, enforcing type, capability, and size rules. Rejects with an
 * AttachmentError whose key and values describe the problem.
 */
export async function readAttachment(file: File, capabilities: ModelCapabilities, formatSize: (bytes: number) => string): Promise<Attachment> {
  const kind = classifyFile(file.name, file.type);
  if (!kind) throw new AttachmentError('chat.unsupported', { name: file.name });
  const gate = attachmentGate(kind, capabilities);
  if (!gate.allowed) throw new AttachmentError(gate.reasonKey ?? 'chat.unsupported', { name: file.name });
  const limit = sizeLimit(kind);
  if (file.size > limit) throw new AttachmentError('chat.tooLarge', { name: file.name, limit: formatSize(limit) });
  const base: Attachment = { id: nextId(), kind, name: file.name || kind, size: file.size, mimeType: file.type };
  try {
    if (kind === 'image') return { ...base, dataUrl: await readAs(file, 'dataUrl') };
    if (kind === 'audio') {
      const url = await readAs(file, 'dataUrl');
      return { ...base, data: url.slice(url.indexOf(',') + 1), format: audioFormat(file.name, file.type) ?? 'wav' };
    }
    const text = await readAs(file, 'text');
    if (text.includes('\u0000') || text.includes('\uFFFD')) throw new AttachmentError('chat.notText', { name: file.name });
    return { ...base, text };
  } catch (error) {
    if (error instanceof AttachmentError) throw error;
    throw new AttachmentError('chat.readFailed', { name: file.name });
  }
}

/** An attachment that references an uploaded file by id. */
export function fileReference(id: string, filename: string, bytes: number): Attachment {
  const referencedKind = classifyFile(filename, '') ?? undefined;
  return { id: nextId(), kind: 'file', name: filename, size: bytes, mimeType: '', fileId: id, referencedKind };
}
