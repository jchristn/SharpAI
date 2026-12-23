import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiClient, ApiError } from '../../api/ApiClient';
import type { FileObject } from '../../api/files';
import { ApiContext } from '../ApiProvider';
import { FilesView } from './FilesView';

const red: FileObject = { id: 'file-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', object: 'file', bytes: 1536, created_at: 1798000000, filename: 'red.png', purpose: 'vision', status: 'processed' };

afterEach(() => vi.restoreAllMocks());
function mount(api: ApiClient): void { render(<ApiContext.Provider value={api}><FilesView /></ApiContext.Provider>); }

describe('Files page', () => {
  it('lists files with readable sizes and filters by purpose', async () => {
    const api = new ApiClient('');
    const list = vi.spyOn(api, 'listFiles').mockResolvedValue({ object: 'list', data: [red], has_more: false });
    mount(api);
    expect(await screen.findByText('red.png')).toBeInTheDocument();
    expect(screen.getByText('1.5 KB')).toBeInTheDocument();
    expect(list).toHaveBeenLastCalledWith({ purpose: undefined, limit: 100, order: 'desc' });
    fireEvent.change(screen.getByRole('combobox', { name: 'Filter by purpose' }), { target: { value: 'batch' } });
    await waitFor(() => expect(list).toHaveBeenLastCalledWith({ purpose: 'batch', limit: 100, order: 'desc' }));
  });

  it('shows an empty state, uploads with the chosen purpose, and explains a 413', async () => {
    const api = new ApiClient('');
    vi.spyOn(api, 'listFiles').mockResolvedValueOnce({ object: 'list', data: [] }).mockResolvedValue({ object: 'list', data: [red] });
    const upload = vi.spyOn(api, 'uploadFile')
      .mockImplementationOnce(async (_file, _name, _purpose, options) => { options?.onProgress?.({ loaded: 1, total: 2 }); return red; })
      .mockRejectedValueOnce(new ApiError(413, 'Request body too large.', null));
    mount(api);
    expect(await screen.findByText('No files have been uploaded yet.')).toBeInTheDocument();
    fireEvent.change(screen.getByRole('combobox', { name: 'Purpose' }), { target: { value: 'vision' } });
    const input = screen.getByLabelText('Choose files', { selector: 'input' });
    fireEvent.change(input, { target: { files: [new File(['x'], 'red.png', { type: 'image/png' }), new File(['y'], 'huge.bin')] } });
    await waitFor(() => expect(upload).toHaveBeenCalledTimes(2));
    expect(upload.mock.calls[0][2]).toBe('vision');
    expect(await screen.findByText('Uploaded red.png')).toBeInTheDocument();
    expect(screen.getByText("Could not upload huge.bin: The file is larger than the server's upload limit.")).toBeInTheDocument();
    expect(await screen.findByText('red.png')).toBeInTheDocument();
  });

  it('requires a custom purpose when Other is chosen', async () => {
    const api = new ApiClient('');
    vi.spyOn(api, 'listFiles').mockResolvedValue({ object: 'list', data: [] });
    const upload = vi.spyOn(api, 'uploadFile');
    mount(api);
    fireEvent.change(screen.getByRole('combobox', { name: 'Purpose' }), { target: { value: '__other__' } });
    fireEvent.change(screen.getByLabelText('Choose files', { selector: 'input' }), { target: { files: [new File(['x'], 'a.txt')] } });
    expect(await screen.findByText('Choose a purpose before uploading.')).toBeInTheDocument();
    expect(upload).not.toHaveBeenCalled();
  });

  it('deletes after confirmation, reports 403, and pages with has_more', async () => {
    const api = new ApiClient('');
    const blue: FileObject = { ...red, id: 'file-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', filename: 'blue.png' };
    const list = vi.spyOn(api, 'listFiles').mockResolvedValueOnce({ object: 'list', data: [red], has_more: true }).mockResolvedValueOnce({ object: 'list', data: [blue], has_more: false });
    const remove = vi.spyOn(api, 'deleteFile').mockRejectedValueOnce(new ApiError(403, 'Forbidden', null)).mockResolvedValueOnce({ id: red.id, object: 'file', deleted: true });
    mount(api);
    fireEvent.click(await screen.findByRole('button', { name: 'Load more' }));
    expect(await screen.findByText('blue.png')).toBeInTheDocument();
    expect(list).toHaveBeenLastCalledWith({ purpose: undefined, limit: 100, order: 'desc', after: red.id });
    fireEvent.click(screen.getByRole('button', { name: 'Delete red.png' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));
    expect(await screen.findByText('Could not delete red.png: Your account does not have permission for this action.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Delete red.png' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));
    await waitFor(() => expect(screen.queryByText('red.png')).toBeNull());
    expect(remove).toHaveBeenCalledWith(red.id);
  });
});
