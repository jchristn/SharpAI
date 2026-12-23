import { describe, expect, it } from 'vitest';
import { formatBytes } from '../../i18n/format';
import { AttachmentError, MAX_IMAGE_BYTES, attachmentGate, audioFormat, capabilitiesOf, classifyFile, fileReference, inlineText, readAttachment, toContentParts } from './attachments';
import type { Attachment } from './attachments';

const vision = { vision: true, audio: false };
const none = { vision: false, audio: false };
const size = (bytes: number): string => formatBytes(bytes, 'en-US');

describe('attachment classification and gating', () => {
  it('classifies images, audio, and text-like files', () => {
    expect(classifyFile('red.png', 'image/png')).toBe('image');
    expect(classifyFile('photo.JPG', '')).toBe('image');
    expect(classifyFile('icon.svg', 'image/svg+xml')).toBe('text');
    expect(classifyFile('clip.wav', 'audio/wav')).toBe('audio');
    expect(classifyFile('song.mp3', '')).toBe('audio');
    expect(classifyFile('notes.md', '')).toBe('text');
    expect(classifyFile('data.csv', 'text/csv')).toBe('text');
    expect(classifyFile('main.rs', '')).toBe('text');
    expect(classifyFile('Dockerfile', '')).toBe('text');
    expect(classifyFile('archive.zip', 'application/zip')).toBeNull();
    expect(classifyFile('clip.ogg', 'audio/ogg')).toBeNull();
    expect(audioFormat('a.flac', 'audio/x-flac')).toBe('flac');
    expect(audioFormat('a.bin', 'audio/mpeg')).toBe('mp3');
  });

  it('reads Ollama capability arrays and gates by vision and audio', () => {
    expect(capabilitiesOf(['completion', 'vision'])).toEqual({ vision: true, audio: false });
    expect(capabilitiesOf(['completion', 'audio', 'thinking'])).toEqual({ vision: false, audio: true });
    expect(capabilitiesOf({ completions: true })).toEqual(none);
    expect(capabilitiesOf(undefined)).toEqual(none);
    expect(attachmentGate('image', vision)).toEqual({ allowed: true });
    expect(attachmentGate('image', none)).toEqual({ allowed: false, reasonKey: 'chat.imageDisabled' });
    expect(attachmentGate('audio', vision)).toEqual({ allowed: false, reasonKey: 'chat.audioDisabled' });
    expect(attachmentGate('text', none).allowed).toBe(true);
    expect(attachmentGate('file', none, 'image').allowed).toBe(false);
    expect(attachmentGate('file', none, 'text').allowed).toBe(true);
    expect(attachmentGate('file', vision, undefined)).toEqual({ allowed: false, reasonKey: 'chat.pickUnsupported' });
  });
});

describe('attachment content parts', () => {
  it('converts each kind to its OpenAI content part', () => {
    const attachments: Attachment[] = [
      { id: '1', kind: 'image', name: 'red.png', size: 3, mimeType: 'image/png', dataUrl: 'data:image/png;base64,AAA' },
      { id: '2', kind: 'audio', name: 'a.wav', size: 3, mimeType: 'audio/wav', data: 'UklG', format: 'wav' },
      { id: '3', kind: 'text', name: 'notes.md', size: 5, mimeType: 'text/markdown', text: '# Hi\n' },
      fileReference('file-123', 'blue.png', 10),
    ];
    expect(toContentParts('Describe these', attachments)).toEqual([
      { type: 'text', text: 'Describe these' },
      { type: 'image_url', image_url: { url: 'data:image/png;base64,AAA' } },
      { type: 'input_audio', input_audio: { data: 'UklG', format: 'wav' } },
      { type: 'text', text: 'notes.md:\n```\n# Hi\n```' },
      { type: 'file', file: { file_id: 'file-123' } },
    ]);
    expect(toContentParts('  ', [attachments[0]])).toEqual([{ type: 'image_url', image_url: { url: 'data:image/png;base64,AAA' } }]);
  });

  it('uses a fence longer than any backtick run in inlined text', () => {
    expect(inlineText('a.md', 'x ```` y')).toBe('a.md:\n`````\nx ```` y\n`````');
  });

  it('reads files into attachments and reports friendly errors', async () => {
    const image = await readAttachment(new File([Uint8Array.of(1, 2, 3)], 'red.png', { type: 'image/png' }), vision, size);
    expect(image.kind).toBe('image');
    expect(image.dataUrl).toMatch(/^data:image\/png;base64,/);
    const audio = await readAttachment(new File([Uint8Array.of(82, 73, 70, 70)], 'clip.wav', { type: 'audio/wav' }), { vision: false, audio: true }, size);
    expect(audio).toMatchObject({ kind: 'audio', data: 'UklGRg==', format: 'wav' });
    const text = await readAttachment(new File(['a,b\n1,2\n'], 'data.csv', { type: 'text/csv' }), none, size);
    expect(text.text).toBe('a,b\n1,2\n');

    await expect(readAttachment(new File(['x'], 'red.png', { type: 'image/png' }), none, size)).rejects.toMatchObject({ key: 'chat.imageDisabled' });
    await expect(readAttachment(new File(['x'], 'a.zip', { type: 'application/zip' }), vision, size)).rejects.toMatchObject({ key: 'chat.unsupported', values: { name: 'a.zip' } });
    await expect(readAttachment(new File([Uint8Array.of(0x61, 0, 0x62)], 'bad.txt', { type: 'text/plain' }), none, size)).rejects.toMatchObject({ key: 'chat.notText' });
    const large = new File(['x'], 'big.png', { type: 'image/png' });
    Object.defineProperty(large, 'size', { value: MAX_IMAGE_BYTES + 1 });
    const failure = await readAttachment(large, vision, size).catch((error: unknown) => error);
    expect(failure).toBeInstanceOf(AttachmentError);
    expect((failure as AttachmentError).values).toEqual({ name: 'big.png', limit: '10 MB' });
  });
});
