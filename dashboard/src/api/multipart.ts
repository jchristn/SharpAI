// Multipart/form-data helpers for the API Explorer: the editable field model, FormData construction, and the
// equivalent curl command.

export type MultipartFieldKind = 'text' | 'file';

/** One editable multipart field. File fields hold the chosen File in memory only. */
export interface MultipartField {
  id: string;
  name: string;
  kind: MultipartFieldKind;
  value: string;
  file: File | null;
}

/** A catalog default for a multipart operation's fields. */
export interface MultipartFieldTemplate {
  name: string;
  kind: MultipartFieldKind;
  value?: string;
}

let sequence = 0;
export function multipartField(template: MultipartFieldTemplate): MultipartField {
  sequence += 1;
  return { id: `field-${sequence}`, name: template.name, kind: template.kind, value: template.value ?? '', file: null };
}

/** Every field is named and every file field has a file. */
export function multipartReady(fields: MultipartField[]): boolean {
  return fields.every(field => field.name.trim().length > 0 && (field.kind === 'text' || field.file !== null));
}

/** Build the request body. Content-Type is left to the browser so it includes the boundary. */
export function buildFormData(fields: MultipartField[]): FormData {
  const form = new FormData();
  for (const field of fields) {
    const name = field.name.trim();
    if (!name) continue;
    if (field.kind === 'file') { if (field.file) form.append(name, field.file, field.file.name); }
    else form.append(name, field.value);
  }
  return form;
}

/** Quote a value for a POSIX shell. */
export function shellQuote(text: string): string {
  return "'" + text.replaceAll("'", "'\"'\"'") + "'";
}

/**
 * The curl command for a multipart request. Text values use --form-string so curl never interprets a
 * leading @ or <; file fields use -F name=@"path" with the chosen file name as the path.
 */
export function multipartCurl(method: string, url: string, fields: MultipartField[]): string {
  const parts = [`curl -X ${method} ${shellQuote(url)} -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN"`];
  for (const field of fields) {
    const name = field.name.trim();
    if (!name) continue;
    if (field.kind === 'file') {
      const path = (field.file?.name ?? 'path/to/file').replaceAll('\\', '\\\\').replaceAll('"', '\\"');
      parts.push(`-F ${shellQuote(`${name}=@"${path}"`)}`);
    } else {
      parts.push(`--form-string ${shellQuote(`${name}=${field.value}`)}`);
    }
  }
  return parts.join(' ');
}
