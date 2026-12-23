import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ExecuteResult } from '../../api/ApiClient';
import { ApiExplorerResponse } from './ApiExplorerResponse';

const result: ExecuteResult = {
  status: 200, statusText: 'OK', ok: true,
  body: { models: [{ name: 'a' }, { name: 'b' }] },
  text: '{"models":[{"name":"a"},{"name":"b"}]}',
  headers: [{ name: 'content-type', value: 'application/json' }, { name: 'x-sharpai-request', value: 'req-1' }],
  durationMs: 42.4, firstByteMs: 30, sizeBytes: 38, receivedAt: '2026-12-22T18:00:00.000Z',
  url: 'http://localhost:8000/api/tags', method: 'GET',
};

afterEach(() => { vi.restoreAllMocks(); });
describe('API Explorer response', () => {
  it('shows status metadata and copies whichever tab is active', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { configurable: true, get: () => ({ writeText }) });
    render(<ApiExplorerResponse result={result} />);
    expect(screen.getByText('200')).toBeInTheDocument();
    expect(screen.getByText('OK')).toBeInTheDocument();
    expect(screen.getByText('42 ms')).toBeInTheDocument();
    expect(screen.getByText('38 B')).toBeInTheDocument();
    expect(screen.getAllByText('application/json').length).toBeGreaterThan(0);
    expect(screen.getByText('req-1')).toBeInTheDocument();
    expect(screen.getByText('Items').nextSibling?.textContent).toBe('2');

    fireEvent.click(screen.getByRole('button', { name: 'Copy response' }));
    await waitFor(() => expect(writeText).toHaveBeenCalledWith(JSON.stringify(result.body, null, 2)));

    fireEvent.click(screen.getByRole('tab', { name: /Headers/ }));
    expect(screen.getByRole('tab', { name: /Headers/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('cell', { name: 'req-1' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Copy headers' }));
    await waitFor(() => expect(writeText).toHaveBeenCalledWith('content-type: application/json\nx-sharpai-request: req-1'));
  });

  it('explains an empty body and missing headers', () => {
    render(<ApiExplorerResponse result={{ ...result, status: 204, statusText: '', body: null, text: '', headers: [], sizeBytes: 0 }} />);
    expect(screen.getByText('The response has no body.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('tab', { name: /Headers/ }));
    expect(screen.getByText(/Access-Control-Expose-Headers/)).toBeInTheDocument();
  });

  it('summarizes binary bodies and offers a download instead of text', () => {
    const create = vi.fn().mockReturnValue('blob:x');
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: create });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const blob = new Blob([Uint8Array.of(0x89, 0x50, 0, 1)], { type: 'image/png' });
    render(<ApiExplorerResponse result={{ ...result, body: null, text: '', sizeBytes: 4, binary: true, blob, filename: 'file-1.bin', headers: [{ name: 'content-type', value: 'image/png' }] }} />);
    expect(screen.getByText('Binary response of 4 B (image/png). It is not shown as text.')).toBeInTheDocument();
    expect(screen.queryByText('Lines')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Copy response' })).toBeNull();
    expect(document.querySelector('pre')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Download response' }));
    expect(create).toHaveBeenCalledWith(blob);
    expect(click).toHaveBeenCalled();
    fireEvent.click(screen.getByRole('tab', { name: /Headers/ }));
    expect(screen.getByRole('button', { name: 'Copy headers' })).toBeInTheDocument();
  });
});
