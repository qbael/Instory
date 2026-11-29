import assert from 'node:assert/strict';
import test from 'node:test';
import axios, { AxiosError } from 'axios';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router';
import { createServer } from 'vite';

test('same-origin configuration and cookie-session recovery', async () => {
  const server = await createServer({
    envDir: false,
    server: { middlewareMode: true },
    define: {
      'import.meta.env.VITE_API_URL': '""',
      'import.meta.env.VITE_SIGNALR_URL': '""',
      'import.meta.env.VITE_GOOGLE_CLIENT_ID': '""',
    },
  });
  const previousAdapter = axios.defaults.adapter;
  const previousWindow = globalThis.window;
  try {
    const constants = await server.ssrLoadModule('/src/utils/constants.ts');
    assert.equal(constants.API_URL, '/api');
    assert.equal(constants.SIGNALR_URL, '/hubs');
    assert.equal(constants.GOOGLE_CLIENT_ID, '');

    const { default: LoginPage } = await server.ssrLoadModule('/src/pages/Auth/LoginPage.tsx');
    const { store } = await server.ssrLoadModule('/src/store/index.ts');
    const loginHtml = renderToStaticMarkup(createElement(Provider, { store },
      createElement(MemoryRouter, null, createElement(LoginPage))));
    assert.match(loginHtml, /Đăng nhập Google chưa được cấu hình/);

    const { isOwnNewPost } = await server.ssrLoadModule('/src/hooks/useSignalR.tsx');
    assert.equal(isOwnNewPost({ actorId: 7 }, 7), true);
    assert.equal(isOwnNewPost({ actorId: 8 }, 7), false);
    assert.equal(isOwnNewPost(undefined, 7), false);
    assert.equal(isOwnNewPost({}, 7), false);
    assert.equal(isOwnNewPost(undefined, undefined), false);

    const { default: api } = await server.ssrLoadModule('/src/services/api.ts');
    assert.equal(api.defaults.withCredentials, true);
    let currentUrl = '/profile/alice';
    let redirects = 0;
    globalThis.window = { location: {
      get href() { return currentUrl; },
      set href(value) { currentUrl = value; redirects++; },
    } };
    let attempts = 0;
    let refreshes = 0;
    api.defaults.adapter = async (config) => {
      attempts++;
      if (!config._retry) {
        throw new AxiosError('Expired cookie', 'ERR_BAD_REQUEST', config, null, { status: 401 });
      }
      return { data: { id: 1 }, status: 200, headers: {}, config };
    };
    axios.defaults.adapter = async (config) => {
      refreshes++;
      assert.equal(config.url, '/api/v1/auth/refresh');
      assert.equal(config.withCredentials, true);
      return { data: {}, status: 200, headers: {}, config };
    };
    assert.equal((await api.get('v1/auth/me')).data.id, 1);
    assert.equal(attempts, 2);
    assert.equal(refreshes, 1);

    // A guest must be able to open the login page without a redirect/reload loop.
    currentUrl = '/login';
    axios.defaults.adapter = async (config) => {
      throw new AxiosError('No refresh cookie', 'ERR_BAD_REQUEST', config, null, { status: 400 });
    };
    await assert.rejects(api.get('v1/auth/me'));
    assert.equal(globalThis.window.location.href, '/login');
    assert.equal(redirects, 0);
  } finally {
    axios.defaults.adapter = previousAdapter;
    globalThis.window = previousWindow;
    await server.close();
  }
});

test('a cancelled call stops media granted after the permission prompt', async () => {
  const server = await createServer({ envDir: false, server: { middlewareMode: true } });
  try {
    const { AudioCall } = await server.ssrLoadModule('/src/features/calls/AudioCall.ts');
    const microphone = Promise.withResolvers();
    const navigatorProperty = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      value: { mediaDevices: { getUserMedia: () => microphone.promise } },
    });
    const originalPeer = globalThis.RTCPeerConnection;
    globalThis.RTCPeerConnection = class {};
    try {
      const invoke = test.mock.fn();
      const stop = test.mock.fn();
      const rendered = [];
      const call = new AudioCall({ state: 'Connected', invoke },
        2, (view, busy) => rendered.push({ view, busy }), assert.fail, {});
      const invitation = {
        callId: 'a-direct-call', chatId: 8, kind: 'direct', media: 'audio', callerId: 1,
        status: 'ringing', revision: 1, participants: [{ userId: 1, muted: false }],
      };

      call.receiveUpdate(invitation);
      const accept = call.accept();
      call.receiveUpdate({ ...invitation, status: 'ended', revision: 2, endReason: 'cancelled' });
      microphone.resolve({ getTracks: () => [{ stop }] });
      await accept;

      assert.equal(stop.mock.callCount(), 1);
      assert.equal(invoke.mock.callCount(), 0);
      assert.deepEqual(rendered.at(-1), { view: null, busy: false });
    } finally {
      if (originalPeer === undefined) delete globalThis.RTCPeerConnection;
      else globalThis.RTCPeerConnection = originalPeer;
      Object.defineProperty(globalThis, 'navigator', navigatorProperty);
    }
  } finally {
    await server.close();
  }
});

test('call updates keep mute fail-safe and release capture for a replacement session', async () => {
  const server = await createServer({ envDir: false, server: { middlewareMode: true } });
  const originalMedia = Object.getOwnPropertyDescriptor(navigator, 'mediaDevices');
  const originalPeer = globalThis.RTCPeerConnection;
  const originalStream = globalThis.MediaStream;
  const tracks = ['audio', 'video'].map(kind => ({
    kind, enabled: true, stopped: false,
    stop() { this.stopped = true; },
  }));
  class MockStream {
    constructor(items) { this.items = items; }
    getTracks() { return this.items; }
    getAudioTracks() { return this.items.filter(track => track.kind === 'audio'); }
    getVideoTracks() { return this.items.filter(track => track.kind === 'video'); }
  }

  try {
    const { AudioCall } = await server.ssrLoadModule('/src/features/calls/AudioCall.ts');
    globalThis.RTCPeerConnection = class {};
    globalThis.MediaStream = MockStream;
    Object.defineProperty(navigator, 'mediaDevices', {
      configurable: true, value: { getUserMedia: async () => new MockStream(tracks) },
    });
    let view;
    const initial = {
      callId: 'old', chatId: 8, kind: 'direct', media: 'video', callerId: 1, status: 'ringing',
      revision: 1, participants: [{ userId: 1, participationId: 'one', cameraOn: true, muted: false }],
    };
    const hub = {
      state: 'Connected',
      invoke: async method => {
        if (method === 'SetMuted') throw new Error('Signaling send failed');
        return initial;
      },
    };
    const call = new AudioCall(hub, 1, next => { view = next; }, () => {}, {});
    await call.startVideo(8, 2);
    call.local.session = { ...initial, status: 'active' };
    await call.toggleMute();
    assert.equal(tracks[0].enabled, false);

    call.receiveUpdate({ ...initial, callId: 'new', media: 'audio', callerId: 2, revision: 3 });
    call.receiveUpdate({ ...initial, status: 'ended', revision: 2, participants: [] });
    assert.equal(view.phase, 'incoming');
    assert.equal(view.media, 'audio');
    assert.ok(tracks.every(track => track.stopped));
    call.reset();
  } finally {
    if (originalMedia) Object.defineProperty(navigator, 'mediaDevices', originalMedia);
    else delete navigator.mediaDevices;
    if (originalPeer === undefined) delete globalThis.RTCPeerConnection;
    else globalThis.RTCPeerConnection = originalPeer;
    if (originalStream === undefined) delete globalThis.MediaStream;
    else globalThis.MediaStream = originalStream;
    await server.close();
  }
});
