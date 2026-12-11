export async function createPeer(receiver, configuration, label, relayOnly = false) {
  if (relayOnly) {
    const response = await fetch('/turn/credentials', { cache: 'no-store' });
    if (!response.ok) throw new Error('TURN credentials unavailable');
    configuration = { iceTransportPolicy: 'relay', iceServers: [await response.json()] };
  }
  const peer = new RTCPeerConnection(configuration);
  let channel;
  let disposed = false;
  const emit = (kind, data = '') => {
    if (!disposed) receiver.invokeMethodAsync('OnBrowserEvent', kind, typeof data === 'string' ? data : JSON.stringify(data)).catch(() => {});
  };
  const snapshot = () => ({ connection: peer.connectionState, ice: peer.iceConnectionState, gathering: peer.iceGatheringState, signaling: peer.signalingState, channel: channel?.readyState || 'absent', localSdp: peer.localDescription?.sdp || '' });
  const bind = value => {
    channel = value;
    let fragments = [], size = 0;
    for (const kind of ['open', 'close', 'error']) channel.addEventListener(kind, () => emit(`channel-${kind}`, snapshot()));
    channel.addEventListener('message', ({data}) => {
      if (typeof data !== 'string') return;
      if (data.startsWith('~') || data.startsWith('!')) {
        size += data.length - 1;
        if (size > 16000000 || data.length > 12001) { channel.close(); return; }
        fragments.push(data.slice(1));
        if (data[0] === '~') return;
        data = fragments.join('');
      }
      fragments = []; size = 0;
      emit('message', data);
    });
  };
  for (const kind of ['connectionstatechange', 'iceconnectionstatechange', 'icegatheringstatechange', 'signalingstatechange']) peer.addEventListener(kind, () => emit(kind, snapshot()));
  peer.addEventListener('icecandidateerror', event => emit('stun-error', { code: event.errorCode }));
  peer.addEventListener('datachannel', event => {
    if (channel || event.channel.label !== label) event.channel.close();
    else bind(event.channel);
  });
  return {
    async offer() {
      bind(peer.createDataChannel(label, { ordered: true }));
      await peer.setLocalDescription(await peer.createOffer());
      return snapshot();
    },
    async answer(description) {
      await peer.setRemoteDescription(description);
      await peer.setLocalDescription(await peer.createAnswer());
      return snapshot();
    },
    async accept(description) { await peer.setRemoteDescription(description); return snapshot(); },
    description() { return { type: peer.localDescription.type, sdp: peer.localDescription.sdp }; },
    send(payload) {
      if (payload.length <= 12000) { channel.send(payload); return; }
      for (let i=0; i<payload.length; i+=12000) {
        channel.send((i+12000<payload.length ? '~' : '!') + payload.slice(i,i+12000));
      }
    },
    bufferedAmount() { return channel?.bufferedAmount || 0; },
    dispose() { disposed = true; channel?.close(); peer.close(); }
  };
}

export function watchLocation(receiver) {
  const changed = () => receiver.invokeMethodAsync('OnLocationChanged', location.href).catch(() => {});
  const wake = () => { receiver.invokeMethodAsync(document.hidden ? 'OnBackground' : 'OnWake').catch(() => {}); };
  window.addEventListener('hashchange', changed);
  document.addEventListener('visibilitychange', wake);
  return { dispose() {
    window.removeEventListener('hashchange', changed);
    document.removeEventListener('visibilitychange', wake);
  }};
}

export function clearFragment() { history.replaceState(null, '', location.pathname + location.search); }
export function copy(text) { return navigator.clipboard.writeText(text); }
export function select(element) { element.focus(); element.select(); }
export function scrollToEnd(element) { element.scrollTop = element.scrollHeight; }
export function supported() { return Boolean(globalThis.RTCPeerConnection && globalThis.isSecureContext); }

export function watchInput(receiver) {
  let gamepad = false;
  const selectDevice = next => {
    if (gamepad === next) return;
    gamepad = next;
    receiver.invokeMethodAsync('OnInputChanged', next).catch(() => {});
  };
  const pointer = () => selectDevice(false);
  const events = ['keydown', 'pointerdown', 'pointermove'];
  for (const event of events) window.addEventListener(event, pointer);
  const poll = setInterval(() => {
    if (document.hidden) return;
    for (const pad of navigator.getGamepads?.() ?? []) {
      if (pad && (pad.buttons.some(button => button.pressed) || pad.axes.some(axis => Math.abs(axis) > 0.2))) {
        selectDevice(true);
        break;
      }
    }
  }, 120);
  return { dispose() {
    clearInterval(poll);
    for (const event of events) window.removeEventListener(event, pointer);
  }};
}

export function checkpoint(action, value) {
  const key = 'dawntoll:' + new URL('.', document.baseURI).pathname + ':crew';
  if (action === 'read') return sessionStorage.getItem(key);
  if (action === 'write') sessionStorage.setItem(key, value);
  if (action === 'clear') sessionStorage.removeItem(key);
}
export { listWorlds, readWorld, saveWorld } from './worlds.js';
export { useResourceServer } from './graphics/materials/library.js';
