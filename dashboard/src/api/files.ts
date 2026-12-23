// Types and helpers for the OpenAI-compatible Files API (/v1/files*).

/** One stored file, as returned by POST /v1/files and GET /v1/files/{id}. */
export interface FileObject {
  id: string;
  object: 'file';
  bytes: number;
  /** Unix time in seconds. */
  created_at: number;
  filename: string;
  purpose: string;
  status?: string;
  expires_at?: number | null;
}

/** GET /v1/files response envelope. */
export interface FileList {
  object: 'list';
  data: FileObject[];
  first_id?: string | null;
  last_id?: string | null;
  has_more?: boolean;
}

export interface FileListQuery {
  purpose?: string;
  limit?: number;
  order?: 'asc' | 'desc';
  after?: string;
}

/** DELETE /v1/files/{id} response. */
export interface FileDeleted {
  id: string;
  object: 'file';
  deleted: boolean;
}

export interface UploadProgress {
  loaded: number;
  total: number;
}

export interface UploadFileOptions {
  onProgress?: (progress: UploadProgress) => void;
  signal?: AbortSignal;
}

/** Bytes downloaded from GET /v1/files/{id}/content. */
export interface DownloadedFile {
  blob: Blob;
  contentType: string;
}

/** Purposes offered by the upload form. The server accepts any non-empty purpose string. */
export const FILE_PURPOSES: string[] = ['user_data', 'vision', 'assistants', 'batch'];
export const DEFAULT_FILE_PURPOSE = 'user_data';

/** Translation key for a Files API failure status, or undefined to show the server's own message. */
export function fileErrorKey(status: number): string | undefined {
  if (status === 0) return 'files.errors.network';
  if (status === 401) return 'files.errors.unauthorized';
  if (status === 403) return 'files.errors.forbidden';
  if (status === 404) return 'files.errors.notFound';
  if (status === 413) return 'files.errors.tooLarge';
  return undefined;
}

/** Save a blob through a temporary object URL and an anchor carrying the original file name. */
export function saveBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = filename;
  anchor.rel = 'noopener';
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}
