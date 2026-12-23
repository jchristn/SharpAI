// Helpers that decide whether an HTTP response body should be shown as text or offered as a download.

const TEXT_TYPES = /^(text\/|application\/(json|[\w.+-]+\+json|x-ndjson|ndjson|xml|[\w.+-]+\+xml|javascript|ecmascript|x-www-form-urlencoded|yaml|x-yaml|toml|graphql|problem\+json|sql))/i;
const BINARY_TYPES = /^(image\/|audio\/|video\/|font\/|application\/(octet-stream|pdf|zip|gzip|x-gzip|x-tar|x-7z|vnd\.|msword|wasm|x-protobuf|protobuf))/i;

/** True for a textual content type, false for a known binary type, undefined when the type is missing or unknown. */
export function isTextContentType(contentType: string | null | undefined): boolean | undefined {
  const type = (contentType ?? '').split(';')[0].trim();
  if (!type) return undefined;
  if (TEXT_TYPES.test(type)) return true;
  if (BINARY_TYPES.test(type)) return false;
  return undefined;
}

/** True when the bytes are not valid UTF-8 or contain NUL characters, which text never does. */
export function looksBinary(bytes: Uint8Array): boolean {
  if (bytes.includes(0)) return true;
  try {
    new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    return false;
  } catch {
    return true;
  }
}

/** Decide whether a body is binary from its content type, falling back to sniffing the bytes. */
export function isBinaryBody(contentType: string | null | undefined, bytes: Uint8Array): boolean {
  const textual = isTextContentType(contentType);
  if (textual === true) return false;
  if (textual === false) return bytes.length > 0;
  return bytes.length > 0 && looksBinary(bytes);
}

/** The file name from a Content-Disposition header, if any. */
export function filenameFromDisposition(header: string | null | undefined): string | undefined {
  if (!header) return undefined;
  const encoded = /filename\*\s*=\s*(?:UTF-8|utf-8)''([^;]+)/.exec(header);
  if (encoded) {
    try { return decodeURIComponent(encoded[1].trim()); } catch { /* fall through to the plain form */ }
  }
  const plain = /filename\s*=\s*"([^"]*)"|filename\s*=\s*([^;]+)/.exec(header);
  const name = (plain?.[1] ?? plain?.[2] ?? '').trim();
  return name || undefined;
}

/** A download name for a response: Content-Disposition, else the last meaningful path segment. */
export function downloadName(url: string, disposition: string | null | undefined): string {
  const fromHeader = filenameFromDisposition(disposition);
  if (fromHeader) return fromHeader;
  let path = url;
  try { path = new URL(url).pathname; } catch { /* relative URL */ }
  const segments = path.split('?')[0].split('/').filter(segment => segment.length > 0).map(segment => { try { return decodeURIComponent(segment); } catch { return segment; } });
  const last = segments[segments.length - 1] ?? 'response';
  // /v1/files/{id}/content names the download after the file id.
  if (last === 'content' && segments.length > 1) return `${segments[segments.length - 2]}.bin`;
  return last;
}
