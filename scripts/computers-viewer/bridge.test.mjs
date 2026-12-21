import assert from 'node:assert/strict';
import { test } from 'node:test';
import { connectDesktopBridge } from './bridge.ts';

const viewerUrl = 'https://gaia-desktop.local/index.html';

function host(t, url = viewerUrl) {
  const sent = [];
  const webview = new EventTarget();
  webview.postMessage = raw => sent.push(JSON.parse(raw));
  globalThis.chrome = { webview };
  globalThis.location = new URL(url);
  t.after(() => {
    delete globalThis.chrome;
    delete globalThis.location;
  });
  return { webview, sent };
}

test('only WebView2 receives ready and subsequent requests', t => {
  const { webview, sent } = host(t);
  const replies = [];
  const send = connectDesktopBridge(data => replies.push(data));
  assert.deepEqual(sent, [{ type: 'ready' }]);

  const request = { type: 'openSocket', id: 'desktop' };
  send(request);
  assert.deepEqual(sent[1], request);

  const reply = { type: 'open', id: request.id };
  webview.dispatchEvent(new MessageEvent('message', { data: JSON.stringify(reply) }));
  webview.dispatchEvent(new MessageEvent('message', { data: reply }));
  assert.deepEqual(replies, [JSON.stringify(reply), reply]);
});

test('a missing WebView2 host stops initialization', t => {
  host(t);
  delete globalThis.chrome;
  assert.throws(() => connectDesktopBridge(assert.fail), /requires its WebView2 host/);
});

test('another page on the virtual host cannot start the viewer', t => {
  const { sent } = host(t, 'https://gaia-desktop.local/other.html');
  assert.throws(() => connectDesktopBridge(assert.fail), /requires its WebView2 host/);
  assert.deepEqual(sent, []);
});
