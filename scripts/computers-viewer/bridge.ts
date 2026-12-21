interface DesktopWebView {
  addEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
  postMessage(message: string): void;
}

export function connectDesktopBridge(receive: (data: unknown) => void) {
  const host = globalThis as typeof globalThis & { chrome?: { webview?: DesktopWebView } };
  const webview = host.chrome?.webview;
  if (!webview || location.href !== 'https://gaia-desktop.local/index.html') {
    throw new Error('The desktop viewer requires its WebView2 host.');
  }

  const send = (value: object) => webview.postMessage(JSON.stringify(value));
  webview.addEventListener('message', event => receive(event.data));
  send({ type: 'ready' });
  return send;
}
