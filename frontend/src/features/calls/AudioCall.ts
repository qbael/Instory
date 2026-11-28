import { HubConnectionState, type HubConnection } from '@microsoft/signalr';

const cameraConstraints: MediaTrackConstraints = { width: { ideal: 640 }, height: { ideal: 480 } };

export interface CallSnapshot {
  callId: string;
  chatId: number;
  kind: 'direct' | 'group';
  media: 'audio' | 'video';
  callerId: number;
  status: 'ringing' | 'active' | 'ended';
  endReason: string | null;
  ringExpiresAt?: string | null;
  revision: number;
  participants: Participant[];
}

interface Participant {
  userId: number;
  muted: boolean;
  participationId: string;
  reconnecting: boolean;
  cameraOn: boolean;
}

type Signal = {
  callId: string;
  chatId: number;
  revision: number;
  senderId: number;
  senderParticipationId: string;
  targetParticipationId: string;
} & (
  | { kind: 'offer' | 'answer'; payload: RTCSessionDescriptionInit }
  | { kind: 'ice'; payload: RTCIceCandidateInit }
  | { kind: 'restart'; payload: Record<string, never> }
);

interface ParticipantView extends Participant {
  connected: boolean;
  failed: boolean;
  remoteAudio?: MediaStream;
  remoteVideo?: MediaStream;
}

export interface CallView {
  phase: 'preparing' | 'incoming' | 'ringing' | 'connecting' | 'connected' | 'reconnecting';
  kind: 'direct' | 'group';
  media: 'audio' | 'video';
  chatId: number;
  callId?: string;
  peerId?: number;
  connectedAt?: number;
  ringExpiresAt?: string | null;
  localVideo?: MediaStream;
  cameraBusy?: boolean;
  cameraUnavailable?: boolean;
  muted: boolean;
  participants: ParticipantView[];
}

interface Peer {
  participant: Participant;
  connection: RTCPeerConnection;
  videoSender?: RTCRtpSender;
  offerer: boolean;
  candidates: RTCIceCandidateInit[];
  signals: Promise<void>;
  timeout?: ReturnType<typeof setTimeout>;
  remoteAudio?: MediaStream;
  remoteVideo?: MediaStream;
  failed: boolean;
  wasConnected?: boolean;
  recovering?: boolean;
}

interface LocalCall {
  chatId: number;
  peerId?: number;
  media: CallSnapshot['media'];
  connectedAt?: number;
  localVideo?: MediaStream;
  cameraBusy?: boolean;
  cameraUnavailable?: boolean;
  stream: MediaStream;
  cameraRetry?: ReturnType<typeof setTimeout>;
  expectedCallId?: string;
  resumeKey?: string;
  reconnectTimeout?: ReturnType<typeof setTimeout>;
  resumeAttempt?: number;
  session?: CallSnapshot;
  participationId?: string;
  peers: Map<number, Peer>;
  earlySignals: Signal[];
  muted: boolean;
  mutePending?: boolean;
  muteRetry?: ReturnType<typeof setTimeout>;
}

type Signaling = Pick<HubConnection, 'state' | 'invoke'>;

export class AudioCall {
  private incoming?: CallSnapshot;
  private preparing?: Pick<CallView, 'chatId' | 'peerId' | 'kind' | 'media'>;
  private local?: LocalCall;
  private pending = false;
  private generation = 0;
  private iceServers?: { expiresAt: number; request: Promise<RTCIceServer[]> };
  private readonly revisions = new Map<number, number>();

  private readonly hub: Signaling;
  private readonly userId: number;
  private readonly render: (view: CallView | null, busy: boolean) => void;
  private readonly report: (message: string) => void;
  private readonly rtcConfig: RTCConfiguration;
  private readonly publishGroup: (chatId: number, call: CallSnapshot | null) => void;

  constructor(
    hub: Signaling,
    userId: number,
    render: (view: CallView | null, busy: boolean) => void,
    report: (message: string) => void,
    rtcConfig: RTCConfiguration,
    publishGroup: (chatId: number, call: CallSnapshot | null) => void = () => {},
  ) {
    this.hub = hub;
    this.userId = userId;
    this.render = render;
    this.report = report;
    this.rtcConfig = rtcConfig;
    this.publishGroup = publishGroup;
  }

  async start(chatId: number, peerId?: number, groupCallId?: string) {
    if (this.local || this.incoming || this.pending) return;
    await this.openMedia(chatId, { peerId, groupCallId });
  }

  async startVideo(chatId: number, peerId: number) {
    if (this.local || this.incoming || this.pending) return;
    await this.openMedia(chatId, { peerId, camera: true });
  }

  async accept(audioOnly = false) {
    const incoming = this.incoming;
    if (!incoming || this.local || this.pending) return;
    await this.openMedia(incoming.chatId, {
      peerId: incoming.callerId, incoming, camera: incoming.media === 'video' && !audioOnly,
    });
  }

  async refreshGroup(chatId: number) {
    if (this.hub.state !== HubConnectionState.Connected) return;
    const generation = this.generation;
    const revision = this.revisions.get(chatId);
    try {
      const snapshot = await this.hub.invoke<CallSnapshot | null>('GetCall', chatId);
      if (generation !== this.generation || revision !== this.revisions.get(chatId)) return;
      if (snapshot?.kind === 'group') this.receiveUpdate(snapshot);
      else if (!snapshot) this.publishGroup(chatId, null);
    } catch {
      // Live updates and the start action still work if this lookup fails.
    }
  }

  private async openMedia(chatId: number, {
    peerId, incoming, groupCallId, camera = false,
  }: { peerId?: number; incoming?: CallSnapshot; groupCallId?: string; camera?: boolean }) {
    if (this.hub.state !== HubConnectionState.Connected) {
      this.report('Chưa kết nối được dịch vụ cuộc gọi.');
      return;
    }

    this.pending = true;
    if (!incoming) this.preparing = {
      chatId, peerId, kind: peerId === undefined ? 'group' : 'direct', media: camera ? 'video' : 'audio',
    };
    const generation = ++this.generation;
    this.updateView();
    try {
      if (!navigator.mediaDevices?.getUserMedia || typeof RTCPeerConnection === 'undefined') {
        this.report('Cuộc gọi cần trình duyệt hỗ trợ WebRTC và trang HTTPS hoặc localhost.');
        return;
      }

      let stream: MediaStream;
      let cameraUnavailable = false;
      try {
        try {
          stream = await navigator.mediaDevices.getUserMedia(camera
            ? { audio: true, video: cameraConstraints }
            : { audio: true });
        } catch (error) {
          const name = error instanceof DOMException ? error.name : '';
          if (!camera || !incoming || generation !== this.generation ||
              !['NotReadableError', 'NotFoundError', 'AbortError', 'OverconstrainedError'].includes(name)) throw error;
          cameraUnavailable = true;
          stream = await navigator.mediaDevices.getUserMedia({ audio: true });
        }
      } catch (error) {
        if (generation === this.generation) {
          const name = error instanceof DOMException ? error.name : '';
          if (camera && !cameraUnavailable) {
            this.report(incoming
              ? 'Không thể mở camera hoặc micro. Bạn có thể thử nhận bằng âm thanh.'
              : 'Không thể mở camera hoặc micro. Hãy kiểm tra quyền và thiết bị rồi thử lại.');
          } else {
            this.report(name === 'NotAllowedError' ? 'Bạn chưa cấp quyền sử dụng micro.'
              : name === 'NotFoundError' ? 'Không tìm thấy micro.'
              : name === 'NotReadableError' ? 'Trình duyệt không truy cập được micro. Hãy kiểm tra ứng dụng đang dùng thiết bị hoặc chọn micro khác.'
              : 'Không thể mở micro. Hãy kiểm tra thiết bị rồi thử lại.');
          }
        }
        return;
      }

      if (generation !== this.generation ||
          (incoming ? this.incoming?.callId !== incoming.callId : this.incoming !== undefined)) {
        stream.getTracks().forEach(track => track.stop());
        return;
      }

      const joinId = incoming?.callId ?? groupCallId;
      const media = incoming?.media ?? (camera ? 'video' : 'audio');
      const videoTracks = stream.getVideoTracks();
      const resumeKey = crypto.randomUUID();
      const call: LocalCall = {
        chatId, peerId, media, stream, expectedCallId: joinId, resumeKey,
        earlySignals: [], peers: new Map(), muted: false, cameraUnavailable,
      };
      this.local = call;
      this.incoming = undefined;
      for (const track of stream.getAudioTracks()) {
        track.onended = () => {
          if (this.local === call) this.fail(call, 'Micro đã ngắt kết nối.');
        };
      }

      if (videoTracks[0]) this.useCameraTrack(call, videoTracks[0]);
      this.updateView();

      try {
        let snapshot: CallSnapshot;
        if (media === 'video') {
          snapshot = await (joinId
            ? this.hub.invoke<CallSnapshot>('JoinVideoCall', joinId, Boolean(call.localVideo), resumeKey)
            : this.hub.invoke<CallSnapshot>('StartVideoCall', chatId, resumeKey));
        } else {
          snapshot = await (joinId
            ? this.hub.invoke<CallSnapshot>('JoinCall', joinId, resumeKey)
            : this.hub.invoke<CallSnapshot>('StartCall', chatId, resumeKey));
        }
        if (this.local !== call) {
          void this.leave(snapshot.callId);
          return;
        }
        call.expectedCallId = snapshot.callId;
        this.receiveUpdate(snapshot);
        call.participationId = snapshot.participants.find(p => p.userId === this.userId)?.participationId;
        this.applySnapshot(call, snapshot);
        if (media === 'video' && !call.localVideo && snapshot.participants.some(p => p.userId === this.userId && p.cameraOn)) {
          void this.syncCameraOff(call);
        }
      } catch (error) {
        if (this.local === call) {
          this.reset();
          if (incoming && this.revisions.get(chatId) === incoming.revision) this.incoming = incoming;
          this.updateView();
          const detail = error instanceof Error ? error.message : '';
          if (groupCallId && detail.includes('call_unavailable')) void this.refreshGroup(chatId);
          this.report(detail.includes('call_full') ? 'Cuộc gọi nhóm đã đủ 6 người.'
            : detail.includes('user_busy') ? 'Một người tham gia đang bận.'
            : 'Không thể kết nối cuộc gọi. Vui lòng thử lại.');
        }
      }
    } finally {
      if (this.generation === generation) {
        this.pending = false;
        this.preparing = undefined;
        this.updateView();
      }
    }
  }

  receiveUpdate(snapshot: CallSnapshot) {
    if (snapshot.revision <= (this.revisions.get(snapshot.chatId) ?? 0)) return;
    this.revisions.set(snapshot.chatId, snapshot.revision);
    if (snapshot.kind === 'group') {
      this.publishGroup(snapshot.chatId, snapshot.status === 'active' ? snapshot : null);
    }

    const call = this.local;
    if (call?.chatId === snapshot.chatId && snapshot.media === call.media &&
        (!call.expectedCallId || call.expectedCallId === snapshot.callId)) {
      if (call.participationId && !call.reconnectTimeout) this.applySnapshot(call, snapshot);
      else call.session = snapshot;
      return;
    }
    if (call?.chatId === snapshot.chatId && call.expectedCallId &&
        call.expectedCallId !== snapshot.callId && snapshot.status !== 'ended') {
      this.reset();
    } else if (!this.local && this.preparing && snapshot.status === 'ringing' && snapshot.callerId !== this.userId) {
      this.reset();
    }

    if (snapshot.kind !== 'direct') return;
    if (snapshot.status === 'ringing' && snapshot.callerId !== this.userId && !this.local) {
      this.incoming = snapshot;
    } else if (this.incoming?.callId === snapshot.callId) {
      this.reset();
    }
    this.updateView();
  }

  private applySnapshot(call: LocalCall, snapshot: CallSnapshot) {
    const previous = call.session;
    const latest = previous?.callId === snapshot.callId && previous.revision > snapshot.revision
      ? previous : snapshot;
    call.session = latest;
    const own = latest.participants.find(p => p.userId === this.userId);
    if (!call.participationId || latest.status === 'ended' || own?.participationId !== call.participationId) {
      this.reset();
      if (latest.endReason === 'declined') this.report(latest.media === 'video' ? 'Người nhận đã từ chối cuộc gọi video.'
        : 'Người nhận đã từ chối cuộc gọi.');
      if (latest.endReason === 'unanswered') this.report('Người nhận không trả lời.');
      return;
    }

    if (latest.status === 'active') {
      const participants = latest.participants.filter(p => p.userId !== this.userId && !p.reconnecting);
      for (const [userId, peer] of call.peers) {
        if (!participants.some(p => p.userId === userId && p.participationId === peer.participant.participationId)) {
          call.peers.delete(userId);
          this.closePeer(peer);
        }
      }
      for (const participant of participants) {
        if (call.peers.has(participant.userId)) continue;
        try {
          this.createPeer(call, latest, participant);
        } catch {
          if (latest.kind === 'direct') {
            this.fail(call, 'Không thể thiết lập đường truyền âm thanh.');
            return;
          }
          this.report('Không thể kết nối âm thanh với một thành viên.');
        }
      }
    }

    for (const signal of call.earlySignals.splice(0)) this.receiveSignal(signal);
    this.updateView();
  }

  receiveSignal(signal: Signal) {
    const call = this.local;
    if (!call || call.chatId !== signal.chatId ||
        (call.expectedCallId && call.expectedCallId !== signal.callId)) return;

    const snapshot = call.session;
    if (call.reconnectTimeout || !call.participationId || !snapshot || signal.revision > snapshot.revision) {
      if (call.earlySignals.length < 128) call.earlySignals.push(signal);
      return;
    }
    if (signal.targetParticipationId !== call.participationId) return;

    const peer = call.peers.get(signal.senderId);
    if (!peer || peer.participant.participationId !== signal.senderParticipationId) return;

    if (signal.kind === 'restart') {
      if (peer.offerer) this.recoverPeer(call, peer);
      return;
    }

    this.enqueue(call, peer, async () => {
      const connection = peer.connection;
      if (signal.kind === 'ice') {
        if (this.matchesRemoteIce(peer, signal.payload)) await connection.addIceCandidate(signal.payload);
        else if (peer.candidates.length < 128) peer.candidates.push(signal.payload);
        return;
      }

      if ((signal.kind === 'offer') === peer.offerer) return;
      await connection.setRemoteDescription(signal.payload);
      for (const candidate of peer.candidates.splice(0)) {
        if (this.matchesRemoteIce(peer, candidate)) await connection.addIceCandidate(candidate);
      }
      if (signal.kind === 'offer') {
        if (call.media === 'video') {
          const video = connection.getTransceivers().find(item => item.receiver.track.kind === 'video');
          if (!video) throw new Error('Missing video transceiver');
          // Reserve a sender even for a recipient joining with audio only.
          video.direction = 'sendrecv';
          peer.videoSender = video.sender;
          await video.sender.replaceTrack(call.localVideo?.getVideoTracks()[0] ?? null);
        }
        await connection.setLocalDescription(await connection.createAnswer());
        await this.sendDescription(call, peer, 'answer');
      }
    });
  }

  private matchesRemoteIce(peer: Peer, candidate: RTCIceCandidateInit) {
    const sdp = peer.connection.remoteDescription?.sdp;
    if (!sdp) return false;
    return !candidate.usernameFragment || sdp.split(/\r?\n/).includes(`a=ice-ufrag:${candidate.usernameFragment}`);
  }

  private createPeer(call: LocalCall, snapshot: CallSnapshot, participant: Participant) {
    const connection = new RTCPeerConnection(this.rtcConfig);
    const peer: Peer = {
      participant, connection,
      offerer: snapshot.kind === 'direct' ? snapshot.callerId === this.userId : this.userId < participant.userId,
      candidates: [], signals: Promise.resolve(), failed: false,
    };
    call.peers.set(participant.userId, peer);
    try {
      for (const track of call.stream.getAudioTracks()) connection.addTrack(track, call.stream);
      if (call.media === 'video' && peer.offerer) {
        const video = call.localVideo?.getVideoTracks()[0] ?? 'video';
        peer.videoSender = connection.addTransceiver(video, { direction: 'sendrecv' }).sender;
      }
    } catch (error) {
      call.peers.delete(participant.userId);
      this.closePeer(peer);
      throw error;
    }
    connection.onicecandidate = ({ candidate }) => {
      if (candidate) void this.sendSignal(call, peer, 'ice', candidate.toJSON())
        .catch(error => this.handlePeerError(call, peer, error));
    };
    connection.ontrack = ({ track }) => {
      if (!this.hasPeer(call, peer)) return;
      const stream = new MediaStream([track]);
      if (track.kind === 'audio') peer.remoteAudio = stream;
      else if (track.kind === 'video') peer.remoteVideo = stream;
      this.updateView();
    };
    connection.onconnectionstatechange = () => {
      if (!this.hasPeer(call, peer)) return;
      if (connection.connectionState === 'disconnected' || connection.connectionState === 'failed') {
        if (peer.wasConnected) this.recoverPeer(call, peer);
        else if (connection.connectionState === 'failed') this.failPeer(call, peer);
      }
      if (connection.connectionState === 'connected') {
        peer.wasConnected = true;
        peer.recovering = false;
        clearTimeout(peer.timeout);
        peer.timeout = undefined;
        if (snapshot.kind === 'direct' && call.connectedAt === undefined) {
          call.connectedAt = performance.now();
          void this.hub.invoke('ConfirmConnected', call.expectedCallId, call.participationId).catch(() => {
            // The call can end while the confirmation is in flight.
          });
        }
      }
      this.updateView();
    };
    peer.timeout = setTimeout(() => this.failPeer(call, peer), 25_000);
    this.enqueue(call, peer, () => this.configurePeer(call, peer));
    if (peer.offerer) {
      this.enqueue(call, peer, async () => {
        await connection.setLocalDescription(await connection.createOffer());
        await this.sendDescription(call, peer, 'offer');
      });
    }
  }

  private recoverPeer(call: LocalCall, peer: Peer) {
    if (!this.hasPeer(call, peer) || peer.recovering) return;
    peer.recovering = true;
    clearTimeout(peer.timeout);
    peer.timeout = setTimeout(() => {
      if (peer.connection.connectionState !== 'connected') this.failPeer(call, peer);
      else {
        peer.recovering = false;
        peer.timeout = undefined;
        this.updateView();
      }
    }, 15_000);
    this.updateView();

    this.enqueue(call, peer, async () => {
      if (!peer.offerer) {
        await this.sendSignal(call, peer, 'restart', {});
        return;
      }

      await this.configurePeer(call, peer);
      if (!this.hasPeer(call, peer)) return;
      // Only the initial offerer sends restart offers, avoiding simultaneous negotiation.
      const offer = await peer.connection.createOffer({ iceRestart: true });
      await peer.connection.setLocalDescription(offer);
      await this.sendDescription(call, peer, 'offer');
    });
  }

  private async configurePeer(call: LocalCall, peer: Peer) {
    if (!this.iceServers || this.iceServers.expiresAt <= Date.now()) {
      const iceServers = {
        expiresAt: Date.now() + 5 * 60_000,
        request: this.hub.invoke<RTCIceServer[]>('GetIceServers'),
      };
      this.iceServers = iceServers;
      void iceServers.request.catch(() => {
        if (this.iceServers === iceServers) this.iceServers = undefined;
      });
    }

    const servers = await this.iceServers.request;
    if (this.hasPeer(call, peer) && servers.length > 0) {
      peer.connection.setConfiguration({
        ...this.rtcConfig,
        iceServers: [...(this.rtcConfig.iceServers ?? []), ...servers],
      });
    }
  }

  private hasPeer(call: LocalCall, peer: Peer) {
    return this.local === call && call.peers.get(peer.participant.userId) === peer && !peer.failed;
  }

  private closePeer(peer: Peer) {
    clearTimeout(peer.timeout);
    peer.connection.close();
    peer.remoteAudio = undefined;
    peer.remoteVideo = undefined;
  }

  private async sendDescription(call: LocalCall, peer: Peer, kind: 'offer' | 'answer') {
    const description = peer.connection.localDescription;
    if (description) await this.sendSignal(call, peer, kind, description.toJSON());
  }

  private async sendSignal(call: LocalCall, peer: Peer, kind: Signal['kind'],
    payload: Signal['payload']) {
    if (!this.hasPeer(call, peer)) return;
    await this.hub.invoke('SendSignal', call.expectedCallId, call.participationId,
      peer.participant.userId, peer.participant.participationId, kind, payload);
  }

  private enqueue(call: LocalCall, peer: Peer, operation: () => Promise<void>) {
    peer.signals = peer.signals.then(async () => {
      if (this.hasPeer(call, peer)) await operation();
    }).catch(error => this.handlePeerError(call, peer, error));
  }

  private handlePeerError(call: LocalCall, peer: Peer, error: unknown) {
    if (call.session?.kind === 'group' && error instanceof Error &&
        error.message.includes('signal_target_unavailable')) return;
    this.failPeer(call, peer);
  }

  private failPeer(call: LocalCall, peer: Peer) {
    if (!this.hasPeer(call, peer)) return;
    if (call.session?.kind === 'direct') {
      this.fail(call, call.media === 'video' ? 'Không thể kết nối cuộc gọi video.' : 'Không thể kết nối âm thanh.');
    } else {
      peer.failed = true;
      peer.recovering = false;
      this.closePeer(peer);
      this.updateView();
    }
  }

  async decline() {
    const incoming = this.incoming;
    if (!incoming) return;
    this.reset();
    try {
      await this.hub.invoke('DeclineCall', incoming.callId);
    } catch {
      this.report('Cuộc gọi đến không còn khả dụng.');
    }
  }

  end() {
    const callId = this.local?.expectedCallId;
    this.reset();
    if (callId) void this.leave(callId);
  }

  async toggleCamera() {
    const call = this.local;
    if (call?.media !== 'video' || call.cameraBusy) return;
    const peer = call.peerId === undefined ? undefined : call.peers.get(call.peerId);
    const sender = peer?.videoSender;
    if (!call.localVideo && (!sender || peer?.connection.connectionState !== 'connected')) return;

    call.cameraBusy = true;
    this.updateView();
    if (call.localVideo) {
      this.releaseCamera(call);
      this.updateView();
      try {
        await Promise.all([sender?.replaceTrack(null).catch(() => {}), this.syncCameraOff(call)]);
      } finally {
        call.cameraBusy = false;
        this.updateView();
      }
      return;
    }

    let track: MediaStreamTrack | undefined;
    let attached = false;
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ video: cameraConstraints });
      track = stream.getVideoTracks()[0];
      if (!track) throw new Error('Camera did not provide a video track');
      if (this.local !== call) return;
      clearTimeout(call.cameraRetry);
      await sender?.replaceTrack(track);
      if (this.local !== call) return;
      this.useCameraTrack(call, track);
      attached = true;
      await this.publishCamera(call, true);
      call.cameraUnavailable = false;
    } catch {
      if (this.local === call) {
        if (attached) this.releaseCamera(call);
        void sender?.replaceTrack(null).catch(() => {});
        void this.syncCameraOff(call);
        this.report('Không thể bật camera. Hãy kiểm tra quyền và thiết bị rồi thử lại.');
      }
    } finally {
      if (!attached || this.local !== call) track?.stop();
      call.cameraBusy = false;
      this.updateView();
    }
  }

  private useCameraTrack(call: LocalCall, track: MediaStreamTrack) {
    if (!call.stream.getVideoTracks().includes(track)) call.stream.addTrack(track);
    call.localVideo = new MediaStream([track]);
    track.onended = () => {
      if (this.local !== call || call.localVideo?.getVideoTracks()[0] !== track) return;
      this.releaseCamera(call);
      this.updateView();
      void this.syncCameraOff(call);
    };
  }

  private releaseCamera(call: LocalCall) {
    for (const track of call.localVideo?.getVideoTracks() ?? []) {
      track.onended = null;
      track.stop();
      call.stream.removeTrack(track);
    }
    call.localVideo = undefined;
  }

  private async publishCamera(call: LocalCall, cameraOn: boolean) {
    if (this.local !== call || !call.expectedCallId) return;
    const snapshot = await this.hub.invoke<CallSnapshot>('SetCamera', call.expectedCallId, cameraOn);
    this.receiveUpdate(snapshot);
  }

  private async syncCameraOff(call: LocalCall) {
    clearTimeout(call.cameraRetry);
    if (this.local !== call || call.localVideo || call.reconnectTimeout) return;
    try {
      await this.publishCamera(call, false);
    } catch {
      if (this.local === call && !call.localVideo) {
        call.cameraRetry = setTimeout(() => void this.syncCameraOff(call), 2_000);
      }
    }
  }

  async toggleMute() {
    const call = this.local;
    if (!call?.participationId || call.session?.status !== 'active' || call.mutePending || call.reconnectTimeout) return;
    const muted = !call.muted;
    call.mutePending = true;
    clearTimeout(call.muteRetry);
    if (muted) this.setLocalMute(call, true);

    try {
      await this.hub.invoke('SetMuted', call.expectedCallId, muted);
      if (this.local === call && !muted) this.setLocalMute(call, false);
    } catch {
      if (this.local === call) {
        this.report(muted ? 'Micro đã tắt. Đang đồng bộ trạng thái…' : 'Chưa thể bật micro. Micro vẫn đang tắt.');
        this.retryMute(call);
      }
    } finally {
      call.mutePending = false;
    }
  }

  private retryMute(call: LocalCall) {
    clearTimeout(call.muteRetry);
    call.muteRetry = setTimeout(async () => {
      if (this.local !== call || !call.muted || call.reconnectTimeout || call.mutePending) return;
      call.mutePending = true;
      try {
        await this.hub.invoke('SetMuted', call.expectedCallId, true);
      } catch {
        if (this.local === call) this.retryMute(call);
      } finally {
        call.mutePending = false;
      }
    }, 2_000);
  }

  private setLocalMute(call: LocalCall, muted: boolean) {
    call.muted = muted;
    call.stream.getAudioTracks().forEach(track => { track.enabled = !muted; });
    this.updateView();
  }

  connectionLost() {
    this.iceServers = undefined;
    this.revisions.clear();
    const call = this.local;
    if (call?.resumeKey && call.participationId && call.session?.status === 'active') {
      call.resumeAttempt = (call.resumeAttempt ?? 0) + 1;
      if (!call.reconnectTimeout) {
        for (const peer of call.peers.values()) this.closePeer(peer);
        call.peers.clear();
        call.earlySignals = [];
        call.stream.getTracks().forEach(track => { track.enabled = false; });
        call.reconnectTimeout = setTimeout(() => {
          this.fail(call, 'Hết thời gian kết nối lại. Bạn có thể tham gia cuộc gọi lần nữa.');
        }, 20_000);
      }
      this.updateView();
      return;
    }
    if (call || this.incoming || this.pending) this.report('Mất kết nối với dịch vụ cuộc gọi.');
    this.reset();
  }

  async connectionRestored() {
    const call = this.local;
    if (!call?.resumeKey || !call.reconnectTimeout || !call.expectedCallId) {
      try {
        const incoming = await this.hub.invoke<CallSnapshot | null>('GetIncomingCall');
        if (incoming) this.receiveUpdate(incoming);
      } catch {
        // Live invitations remain available if the lookup fails.
      }
      return;
    }
    const attempt = (call.resumeAttempt ?? 0) + 1;
    call.resumeAttempt = attempt;
    try {
      const snapshot = await this.hub.invoke<CallSnapshot>(
        call.session?.kind === 'direct' ? 'ResumeDirectCall' : 'ResumeGroupCall', call.expectedCallId, call.resumeKey);
      if (this.local !== call) {
        void this.leave(snapshot.callId);
        return;
      }
      if (attempt !== call.resumeAttempt) return;

      const own = snapshot.participants.find(participant => participant.userId === this.userId);
      this.receiveUpdate(snapshot);
      call.participationId = own?.participationId;
      if (call.muted && !own?.muted) this.retryMute(call);
      else if (own?.muted) call.muted = true;
      call.stream.getAudioTracks().forEach(track => { track.enabled = !call.muted; });
      call.stream.getVideoTracks().forEach(track => { track.enabled = true; });
      clearTimeout(call.reconnectTimeout);
      call.reconnectTimeout = undefined;
      this.applySnapshot(call, snapshot);
      if (own?.cameraOn && !call.localVideo) void this.syncCameraOff(call);
    } catch {
      if (this.local === call && attempt === call.resumeAttempt &&
          this.hub.state === HubConnectionState.Connected) {
        this.fail(call, 'Không còn giữ chỗ trong cuộc gọi. Bạn có thể tham gia lần nữa.');
      }
    }
  }

  reset() {
    ++this.generation;
    const call = this.local;
    this.local = undefined;
    this.incoming = undefined;
    this.preparing = undefined;
    this.pending = false;
    if (call) {
      clearTimeout(call.reconnectTimeout);
      clearTimeout(call.muteRetry);
      clearTimeout(call.cameraRetry);
      for (const peer of call.peers.values()) this.closePeer(peer);
      call.stream.getTracks().forEach(track => track.stop());
    }
    this.updateView();
  }

  private async leave(id: string) {
    try {
      await this.hub.invoke('LeaveCall', id);
    } catch {
      // The session may have already ended on the server.
    }
  }

  private fail(call: LocalCall, message: string) {
    if (this.local !== call) return;
    this.end();
    this.report(message);
  }

  private updateView() {
    const call = this.local;
    const session = call?.session;
    if (call && session && call.participationId) {
      const participants = session.participants.map(participant => {
        const peer = call.peers.get(participant.userId);
        return {
          ...participant,
          reconnecting: participant.reconnecting || Boolean(peer?.recovering),
          muted: participant.userId === this.userId ? call.muted : participant.muted,
          connected: participant.userId === this.userId || peer?.connection.connectionState === 'connected',
          failed: peer?.failed ?? false,
          remoteAudio: peer?.remoteAudio,
          remoteVideo: peer?.remoteVideo,
        };
      });
      const remotes = participants.filter(participant => participant.userId !== this.userId);
      this.render({
        phase: call.reconnectTimeout || (session.kind === 'direct' && remotes.some(p => p.reconnecting)) ? 'reconnecting' : session.status === 'ringing' ? 'ringing'
          : remotes.every(participant => participant.connected || participant.failed || participant.reconnecting) ? 'connected' : 'connecting',
        kind: session.kind, media: session.media ?? 'audio', chatId: call.chatId, callId: session.callId,
        peerId: call.peerId, connectedAt: call.connectedAt,
        localVideo: call.localVideo, cameraBusy: call.cameraBusy, cameraUnavailable: call.cameraUnavailable,
        ringExpiresAt: session.ringExpiresAt, muted: call.muted, participants,
      }, this.pending);
    } else {
      const incoming = this.incoming;
      this.render(incoming ? {
        kind: 'direct', media: incoming.media ?? 'audio', phase: 'incoming', chatId: incoming.chatId, peerId: incoming.callerId,
        callId: incoming.callId, muted: false, participants: [], ringExpiresAt: incoming.ringExpiresAt,
      } : this.preparing ? {
        ...this.preparing, phase: 'preparing', muted: false, participants: [], localVideo: call?.localVideo,
      } : null, this.pending);
    }
  }
}
