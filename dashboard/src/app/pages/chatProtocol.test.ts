import { describe, expect, it } from 'vitest';
import { defaultGeneration } from '../../api/library';
import type { Attachment } from './attachments';
import { needsContentParts, ollamaRequest, openAIRequest, parseOllamaEvent, parseOpenAIEvent } from './chatProtocol';
import type { ChatTurn } from './chatProtocol';

const image: Attachment = { id: '1', kind: 'image', name: 'red.png', size: 3, mimeType: 'image/png', dataUrl: 'data:image/png;base64,AAA' };

describe('chat protocol selection', () => {
  it('keeps Ollama for plain turns and switches to OpenAI content parts for attachments', () => {
    const plain: ChatTurn[] = [{ role: 'system', content: 'Be brief.' }, { role: 'user', content: 'Hi' }];
    expect(needsContentParts(plain)).toBe(false);
    expect(ollamaRequest('m', plain, defaultGeneration())).toMatchObject({ model: 'm', messages: plain, options: { temperature: 0.6, num_predict: 2048 }, stream: true });
    const withImage: ChatTurn[] = [...plain, { role: 'assistant', content: 'Hello' }, { role: 'user', content: 'What color?', attachments: [image] }];
    expect(needsContentParts(withImage)).toBe(true);
    const request = openAIRequest('m', withImage, { ...defaultGeneration(), TopP: 0.5, Seed: 7, Stop: ['END'], JsonOutput: true, StreamResponse: false });
    expect(request).toEqual({
      model: 'm',
      messages: [
        { role: 'system', content: 'Be brief.' }, { role: 'user', content: 'Hi' }, { role: 'assistant', content: 'Hello' },
        { role: 'user', content: [{ type: 'text', text: 'What color?' }, { type: 'image_url', image_url: { url: 'data:image/png;base64,AAA' } }] },
      ],
      temperature: 0.6, max_tokens: 2048, top_p: 0.5, seed: 7, stop: ['END'], response_format: { type: 'json_object' }, stream: false,
    });
  });

  it('normalizes OpenAI chunks, completions, and usage', () => {
    expect(parseOpenAIEvent({ choices: [{ index: 0, delta: { reasoning_content: 'hmm' }, finish_reason: null }] })).toMatchObject({ content: '', reasoning: 'hmm', done: false });
    expect(parseOpenAIEvent({ choices: [{ index: 0, delta: { content: 'Red' } }] })).toMatchObject({ content: 'Red', done: false });
    expect(parseOpenAIEvent({ choices: [{ index: 0, delta: {}, finish_reason: 'length' }] })).toMatchObject({ done: true, tokenLimit: true });
    expect(parseOpenAIEvent({ choices: [], usage: { prompt_tokens: 12, completion_tokens: 3 } })).toMatchObject({ input: 12, output: 3, done: false });
    expect(parseOpenAIEvent({ choices: [{ index: 0, message: { content: 'All', reasoning_content: 'why' }, finish_reason: 'stop' }], usage: { prompt_tokens: 1, completion_tokens: 2 } }))
      .toMatchObject({ content: 'All', reasoning: 'why', done: true, tokenLimit: false, input: 1, output: 2 });
    expect(parseOpenAIEvent({ error: { message: 'Model does not accept images.' } }).error).toBe('Model does not accept images.');
  });

  it('normalizes Ollama events including separate thinking', () => {
    expect(parseOllamaEvent({ message: { content: '', thinking: 'step' }, done: false })).toMatchObject({ content: '', reasoning: 'step', done: false });
    expect(parseOllamaEvent({ message: { content: 'x' }, done: true, done_reason: 'length', prompt_eval_count: 4, eval_count: 2, eval_duration: 2e9, first_token_duration: 5e6 }))
      .toMatchObject({ done: true, tokenLimit: true, input: 4, output: 2, generationSeconds: 2, firstTokenMs: 5 });
    expect(parseOllamaEvent({ error: 'Context limit exceeded' }).error).toBe('Context limit exceeded');
  });
});
