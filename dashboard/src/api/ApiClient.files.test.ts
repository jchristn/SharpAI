import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiClient, ApiError } from './ApiClient';

const originalFetch = globalThis.fetch;
const originalXhr = globalThis.XMLHttpRequest;
afterEach(() => { globalThis.fetch = originalFetch; globalThis.XMLHttpRequest = originalXhr; vi.restoreAllMocks(); });

interface XhrRecord { method: string; url: string; headers: Record<string, string>; body: FormData | null }

/** A minimal XMLHttpRequest stand-in that reports progress and then responds. */
function installXhr(status: number, response: unknown, records: XhrRecord[]): void {
  class FakeXhr {
    status = 0; statusText = ''; responseText = '';
    upload: { onprogress: ((event: ProgressEvent) => void) | null } = { onprogress: null };
    onload: (() => void) | null = null; onerror: (() => void) | null = null; onabort: (() => void) | null = null;
    private record: XhrRecord = { method: '', url: '', headers: {}, body: null };
    open(method: string, url: string): void { this.record.method = method; this.record.url = url; }
    setRequestHeader(name: string, value: string): void { this.record.headers[name] = value; }
    abort(): void { this.onabort?.(); }
    send(body: FormData): void {
      this.record.body = body; records.push(this.record);
      this.upload.onprogress?.({ loaded: 5, total: 10, lengthComputable: true } as ProgressEvent);
      this.status = status; this.responseText = JSON.stringify(response);
      queueMicrotask(() => this.onload?.());
    }
  }
  globalThis.XMLHttpRequest = FakeXhr as unknown as typeof XMLHttpRequest;
}

describe('ApiClient files and multimodal requests', () => {
  it('uploads multipart with bearer auth and reports progress', async () => {
    const records: XhrRecord[] = [];
    installXhr(200, { id: 'file-1', object: 'file', bytes: 10, created_at: 1, filename: 'red.png', purpose: 'vision' }, records);
    const progress: number[] = [];
    const result = await new ApiClient('http://h/', { kind: 'bearer', token: 'tok' }).uploadFile(new File(['0123456789'], 'red.png'), 'red.png', 'vision', { onProgress: value => progress.push(value.loaded / value.total) });
    expect(result.id).toBe('file-1');
    expect(progress).toEqual([0.5]);
    expect(records[0]).toMatchObject({ method: 'POST', url: 'http://h/v1/files', headers: { authorization: 'Bearer tok' } });
    expect(records[0].headers['content-type']).toBeUndefined();
    expect(records[0].body?.get('purpose')).toBe('vision');
    expect((records[0].body?.get('file') as File).name).toBe('red.png');
  });

  it('rejects oversize uploads with the 413 status', async () => {
    installXhr(413, { error: { message: 'Request body too large.' } }, []);
    const failure = await new ApiClient('http://h').uploadFile(new Blob(['x']), 'a.bin', 'user_data').catch((error: unknown) => error);
    expect(failure).toBeInstanceOf(ApiError);
    expect(failure).toMatchObject({ status: 413, message: 'Request body too large.' });
  });

  it('lists, downloads, and deletes files', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ object: 'list', data: [], has_more: false }), { headers: { 'content-type': 'application/json' } }))
      .mockResolvedValueOnce(new Response(Uint8Array.of(1, 2), { headers: { 'content-type': 'image/png' } }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ error: { message: 'File not found.' } }), { status: 404 }));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    const api = new ApiClient('http://h', { kind: 'bearer', token: 'tok' });
    await api.listFiles({ purpose: 'vision', limit: 5, order: 'desc' });
    expect(fetchMock.mock.calls[0][0]).toBe('http://h/v1/files?purpose=vision&limit=5&order=desc');
    const downloaded = await api.downloadFile('file-1');
    expect(fetchMock.mock.calls[1][0]).toBe('http://h/v1/files/file-1/content');
    expect(fetchMock.mock.calls[1][1].headers.authorization).toBe('Bearer tok');
    expect(downloaded.blob.size).toBe(2);
    await expect(api.deleteFile('missing')).rejects.toMatchObject({ status: 404, message: 'File not found.' });
  });

  it('streams OpenAI server-sent events across chunk boundaries', async () => {
    const frames = 'data: {"choices":[{"index":0,"delta":{"reasoning_content":"hm"}}]}\n\ndata: {"choices":[{"index":0,"delta":{"content":"Red"}}]}\r\n\r\ndata: {"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}\n\ndata: {"choices":[],"usage":{"prompt_tokens":3,"completion_tokens":1}}\n\ndata: [DONE]\n\n';
    const bytes = new TextEncoder().encode(frames);
    const fetchMock = vi.fn().mockResolvedValue(new Response(new ReadableStream<Uint8Array>({ start(controller) { for (let index = 0; index < bytes.length; index += 7) controller.enqueue(bytes.slice(index, index + 7)); controller.close(); } }), { headers: { 'content-type': 'text/event-stream' } }));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    const events: unknown[] = [];
    await new ApiClient('http://h').chatCompletionStream({ model: 'm', messages: [] }, event => events.push(event));
    expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ model: 'm', messages: [], stream: true, stream_options: { include_usage: true } });
    expect(events).toHaveLength(4);
    expect(events[1]).toEqual({ choices: [{ index: 0, delta: { content: 'Red' } }] });
  });

  it('executes FormData without a JSON content type and reports binary bodies', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(Uint8Array.of(0x89, 0x50, 0, 1), { headers: { 'content-type': 'image/png' } }));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    const form = new FormData(); form.append('purpose', 'vision');
    const result = await new ApiClient('http://h').execute('POST', '/v1/files/file-9/content', form);
    expect(fetchMock.mock.calls[0][1].body).toBe(form);
    expect(fetchMock.mock.calls[0][1].headers['content-type']).toBeUndefined();
    expect(result).toMatchObject({ binary: true, text: '', body: null, sizeBytes: 4, filename: 'file-9.bin' });
    expect(result.blob?.size).toBe(4);
  });

  it('keeps JSON execution unchanged', async () => {
    globalThis.fetch = vi.fn().mockResolvedValue(new Response('{"a":1}', { headers: { 'content-type': 'application/json' } })) as unknown as typeof fetch;
    const result = await new ApiClient('http://h').execute('POST', '/api/show', { model: 'x' });
    expect(result).toMatchObject({ body: { a: 1 }, text: '{"a":1}', sizeBytes: 7 });
    expect(result.binary).toBeUndefined();
  });
});
