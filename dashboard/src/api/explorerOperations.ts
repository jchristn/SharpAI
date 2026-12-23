// The API Explorer's operation list: the shared catalog (operations.json, also used by the terminal UI) plus
// dashboard-only entries for the OpenAI Files and audio APIs, which need multipart bodies or return bytes.
import operations from './operations.json';
import type { MultipartFieldTemplate } from './multipart';

export interface ExplorerOperation {
  method: string;
  path: string;
  tag: string;
  summary: string;
  example: unknown;
  /** Present when the request body is multipart/form-data; lists the default fields. */
  multipart?: MultipartFieldTemplate[];
}

const audioFields: MultipartFieldTemplate[] = [
  { name: 'file', kind: 'file' },
  { name: 'model', kind: 'text', value: '' },
  { name: 'response_format', kind: 'text', value: 'json' },
];

export const supplementalOperations: ExplorerOperation[] = [
  { method: 'GET', path: '/v1/files', tag: 'OpenAI - Files', summary: 'List files', example: null },
  { method: 'POST', path: '/v1/files', tag: 'OpenAI - Files', summary: 'Upload a file', example: null, multipart: [{ name: 'purpose', kind: 'text', value: 'user_data' }, { name: 'file', kind: 'file' }] },
  { method: 'GET', path: '/v1/files/{id}', tag: 'OpenAI - Files', summary: 'Retrieve file metadata', example: null },
  { method: 'DELETE', path: '/v1/files/{id}', tag: 'OpenAI - Files', summary: 'Delete a file', example: null },
  { method: 'GET', path: '/v1/files/{id}/content', tag: 'OpenAI - Files', summary: 'Download file content', example: null },
  { method: 'POST', path: '/v1/audio/transcriptions', tag: 'OpenAI - Audio', summary: 'Transcribe speech', example: null, multipart: audioFields },
  { method: 'POST', path: '/v1/audio/translations', tag: 'OpenAI - Audio', summary: 'Translate speech to English', example: null, multipart: audioFields },
];

const MULTIPART_KEYS = new Set(supplementalOperations.filter(operation => operation.multipart).map(operation => `${operation.method} ${operation.path}`));

/** True when the operation's request body is multipart/form-data. */
export function isMultipart(operation: Pick<ExplorerOperation, 'method' | 'path' | 'multipart'>): boolean {
  return operation.multipart !== undefined || MULTIPART_KEYS.has(`${operation.method} ${operation.path}`);
}

const catalog = operations as ExplorerOperation[];
export const explorerOperations: ExplorerOperation[] = [
  ...catalog,
  ...supplementalOperations.filter(extra => !catalog.some(operation => operation.method === extra.method && operation.path === extra.path)),
];
