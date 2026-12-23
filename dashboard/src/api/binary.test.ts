import { describe, expect, it } from 'vitest';
import { downloadName, filenameFromDisposition, isBinaryBody, isTextContentType, looksBinary } from './binary';

describe('binary response detection', () => {
  it('classifies content types', () => {
    expect(isTextContentType('application/json; charset=utf-8')).toBe(true);
    expect(isTextContentType('text/event-stream')).toBe(true);
    expect(isTextContentType('application/problem+json')).toBe(true);
    expect(isTextContentType('image/png')).toBe(false);
    expect(isTextContentType('application/octet-stream')).toBe(false);
    expect(isTextContentType('application/x-unknown')).toBeUndefined();
    expect(isTextContentType(null)).toBeUndefined();
  });

  it('sniffs bytes when the type is missing or unknown', () => {
    const text = new TextEncoder().encode('hello 🌍');
    const png = Uint8Array.of(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00);
    expect(looksBinary(text)).toBe(false);
    expect(looksBinary(png)).toBe(true);
    expect(looksBinary(Uint8Array.of(0xff, 0xfe, 0x41))).toBe(true);
    expect(isBinaryBody(undefined, text)).toBe(false);
    expect(isBinaryBody(undefined, png)).toBe(true);
    expect(isBinaryBody('application/json', png)).toBe(false);
    expect(isBinaryBody('image/png', png)).toBe(true);
    expect(isBinaryBody('image/png', new Uint8Array())).toBe(false);
  });

  it('names downloads from Content-Disposition or the path', () => {
    expect(filenameFromDisposition('attachment; filename="red.png"')).toBe('red.png');
    expect(filenameFromDisposition("attachment; filename*=UTF-8''r%C3%A9sum%C3%A9.txt")).toBe('résumé.txt');
    expect(filenameFromDisposition('attachment; filename=plain.bin')).toBe('plain.bin');
    expect(filenameFromDisposition(null)).toBeUndefined();
    expect(downloadName('http://localhost/v1/files/file-abc/content', null)).toBe('file-abc.bin');
    expect(downloadName('http://localhost/v1/files/file-abc/content', 'attachment; filename="a.png"')).toBe('a.png');
    expect(downloadName('http://localhost/images/logo.svg?x=1', undefined)).toBe('logo.svg');
  });
});
