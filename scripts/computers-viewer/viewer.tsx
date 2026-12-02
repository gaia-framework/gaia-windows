import { createRoot } from 'react-dom/client';
import { useState } from 'react';
import { WorkspaceGuiClient } from '@gaia-framework/browser-sdk';
import { WorkspaceDesktop } from './workspace-desktop';

interface Reply {
  id: string;
  type: string;
  status?: number;
  headers?: Record<string, string>;
  chunk?: string;
  code?: number;
  data?: string;
}

const native = (globalThis as typeof globalThis & { chrome?: { webview?: { postMessage(raw: string): void } } });
let androidPort: MessagePort | undefined;
const send = (value: object) => {
  const raw = JSON.stringify(value);
  if (native.chrome?.webview) native.chrome.webview.postMessage(raw);
  else androidPort?.postMessage(raw);
};

const callbacks = new Map<string, (reply: Reply) => void>();
const realSocket = globalThis.WebSocket;

function receive(reply: Reply) {
  callbacks.get(reply.id)?.(reply);
}

class DesktopSocket {
  static readonly OPEN = 1;
  static readonly CONNECTING = 0;
  static readonly CLOSING = 2;
  static readonly CLOSED = 3;
  private readonly id = crypto.randomUUID();
  readyState = DesktopSocket.CONNECTING;
  onmessage?: (event: MessageEvent<string>) => void;
  onopen?: () => void;
  onclose?: (event: CloseEvent) => void;

  constructor() {
    callbacks.set(this.id, response => {
      if (response.type === 'open') {
        this.readyState = DesktopSocket.OPEN;
        this.onopen?.();
      } else if (response.type === 'socketMessage') {
        this.onmessage?.(new MessageEvent('message', { data: response.data }));
      } else {
        this.readyState = DesktopSocket.CLOSED;
        callbacks.delete(this.id);
        this.onclose?.(new CloseEvent('close', { code: response.code ?? 1006 }));
      }
    });
    send({ type: 'openSocket', id: this.id });
  }

  send(data: string) {
    if (this.readyState !== DesktopSocket.OPEN) throw new Error('Desktop socket is closed');
    send({ type: 'socketMessage', id: this.id, data });
  }

  close() {
    if (this.readyState >= DesktopSocket.CLOSING) return;
    this.readyState = DesktopSocket.CLOSING;
    send({ type: 'cancel', id: this.id });
  }
}

globalThis.WebSocket = new Proxy(realSocket, {
  construct(target, args) {
    return new URL(args[0]).hostname === 'gaia-desktop.invalid'
      ? new DesktopSocket()
      : Reflect.construct(target, args);
  }
});

const client = new WorkspaceGuiClient({
  request(path, init) {
    const id = crypto.randomUUID();
    return new Promise<Response>((resolve, reject) => {
      const signal = init.signal;
      if (signal?.aborted) { reject(signal.reason); return; }
      let controller: ReadableStreamDefaultController<Uint8Array>;
      let completePull: (() => void) | undefined;
      const finish = () => {
        signal?.removeEventListener('abort', abort);
        callbacks.delete(id);
        completePull?.();
      };
      const abort = () => {
        finish();
        send({ type: 'cancel', id });
        const error = new DOMException('Desktop request cancelled', 'AbortError');
        controller.error(error);
        reject(error);
      };
      const stream = new ReadableStream<Uint8Array>({
        start(value) { controller = value; },
        pull() {
          return new Promise<void>(complete => {
            completePull = complete;
            send({ type: 'pull', id });
          });
        },
        cancel() { finish(); send({ type: 'cancel', id }); },
      });
      callbacks.set(id, reply => {
        switch (reply.type) {
          case 'response':
            resolve(new Response(stream, { status: reply.status, headers: reply.headers }));
            break;
          case 'chunk':
            controller.enqueue(Uint8Array.from(atob(reply.chunk ?? ''), value => value.charCodeAt(0)));
            completePull?.();
            completePull = undefined;
            break;
          case 'end':
            finish();
            controller.close();
            break;
          default: {
            finish();
            const error = new Error('Desktop connection interrupted');
            controller.error(error);
            reject(error);
          }
        }
      });
      send({ type: 'request', id, path, method: init.method ?? 'GET', accept: new Headers(init.headers).get('Accept'), body: init.body });
      signal?.addEventListener('abort', abort, { once: true });
    });
  }
});

function Viewer({ workspaceId }: { workspaceId: string }) {
  const [expanded, setExpanded] = useState(false);
  return <WorkspaceDesktop workspaceId={workspaceId} client={client} expanded={expanded}
    onExpandedChange={setExpanded} previewOnOpen />;
}

const root = createRoot(document.getElementById('desktop')!);
Object.assign(globalThis, {
  gaiaReceiveDesktop: receive,
  gaiaOpenDesktop(workspaceId: string) { root.render(<Viewer key={workspaceId} workspaceId={workspaceId} />); },
  gaiaCloseDesktop() { root.unmount(); },
});
(native.chrome?.webview as unknown as EventTarget | undefined)?.addEventListener('message', event => {
  const detail = (event as MessageEvent<string>).data;
  receive(typeof detail === 'string' ? JSON.parse(detail) : detail);
});
if (native.chrome?.webview) {
  send({ type: 'ready' });
} else {
  window.addEventListener('message', event => {
    if (androidPort || event.data !== 'gaia-desktop' || event.ports.length !== 1) return;
    androidPort = event.ports[0];
    androidPort.onmessage = ({ data }) => receive(JSON.parse(data));
    send({ type: 'ready' });
  });
}
