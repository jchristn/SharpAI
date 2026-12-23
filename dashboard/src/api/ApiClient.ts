// Hand-rolled fetch-based SharpAI API client (no axios), per FRONTEND_ARCHITECTURE. One typed client
// carries auth, builds URLs, serializes JSON, and normalizes errors into ApiError. Every rebuilt
// dashboard view depends on this rather than calling fetch directly.

import i18n from '../i18n/config';
import { downloadName, isBinaryBody } from './binary';
import type { DownloadedFile, FileDeleted, FileList, FileListQuery, FileObject, UploadFileOptions } from './files';

import type {
  Credentials,
  CreatedCredential,
  CreateUserRequest,
  Credential,
  EffectivePermissions,
  EnumerationQuery,
  EnumerationResult,
  HealthStatus,
  LoginResponse,
  SessionDetails,
  Tenant,
  User,
} from './types';

export class ApiError extends Error {
  public readonly status: number;
  public readonly body: unknown;

  constructor(status: number, message: string, body: unknown) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.body = body;
  }
}

type QueryValue = string | number | boolean | undefined | null;

export class ApiClient {
  private baseUrl: string;
  private credentials: Credentials;
  private getLocale?: () => string;
  private onUnauthorized?: () => void;

  constructor(baseUrl: string, credentials: Credentials = { kind: 'none' }, getLocale?: () => string, onUnauthorized?: () => void) {
    this.baseUrl = baseUrl.replace(/\/+$/, '');
    this.credentials = credentials;
    this.getLocale = getLocale;
    this.onUnauthorized = onUnauthorized;
  }

  private localeHeader(): Record<string, string> {
    const locale = this.getLocale?.();
    return locale ? { 'accept-language': locale } : {};
  }

  // ---- auth state ----

  setCredentials(credentials: Credentials): void {
    this.credentials = credentials;
  }

  clearCredentials(): void {
    this.credentials = { kind: 'none' };
  }

  private authHeaders(): Record<string, string> {
    switch (this.credentials.kind) {
      case 'bearer':
        return { authorization: `Bearer ${this.credentials.token}` };
      case 'apiKey':
        return { 'x-api-key': this.credentials.apiKey };
      case 'accessKey':
        return {
          'x-access-key': this.credentials.accessKey,
          'x-secret-key': this.credentials.secretKey,
        };
      default:
        return {};
    }
  }

  private buildUrl(path: string, query?: Record<string, QueryValue>): string {
    const url = `${this.baseUrl}${path.startsWith('/') ? path : `/${path}`}`;
    if (!query) return url;
    const params = new URLSearchParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && value !== '') params.append(key, String(value));
    }
    const qs = params.toString();
    return qs ? `${url}?${qs}` : url;
  }

  private async request<T>(
    method: string,
    path: string,
    options?: { query?: Record<string, QueryValue>; body?: unknown; headers?: Record<string, string>; signal?:AbortSignal },
  ): Promise<T> {
    const headers: Record<string, string> = { ...this.localeHeader(), ...this.authHeaders(), ...(options?.headers ?? {}) };
    let body: string | undefined;
    if (options?.body !== undefined) {
      headers['content-type'] = 'application/json';
      body = JSON.stringify(options.body);
    }

    const response = await fetch(this.buildUrl(path, options?.query), { method, headers, body, signal:options?.signal });
    if(response.status===401 && !(method==='POST'&&path==='/v1.0/token'))this.onUnauthorized?.();
    const text = await response.text();
    let parsed: unknown;
    try {
      parsed = text.length > 0 ? JSON.parse(text) : undefined;
    } catch {
      throw new ApiError(response.ok ? 502 : response.status, i18n.t('settings.invalidResponse'), { code: 'invalid_api_response' });
    }

    if (!response.ok) {
      throw new ApiError(response.status, extractError(parsed) ?? response.statusText, parsed);
    }
    return parsed as T;
  }

  // ---- health / settings ----

  health(): Promise<HealthStatus> {
    return this.request<HealthStatus>('GET', '/health');
  }

  ready(): Promise<HealthStatus> {
    return this.request<HealthStatus>('GET', '/ready');
  }

  getSettings(): Promise<unknown> {
    return this.request<unknown>('GET', '/api/settings');
  }

  updateSettings(settings: unknown): Promise<unknown> {
    return this.request<unknown>('PUT', '/api/settings', { body: settings });
  }

  // ---- models ----

  listModels(): Promise<unknown> {
    return this.request<unknown>('GET', '/api/tags');
  }

  runningModels(): Promise<unknown> {
    return this.request<unknown>('GET', '/api/ps');
  }

  showModel(name: string): Promise<unknown> {
    return this.request<unknown>('POST', '/api/show', { body: { name } });
  }

  /** Pull a model, streaming newline-delimited progress lines to the callback. */
  async pullModel(name: string, onLine: (line: string) => void): Promise<void> {
    const response = await fetch(this.buildUrl('/api/pull'), {
      method: 'POST',
      headers: { ...this.localeHeader(), ...this.authHeaders(), 'content-type': 'application/json' },
      body: JSON.stringify({ name }),
    });
    if (!response.ok) {
      const text = await response.text();
      throw new ApiError(response.status, extractError(safeJsonParse(text)) ?? response.statusText, text);
    }
    if (response.headers?.get('content-type')?.includes('text/html')) throw new ApiError(502, i18n.t('settings.invalidResponse'), null);
    const reader = response.body?.getReader();
    if (!reader) return;
    const report = (line: string): void => {
      const event = safeJsonParse(line) as { error?: string };
      if (event && typeof event.error === 'string') throw new ApiError(502, event.error, event);
      onLine(line);
    };
    const decoder = new TextDecoder();
    let buffer = '';
    for (;;) {
      const chunk = await reader.read();
      if (chunk.done) break;
      buffer += decoder.decode(chunk.value, { stream: true });
      let index = buffer.indexOf('\n');
      while (index >= 0) {
        const line = buffer.slice(0, index).trim();
        buffer = buffer.slice(index + 1);
        if (line) report(line);
        index = buffer.indexOf('\n');
      }
    }
    if (buffer.trim()) report(buffer.trim());
  }

  openapi(): Promise<unknown> {
    return this.request<unknown>('GET', '/openapi.json');
  }

  /**
   * Execute an arbitrary request (for the API Explorer). Carries inherited auth, never throws on non-2xx —
   * the caller renders the status, headers, timing, and body itself. Cross-origin servers expose only the
   * headers named in Access-Control-Expose-Headers.
   */
  async execute(method: string, path: string, body?: unknown): Promise<ExecuteResult> {
    const headers: Record<string, string> = { ...this.localeHeader(), ...this.authHeaders() };
    let payload: string | FormData | undefined;
    if (typeof FormData !== 'undefined' && body instanceof FormData) {
      // The browser writes the multipart boundary into Content-Type itself.
      payload = body;
    } else if (body !== undefined && body !== null && body !== '') {
      headers['content-type'] = 'application/json';
      payload = typeof body === 'string' ? body : JSON.stringify(body);
    }
    const url = this.buildUrl(path);
    const started = performance.now();
    const response = await fetch(url, { method, headers, body: payload });
    const firstByteMs = performance.now() - started;
    const contentType = response.headers?.get('content-type') ?? null;
    let bytes: Uint8Array;
    if (typeof response.arrayBuffer === 'function') bytes = new Uint8Array(await response.arrayBuffer());
    else bytes = new TextEncoder().encode(await response.text());
    const durationMs = performance.now() - started;
    const binary = isBinaryBody(contentType, bytes);
    const text = binary ? '' : new TextDecoder().decode(bytes);
    const responseHeaders: ExecuteHeader[] = [];
    response.headers?.forEach((value, name) => { responseHeaders.push({ name, value }); });
    responseHeaders.sort((a, b) => a.name.localeCompare(b.name));
    return {
      status: response.status,
      statusText: response.statusText,
      ok: response.ok,
      body: binary ? null : text.length > 0 ? safeJsonParse(text) : null,
      text,
      headers: responseHeaders,
      durationMs,
      firstByteMs,
      sizeBytes: bytes.length,
      receivedAt: new Date().toISOString(),
      url,
      method,
      ...(binary ? { binary: true, blob: new Blob([bytes as BlobPart], { type: contentType ?? 'application/octet-stream' }), filename: downloadName(url, response.headers?.get('content-disposition')) } : {}),
    };
  }

  /** Fetch the Prometheus text exposition from /metrics (raw text, not JSON). */
  async metrics(): Promise<string> {
    const response = await fetch(this.buildUrl('/engine-metrics'), {
      headers: { ...this.localeHeader(), ...this.authHeaders() },
    });
    if (!response.ok) {
      throw new ApiError(response.status, response.statusText, undefined);
    }
    return response.text();
  }

  deleteModel(name: string): Promise<unknown> {
    return this.request<unknown>('DELETE', '/api/delete', { body: { name } });
  }

  unloadModel(name?: string): Promise<unknown> {
    return this.request<unknown>('POST', '/api/unload', { body: name ? { name } : {} });
  }

  // ---- inference ----

  chat(body: unknown, signal?:AbortSignal): Promise<unknown> {
    return this.request<unknown>('POST', '/api/chat', { body, signal });
  }

  /** Stream a chat completion, invoking onEvent with each parsed newline-delimited JSON chunk. */
  async chatStream(body: Record<string, unknown>, onEvent: (event: unknown) => void, signal?: AbortSignal): Promise<void> {
    const response = await fetch(this.buildUrl('/api/chat'), {
      method: 'POST',
      headers: { ...this.localeHeader(), ...this.authHeaders(), 'content-type': 'application/json' },
      body: JSON.stringify({ ...body, stream: true }),
      signal,
    });
    if (!response.ok) {
      const text = await response.text();
      throw new ApiError(response.status, extractError(safeJsonParse(text)) ?? response.statusText, text);
    }
    if (response.headers?.get('content-type')?.includes('text/html')) throw new ApiError(502, i18n.t('settings.invalidResponse'), null);
    const reader = response.body?.getReader();
    if (!reader) return;
    const decoder = new TextDecoder();
    let buffer = '';
    for (;;) {
      const chunk = await reader.read();
      if (chunk.done) break;
      buffer += decoder.decode(chunk.value, { stream: true });
      let index = buffer.indexOf('\n');
      while (index >= 0) {
        const line = buffer.slice(0, index).trim();
        buffer = buffer.slice(index + 1);
        if (line) onEvent(safeJsonParse(line));
        index = buffer.indexOf('\n');
      }
    }
    if (buffer.trim()) onEvent(safeJsonParse(buffer.trim()));
  }

  /** OpenAI-compatible chat completion (non-streaming); used when messages carry content parts. */
  chatCompletion(body: Record<string, unknown>, signal?: AbortSignal): Promise<unknown> {
    return this.request<unknown>('POST', '/v1/chat/completions', { body: { ...body, stream: false }, signal });
  }

  /** Stream an OpenAI-compatible chat completion, invoking onEvent with each parsed server-sent event. */
  async chatCompletionStream(body: Record<string, unknown>, onEvent: (event: unknown) => void, signal?: AbortSignal): Promise<void> {
    const response = await fetch(this.buildUrl('/v1/chat/completions'), {
      method: 'POST',
      headers: { ...this.localeHeader(), ...this.authHeaders(), 'content-type': 'application/json', accept: 'text/event-stream' },
      body: JSON.stringify({ ...body, stream: true, stream_options: { include_usage: true } }),
      signal,
    });
    if (response.status === 401) this.onUnauthorized?.();
    if (!response.ok) {
      const text = await response.text();
      throw new ApiError(response.status, extractError(safeJsonParse(text)) ?? response.statusText, text);
    }
    if (response.headers?.get('content-type')?.includes('text/html')) throw new ApiError(502, i18n.t('settings.invalidResponse'), null);
    const reader = response.body?.getReader();
    if (!reader) return;
    const decoder = new TextDecoder();
    let buffer = '';
    const flush = (block: string): void => {
      const data = block.split(/\r?\n/).filter(line => line.startsWith('data:')).map(line => line.slice(5).replace(/^ /, '')).join('\n');
      if (!data || data === '[DONE]') return;
      onEvent(safeJsonParse(data));
    };
    for (;;) {
      const chunk = await reader.read();
      if (chunk.done) break;
      buffer += decoder.decode(chunk.value, { stream: true });
      let match = /\r?\n\r?\n/.exec(buffer);
      while (match) {
        flush(buffer.slice(0, match.index));
        buffer = buffer.slice(match.index + match[0].length);
        match = /\r?\n\r?\n/.exec(buffer);
      }
    }
    buffer += decoder.decode();
    if (buffer.trim()) flush(buffer);
  }

  // ---- files (OpenAI Files API) ----

  listFiles(query?: FileListQuery): Promise<FileList> {
    return this.request<FileList>('GET', '/v1/files', { query: query ? { ...query } : undefined });
  }

  getFile(id: string): Promise<FileObject> {
    return this.request<FileObject>('GET', `/v1/files/${encodeURIComponent(id)}`);
  }

  deleteFile(id: string): Promise<FileDeleted> {
    return this.request<FileDeleted>('DELETE', `/v1/files/${encodeURIComponent(id)}`);
  }

  /**
   * Upload a file as multipart/form-data. Uses XMLHttpRequest so upload progress can be reported. Failures
   * reject with ApiError; a network failure uses status 0 and an abort rejects with an AbortError.
   */
  uploadFile(file: Blob, filename: string, purpose: string, options?: UploadFileOptions): Promise<FileObject> {
    const form = new FormData();
    form.append('purpose', purpose);
    form.append('file', file, filename);
    return new Promise<FileObject>((resolve, reject) => {
      const xhr = new XMLHttpRequest();
      xhr.open('POST', this.buildUrl('/v1/files'));
      for (const [name, value] of Object.entries({ ...this.localeHeader(), ...this.authHeaders() })) xhr.setRequestHeader(name, value);
      xhr.upload.onprogress = (event: ProgressEvent): void => {
        options?.onProgress?.({ loaded: event.loaded, total: event.lengthComputable ? event.total : file.size });
      };
      xhr.onload = (): void => {
        const parsed = xhr.responseText ? safeJsonParse(xhr.responseText) : undefined;
        if (xhr.status === 401) this.onUnauthorized?.();
        if (xhr.status >= 200 && xhr.status < 300 && parsed && typeof parsed === 'object') { resolve(parsed as FileObject); return; }
        if (xhr.status >= 200 && xhr.status < 300) { reject(new ApiError(502, i18n.t('settings.invalidResponse'), parsed)); return; }
        reject(new ApiError(xhr.status, extractError(parsed) ?? xhr.statusText, parsed));
      };
      xhr.onerror = (): void => reject(new ApiError(0, i18n.t('files.errors.network'), null));
      xhr.onabort = (): void => reject(new DOMException('Upload aborted', 'AbortError'));
      if (options?.signal) {
        if (options.signal.aborted) { xhr.abort(); return; }
        options.signal.addEventListener('abort', () => xhr.abort(), { once: true });
      }
      xhr.send(form);
    });
  }

  /** Download a file's stored bytes with the session's credentials. */
  async downloadFile(id: string): Promise<DownloadedFile> {
    const response = await fetch(this.buildUrl(`/v1/files/${encodeURIComponent(id)}/content`), {
      headers: { ...this.localeHeader(), ...this.authHeaders() },
    });
    if (response.status === 401) this.onUnauthorized?.();
    if (!response.ok) {
      const text = await response.text();
      throw new ApiError(response.status, extractError(safeJsonParse(text)) ?? response.statusText, text);
    }
    const blob = await response.blob();
    return { blob, contentType: response.headers?.get('content-type') ?? blob.type };
  }

  generate(body: unknown): Promise<unknown> {
    return this.request<unknown>('POST', '/api/generate', { body });
  }

  embeddings(body: unknown, signal?:AbortSignal): Promise<unknown> {
    return this.request<unknown>('POST', '/api/embed', { body, signal });
  }

  // ---- request history ----

  requestHistory(query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<unknown>> {
    return this.request<EnumerationResult<unknown>>('GET', '/v1.0/api/request-history', { query });
  }

  requestHistorySummary(query?: Record<string, QueryValue>): Promise<unknown> {
    return this.request<unknown>('GET', '/v1.0/api/request-history/summary', { query });
  }

  requestHistoryEntry(id: string): Promise<unknown> {
    return this.request<unknown>('GET', `/v1.0/api/request-history/${encodeURIComponent(id)}`);
  }

  // ---- authentication ----

  login(email: string, password: string, tenantGuid?: string): Promise<LoginResponse> {
    const headers: Record<string, string> = { 'x-email': email, 'x-password': password };
    if (tenantGuid) headers['x-tenant-guid'] = tenantGuid;
    return this.request<LoginResponse>('POST', '/v1.0/token', { headers });
  }

  session(): Promise<SessionDetails> {
    return this.request<SessionDetails>('GET', '/v1.0/token');
  }

  logout(): Promise<unknown> {
    return this.request<unknown>('DELETE', '/v1.0/token');
  }

  audit(query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<unknown>> {
    return this.request<EnumerationResult<unknown>>('GET', '/v1.0/api/audit', { query });
  }

  /** Scoped reusable prompts and generation configurations. */
  libraryContext(tenantId?:string):Promise<import('./library').LibraryContext> {
    return this.request('GET','/v1.0/library-context',{query:tenantId?{tenantId}:undefined});
  }
  libraryList(kind:import('./library').LibraryKind,query?:Record<string,QueryValue>):Promise<EnumerationResult<import('./library').LibraryItem>> {
    return this.request('GET',`/v1.0/${kind}`,{query});
  }
  librarySave(kind:import('./library').LibraryKind,body:Partial<import('./library').LibraryItem>,id?:string,duplicate=false):Promise<import('./library').LibraryItem> {
    return this.request(id&&!duplicate?'PUT':'POST',`/v1.0/${kind}${id?`/${encodeURIComponent(id)}${duplicate?'/duplicate':''}`:''}`,{body});
  }
  libraryDelete(kind:import('./library').LibraryKind,id:string):Promise<unknown> {
    return this.request('DELETE',`/v1.0/${kind}/${encodeURIComponent(id)}`);
  }

  // ---- management (RBAC) ----

  administrationContext(): Promise<import('./administration').AdministrationContext> {
    return this.request('GET','/v1.0/auth/context');
  }

  administration<T=unknown>(method:string, tenant:string|null, section:string, body?:unknown, query?:Record<string,QueryValue>):Promise<T> {
    const path=(section==='tenants' || section.startsWith('tenants/')) ? `/v1.0/${section}` : section==='audit' ? '/v1.0/api/audit' : `/v1.0/tenants/${encodeURIComponent(tenant ?? '')}/${section}`;
    return this.request<T>(method,path,{body,query});
  }

  listTenants(query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<Tenant>> {
    return this.request<EnumerationResult<Tenant>>('GET', '/v1.0/tenants', { query });
  }

  createTenant(name: string): Promise<Tenant> {
    return this.request<Tenant>('POST', '/v1.0/tenants', { body: { Name: name } });
  }

  listUsers(tenantGuid: string, query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<User>> {
    return this.request<EnumerationResult<User>>('GET', `/v1.0/tenants/${tenantGuid}/users`, { query });
  }

  createUser(tenantGuid: string, body: CreateUserRequest): Promise<User> {
    return this.request<User>('POST', `/v1.0/tenants/${tenantGuid}/users`, { body });
  }

  deleteUser(tenantGuid: string, userGuid: string): Promise<unknown> {
    return this.request<unknown>('DELETE', `/v1.0/tenants/${tenantGuid}/users/${userGuid}`);
  }

  listCredentials(tenantGuid: string, query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<Credential>> {
    return this.request<EnumerationResult<Credential>>('GET', `/v1.0/tenants/${tenantGuid}/credentials`, { query });
  }

  createCredential(tenantGuid: string, userGuid: string, name: string): Promise<CreatedCredential> {
    return this.request<CreatedCredential>('POST', `/v1.0/tenants/${tenantGuid}/credentials`, {
      body: { UserGuid: userGuid, Name: name },
    });
  }

  listRoles(tenantGuid: string, query?: EnumerationQuery & Record<string, QueryValue>): Promise<EnumerationResult<unknown>> {
    return this.request<EnumerationResult<unknown>>('GET', `/v1.0/tenants/${tenantGuid}/roles`, { query });
  }

  userPermissions(tenantGuid: string, userGuid: string): Promise<EffectivePermissions> {
    return this.request<EffectivePermissions>('GET', `/v1.0/tenants/${tenantGuid}/users/${userGuid}/permissions`);
  }

  credentialPermissions(tenantGuid: string, credentialGuid: string): Promise<EffectivePermissions> {
    return this.request<EffectivePermissions>(
      'GET',
      `/v1.0/tenants/${tenantGuid}/credentials/${credentialGuid}/permissions`,
    );
  }
}

function safeJsonParse(text: string): unknown {
  try {
    return JSON.parse(text) as unknown;
  } catch {
    return text;
  }
}

function extractError(parsed: unknown): string | undefined {
  if (parsed && typeof parsed === 'object') {
    const record = parsed as Record<string, unknown>;
    const error = record.error;
    if (typeof error === 'string') return error;
    if (error && typeof error === 'object') {
      const message = (error as Record<string, unknown>).message;
      if (typeof message === 'string') return message;
    }
    if (typeof record.message === 'string') return record.message;
    if (typeof record.Message === 'string') return record.Message;
  }
  return undefined;
}

/** One response header returned by {@link ApiClient.execute}. */
export interface ExecuteHeader {
  name: string;
  value: string;
}

/** The full outcome of an API Explorer request. */
export interface ExecuteResult {
  status: number;
  statusText: string;
  ok: boolean;
  /** Parsed JSON when the body is JSON, the raw text otherwise, or null when empty. */
  body: unknown;
  /** The raw response text. */
  text: string;
  /** Headers readable by the page, sorted by name. */
  headers: ExecuteHeader[];
  /** Milliseconds from sending the request until the body was fully read. */
  durationMs: number;
  /** Milliseconds from sending the request until response headers arrived. */
  firstByteMs: number;
  /** Size of the response body in bytes. */
  sizeBytes: number;
  /** ISO 8601 time at which the response finished. */
  receivedAt: string;
  url: string;
  method: string;
  /** True when the body is binary; text and body are then empty and blob holds the bytes. */
  binary?: boolean;
  blob?: Blob;
  /** Suggested download name for a binary body. */
  filename?: string;
}
