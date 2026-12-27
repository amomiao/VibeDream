import { __resetIpcBridgeForTest, invokeHost, subscribeHostEvent } from '@/bridge/ipcBridge';
import { afterEach, describe, expect, it, vi } from 'vitest';

describe('ipcBridge (VD-012)', () => {
  afterEach(() => {
    __resetIpcBridgeForTest();
    vi.useRealTimers();
    (globalThis as Record<string, unknown>).window = undefined;
  });

  it('ignores malformed JSON messages without crashing and resolves valid responses', async () => {
    const holder: { fn?: (e: { data: unknown }) => void } = {};
    const posted: unknown[] = [];

    (globalThis as Record<string, unknown>).window = {
      chrome: {
        webview: {
          addEventListener: (_ev: string, fn: (e: { data: unknown }) => void) => {
            holder.fn = fn;
          },
          postMessage: (msg: unknown) => {
            posted.push(msg);
          },
        },
      },
    };

    const events: unknown[] = [];
    const unsub = subscribeHostEvent('testEvt', (p) => events.push(p));

    // Malformed JSON should be safely ignored
    expect(() => holder.fn?.({ data: '{invalid json' })).not.toThrow();

    // Valid event push still works afterward
    holder.fn?.({ data: JSON.stringify({ event: 'testEvt', payload: { ok: 1 } }) });
    expect(events).toEqual([{ ok: 1 }]);
    unsub();

    // Valid RPC call resolves cleanly
    const promise = invokeHost<{ pong: boolean }>('ping.test', { a: 1 }, { timeoutMs: 2000 });
    const req = posted[0] as { id: string; method: string };
    expect(req.method).toBe('ping.test');
    holder.fn?.({ data: JSON.stringify({ id: req.id, ok: true, result: { pong: true } }) });
    await expect(promise).resolves.toEqual({ pong: true });
  });

  it('rejects and cleans up pending requests on timeout', async () => {
    (globalThis as Record<string, unknown>).window = {
      chrome: {
        webview: {
          addEventListener: () => {},
          postMessage: () => {},
        },
      },
    };

    const promise = invokeHost('slow.method', {}, { timeoutMs: 40 });
    await expect(promise).rejects.toThrow(/IPC 调用超时/);
  });
});
