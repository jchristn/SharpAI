import { describe, expect, it } from 'vitest';
import { explorerOperations, isMultipart } from './explorerOperations';
import { buildFormData, multipartCurl, multipartField, multipartReady } from './multipart';

describe('multipart explorer requests', () => {
  it('detects multipart operations and keeps the shared catalog first', () => {
    const upload = explorerOperations.find(operation => operation.method === 'POST' && operation.path === '/v1/files');
    expect(upload && isMultipart(upload)).toBe(true);
    expect(isMultipart({ method: 'POST', path: '/v1/audio/transcriptions' })).toBe(true);
    expect(isMultipart({ method: 'POST', path: '/v1/audio/translations' })).toBe(true);
    expect(isMultipart({ method: 'POST', path: '/api/chat' })).toBe(false);
    expect(explorerOperations[0].path).toBe('/health');
    expect(new Set(explorerOperations.map(operation => `${operation.method} ${operation.path}`)).size).toBe(explorerOperations.length);
  });

  it('builds curl with --form-string for text and -F for files', () => {
    const purpose = multipartField({ name: 'purpose', kind: 'text', value: "it's @user_data" });
    const file = { ...multipartField({ name: 'file', kind: 'file' }), file: new File(['x'], 'my "red".png', { type: 'image/png' }) };
    const curl = multipartCurl('POST', 'http://localhost:8001/v1/files', [purpose, file]);
    expect(curl).toBe(`curl -X POST 'http://localhost:8001/v1/files' -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN" --form-string 'purpose=it'"'"'s @user_data' -F 'file=@"my \\"red\\".png"'`);
    expect(curl).not.toContain('Content-Type');
    expect(multipartCurl('POST', 'http://h/v1/files', [multipartField({ name: 'file', kind: 'file' })])).toContain(`-F 'file=@"path/to/file"'`);
  });

  it('requires names and files, and builds FormData without empty names', () => {
    const text = multipartField({ name: 'purpose', kind: 'text', value: 'vision' });
    const empty = multipartField({ name: 'file', kind: 'file' });
    expect(multipartReady([text, empty])).toBe(false);
    const chosen = { ...empty, file: new File(['abc'], 'a.txt', { type: 'text/plain' }) };
    expect(multipartReady([text, chosen])).toBe(true);
    expect(multipartReady([{ ...text, name: ' ' }])).toBe(false);
    const form = buildFormData([text, chosen, { ...text, name: '' }]);
    expect(form.get('purpose')).toBe('vision');
    expect((form.get('file') as File).name).toBe('a.txt');
    expect(Array.from(form.keys())).toEqual(['purpose', 'file']);
  });
});
