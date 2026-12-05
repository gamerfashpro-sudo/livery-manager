// Единственная точка связи с C#.
//
// Протокол:
//   JS → C#:  postMessage({ type, payload })              — команда без ответа
//             postMessage({ type, id, payload })          — запрос, ждём ответ
//   C# → JS:  { type: 'response', id, ok, payload?, error? } — ответ на запрос
//             { type: '<event>', payload }                 — событие (прогресс загрузки и т.п.)
//
// Если window.chrome.webview нет (открыто в обычном браузере) — работаем на моках.

import type { OutMessage, RequestMap } from './types';
import { mockRequest, mockSend, setMockEmitter } from './mock';

interface InMessage {
  type: string;
  id?: string;
  ok?: boolean;
  payload?: unknown;
  error?: string;
}

interface WebView {
  postMessage(msg: unknown): void;
  addEventListener(type: 'message', fn: (e: { data: unknown }) => void): void;
}

const webview: WebView | undefined = (window as unknown as { chrome?: { webview?: WebView } })
  .chrome?.webview;

export const isMock = !webview;

const REQUEST_TIMEOUT_MS = 30_000;
const pending = new Map<string, { resolve: (v: unknown) => void; reject: (e: Error) => void }>();
const listeners = new Set<(m: InMessage) => void>();

if (webview) {
  webview.addEventListener('message', (e) => {
    let msg: InMessage;
    try {
      msg = (typeof e.data === 'string' ? JSON.parse(e.data) : e.data) as InMessage;
    } catch {
      console.warn('[bridge] не удалось разобрать сообщение', e.data);
      return;
    }
    if (msg.type === 'response' && msg.id) {
      const p = pending.get(msg.id);
      if (!p) return;
      pending.delete(msg.id);
      if (msg.ok) p.resolve(msg.payload);
      else p.reject(new Error(msg.error ?? 'Unknown error'));
      return;
    }
    listeners.forEach((fn) => fn(msg));
  });
}

// В мок-режиме события «от C#» генерирует mock.ts
if (!webview) setMockEmitter((m) => listeners.forEach((fn) => fn(m as InMessage)));

let seq = 0;

/** Команда без ответа. */
export function send(msg: OutMessage): void {
  if (webview) webview.postMessage(msg);
  else mockSend(msg);
}

/** Запрос с ответом. */
export function request<K extends keyof RequestMap>(
  type: K,
  payload: RequestMap[K][0],
  opts?: { timeoutMs?: number }, // 0 — без ограничения (например, пока открыто окно входа)
): Promise<RequestMap[K][1]> {
  if (!webview) return mockRequest(type, payload);

  const id = `${Date.now().toString(36)}-${++seq}`;
  return new Promise((resolve, reject) => {
    const limit = opts?.timeoutMs ?? REQUEST_TIMEOUT_MS;
    const timer = limit > 0 ? window.setTimeout(() => {
      pending.delete(id);
      reject(new Error(`Timeout: ${type}`));
    }, limit) : 0;
    pending.set(id, {
      resolve: (v) => { clearTimeout(timer); resolve(v as RequestMap[K][1]); },
      reject: (e) => { clearTimeout(timer); reject(e); },
    });
    webview.postMessage({ type, id, payload });
  });
}

/** Подписка на события от C#. Возвращает функцию отписки. */
export function on(fn: (m: InMessage) => void): () => void {
  listeners.add(fn);
  return () => listeners.delete(fn);
}
