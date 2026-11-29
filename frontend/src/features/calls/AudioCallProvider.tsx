import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { Maximize2, Minimize2, Mic, MicOff, Phone, PhoneOff, Video, VideoOff, Bell, BellOff, Users } from 'lucide-react';
import { toast } from 'sonner';
import { useLocation } from 'react-router';
import { Avatar } from '@/components/ui/Avatar';
import { Button } from '@/components/ui/Button';
import { useAppSelector } from '@/store';
import { userService } from '@/services/userService';
import { SIGNALR_URL } from '@/utils/constants';
import { AudioCall, type CallSnapshot, type CallView } from './AudioCall';
import { AudioCallContext } from './useAudioCall';

const iceUrl = import.meta.env.VITE_AUDIO_STUN_URL?.trim();
const rtcConfig: RTCConfiguration = { iceServers: iceUrl ? [{ urls: iceUrl }] : [] };

export function AudioCallProvider({ children }: { children: ReactNode }) {
  const userId = useAppSelector(state => state.auth.isAuthenticated ? state.auth.user?.id : undefined);
  const controller = useRef<AudioCall | null>(null);
  const [view, setView] = useState<CallView | null>(null);
  const [busy, setBusy] = useState(false);
  const [ready, setReady] = useState(false);
  const [videoEnabled, setVideoEnabled] = useState(false);
  const [groupCalls, setGroupCalls] = useState<ReadonlyMap<number, CallSnapshot>>(() => new Map());
  const refreshGroup = useCallback((chatId: number) => { void controller.current?.refreshGroup(chatId); }, []);

  useEffect(() => {
    if (!userId) return;
    const hub = new HubConnectionBuilder()
      .withUrl(`${SIGNALR_URL}/calls`, { withCredentials: true })
      .withAutomaticReconnect([0, 1_000, 2_000, 4_000, 6_000])
      .withServerTimeout(10_000)
      .withKeepAliveInterval(3_000)
      .configureLogging(LogLevel.None)
      .build();
    let disposed = false;
    let retry: ReturnType<typeof setTimeout> | undefined;
    const call = new AudioCall(hub, userId, (nextView, nextBusy) => {
      if (!disposed) {
        setView(nextView);
        setBusy(nextBusy);
      }
    }, message => { if (!disposed) toast.error(message); }, rtcConfig, (chatId, snapshot) => {
      if (disposed) return;
      setGroupCalls(previous => {
        if (!snapshot && !previous.has(chatId)) return previous;
        const next = new Map(previous);
        if (snapshot) next.set(chatId, snapshot);
        else next.delete(chatId);
        return next;
      });
    });
    controller.current = call;

    const restored = async () => {
      if (disposed) return;
      const [enabled] = await Promise.all([
        hub.invoke<boolean>('GetVideoEnabled').catch(() => false),
        call.connectionRestored(),
      ]);
      if (!disposed && hub.state === 'Connected') {
        setVideoEnabled(enabled);
        setReady(true);
      }
    };
    const connect = async () => {
      try {
        await hub.start();
        await restored();
      } catch {
        if (!disposed) retry = setTimeout(() => void connect(), 4_000);
      }
    };
    const disconnected = () => {
      if (disposed) return;
      setReady(false);
      setVideoEnabled(false);
      setGroupCalls(new Map());
      call.connectionLost();
    };

    hub.on('CallUpdated', call.receiveUpdate.bind(call));
    hub.on('CallSignal', call.receiveSignal.bind(call));
    hub.onreconnecting(disconnected);
    hub.onreconnected(restored);
    hub.onclose(() => {
      disconnected();
      if (!disposed) retry = setTimeout(() => void connect(), 4_000);
    });
    const offline = () => {
      disconnected();
      void hub.stop();
    };
    window.addEventListener('offline', offline);
    void connect();

    return () => {
      disposed = true;
      window.removeEventListener('offline', offline);
      clearTimeout(retry);
      controller.current = null;
      call.reset();
      setView(null);
      setBusy(false);
      setReady(false);
      setVideoEnabled(false);
      setGroupCalls(new Map());
      void hub.stop();
    };
  }, [userId]);

  return (
    <AudioCallContext.Provider value={{
      canStart: Boolean(userId) && ready && !view && !busy,
      videoEnabled,
      groupCalls,
      refreshGroup,
      start: (chatId, peerId, groupCallId) => { void controller.current?.start(chatId, peerId, groupCallId); },
      startVideo: (chatId, peerId) => { void controller.current?.startVideo(chatId, peerId); },
    }}>
      {children}
      {userId && view && <CallPanel
        userId={userId}
        view={view}
        busy={busy}
        accept={() => void controller.current?.accept()}
        acceptAudioOnly={() => void controller.current?.accept(true)}
        decline={() => void controller.current?.decline()}
        end={() => controller.current?.end()}
        toggleMute={() => void controller.current?.toggleMute()}
        toggleCamera={() => void controller.current?.toggleCamera()}
      />}
    </AudioCallContext.Provider>
  );
}

const phaseText: Record<CallView['phase'], string> = {
  preparing: 'Đang chuẩn bị cuộc gọi…',
  incoming: 'Cuộc gọi thoại đến',
  ringing: 'Đang đổ chuông…',
  connecting: 'Đang kết nối âm thanh…',
  connected: 'Đang gọi thoại',
  reconnecting: 'Đang kết nối lại…',
};

function CallPanel({ userId, view, busy, accept, acceptAudioOnly, decline, end, toggleMute, toggleCamera }: {
  userId: number;
  view: CallView;
  busy: boolean;
  accept: () => void;
  acceptAudioOnly: () => void;
  decline: () => void;
  end: () => void;
  toggleMute: () => void;
  toggleCamera: () => void;
}) {
  const { pathname } = useLocation();
  const activeChatId = useAppSelector(state => state.chat.activeChatId);
  const [layout, setLayout] = useState({ pathname, activeChatId, compact: false });
  const [silencedCallId, setSilencedCallId] = useState<string>();
  const chat = useAppSelector(state => state.chat.chats.find(chat => chat.id === view.chatId));
  const peer = chat?.participants.find(person => person.userId === view.peerId);
  const [profile, setProfile] = useState<{ id: number; label: string; avatarUrl: string | null } | null>(null);
  const peerId = view.peerId;
  useEffect(() => {
    if (peer || peerId === undefined) return;
    const request = new AbortController();
    void userService.getProfileById(peerId, request.signal).then(({ data }) => {
      if (!request.signal.aborted) setProfile({ id: peerId, label: data.fullName || data.userName, avatarUrl: data.avatarUrl });
    }).catch(() => {});
    return () => request.abort();
  }, [peer, peerId]);

  const peerName = peer?.fullName || peer?.username || (profile && profile.id === peerId ? profile.label : null);
  const incoming = view.phase === 'incoming';
  const preparing = view.phase === 'preparing';
  const video = view.media === 'video';
  const group = view.kind === 'group';
  const ringSilenced = view.callId !== undefined && view.callId === silencedCallId;
  useIncomingRing(incoming && !ringSilenced && !busy);
  const compact = video && !incoming &&
    (layout.pathname !== pathname || layout.activeChatId !== activeChatId || layout.compact);
  const title = group ? chat?.name || 'Cuộc gọi nhóm'
    : peerName || (video ? 'Cuộc gọi video' : 'Cuộc gọi thoại');
  const peerAvatar = peer?.avatarUrl ?? (profile?.id === peerId ? profile?.avatarUrl : null);
  const remote = view.participants.find(participant => participant.userId === peerId);

  const videoStatus: Record<CallView['phase'], string> = {
    preparing: 'Đang chuẩn bị camera và micro…',
    incoming: 'Cuộc gọi video đến',
    ringing: 'Đang đổ chuông…',
    connecting: 'Đang kết nối video…',
    connected: 'Đang gọi video',
    reconnecting: 'Đang kết nối lại…',
  };
  const status = video ? videoStatus[view.phase] : group && view.phase !== 'reconnecting' && view.participants.length === 1
      ? 'Đang chờ người khác tham gia' : phaseText[view.phase];
  const expandedVideo = video && !incoming && !compact;
  const showStage = expandedVideo && (!preparing || Boolean(view.localVideo));
  const CallIcon = video ? Video : group ? Users : Phone;
  const headerAction = 'size-11 rounded-full p-0 text-text-primary hover:bg-border/30';
  const mediaAction = 'min-h-11 rounded-full border-border bg-bg-card px-3 text-text-primary hover:bg-border/30';

  return (
    <section aria-label={video ? 'Cuộc gọi video' : 'Cuộc gọi thoại'}
      className={`fixed right-3 bottom-20 z-[60] max-h-[calc(100dvh-6rem)] overflow-y-auto rounded-3xl border border-border bg-bg-card p-3 text-text-primary shadow-xl sm:right-4 md:bottom-4 ${
        expandedVideo ? 'w-[min(34rem,calc(100vw-1.5rem))]' : 'w-[min(23rem,calc(100vw-1.5rem))]'
      }`}>
      <header className="flex items-center gap-3 px-1">
        <div aria-hidden="true" className="relative shrink-0">
          {group ? <div className="grid size-11 place-items-center rounded-full bg-primary/10 text-text-link">
            <Users size={20} />
          </div> : <Avatar src={peerAvatar} alt={peerName ?? title} size="md" className="size-11 bg-primary/10 text-text-link" />}
          {!group && <span className="absolute -right-1 -bottom-1 grid size-5 place-items-center rounded-full border-2 border-bg-card bg-primary text-white">
            <CallIcon size={11} />
          </span>}
        </div>
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-semibold sm:text-base">{title}</p>
          <p role="status" className="text-xs text-text-primary/70">
            {incoming && peerName && <span className="sr-only">{peerName} · </span>}
            {status}
          </p>
        </div>
        {incoming && <Button type="button" variant="ghost" className={headerAction}
          aria-label={ringSilenced ? 'Bật chuông' : 'Tắt chuông'} title={ringSilenced ? 'Bật chuông' : 'Tắt chuông'}
          onClick={() => setSilencedCallId(ringSilenced ? undefined : view.callId)}>
          {ringSilenced ? <Bell size={18} aria-hidden /> : <BellOff size={18} aria-hidden />}
        </Button>}
        {view.connectedAt !== undefined && <CallTimer startedAt={view.connectedAt} />}
        {video && !incoming && (
          <Button type="button" variant="ghost" className={headerAction} aria-expanded={!compact}
            aria-label={compact ? 'Mở rộng cuộc gọi' : 'Thu gọn cuộc gọi'}
            title={compact ? 'Mở rộng cuộc gọi' : 'Thu gọn cuộc gọi'}
            onClick={() => setLayout({ pathname: window.location.pathname, activeChatId, compact: !compact })}>
            {compact ? <Maximize2 size={16} aria-hidden /> : <Minimize2 size={16} aria-hidden />}
          </Button>
        )}
      </header>
      {view.ringExpiresAt && (incoming || view.phase === 'ringing') && <RingCountdown expiresAt={view.ringExpiresAt} />}
      {showStage && (
        <div className="relative mt-3 flex aspect-video max-h-[45dvh] min-h-28 items-center justify-center overflow-hidden rounded-2xl bg-bg ring-1 ring-border">
          {remote?.cameraOn && remote.remoteVideo
            ? <VideoStream stream={remote.remoteVideo} label="Video của người kia" className="h-full w-full object-contain" />
            : (
              <div className="flex flex-col items-center gap-2 px-3 text-center">
                <div aria-hidden="true"><Avatar src={peerAvatar} alt={peerName ?? title} size="lg" className="bg-primary/10 text-text-link" /></div>
                <p className="text-xs text-text-primary/70">{view.phase === 'connected'
                  ? remote?.cameraOn ? 'Đang tải hình ảnh…' : 'Camera người kia đang tắt'
                  : status}</p>
              </div>
            )}
          {view.localVideo && (
            <div className="absolute right-2 bottom-2 aspect-video w-[27%] max-w-32 overflow-hidden rounded-xl border border-white/30 bg-slate-950 shadow-lg">
              <VideoStream stream={view.localVideo} label="Video của bạn" className="size-full object-cover -scale-x-100" />
              <span className="absolute bottom-1 left-1 rounded-full bg-black/65 px-1.5 text-[10px] font-medium text-white">Bạn</span>
            </div>
          )}
        </div>
      )}
      {!group && remote?.muted && <p className="mt-3 flex items-center gap-1.5 px-1 text-xs text-text-primary/70">
        <MicOff size={14} aria-hidden /> Người kia đã tắt micro
      </p>}
      {view.cameraUnavailable && <p className="mt-3 flex items-start gap-2 rounded-xl bg-primary/10 px-3 py-2 text-xs leading-5 text-text-link">
        <VideoOff size={16} className="mt-0.5 shrink-0" aria-hidden />
        Không mở được camera. Bạn đã tham gia bằng âm thanh và có thể bật camera sau.
      </p>}
      {group && (
        <ul aria-label="Thành viên đang gọi" className="mt-3 max-h-40 divide-y divide-border overflow-y-auto rounded-xl bg-bg px-3">
          {view.participants.map(participant => {
            const person = chat?.participants.find(member => member.userId === participant.userId);
            const label = participant.userId === userId ? 'Bạn'
              : person?.fullName || person?.username || `Thành viên #${participant.userId}`;
            return (
              <li key={participant.userId} className="flex items-center justify-between gap-2 py-1.5 text-sm">
                <span className="truncate">{label}</span>
                <span className="shrink-0 text-xs text-text-primary/70">
                  {participant.reconnecting ? 'Đang kết nối lại' : participant.failed ? 'Mất âm thanh' : !participant.connected ? 'Đang kết nối'
                    : participant.muted ? 'Đã tắt micro' : 'Micro đang bật'}
                </span>
              </li>
            );
          })}
        </ul>
      )}
      <div className={`mt-3 gap-2 ${
        incoming ? 'grid grid-cols-2' : 'flex flex-wrap justify-center rounded-2xl bg-bg p-2'
      }`}>
        {incoming ? <>
          <Button className="min-h-11 rounded-xl px-2" onClick={accept} isLoading={busy}>
            {video ? <Video size={16} aria-hidden /> : <Phone size={16} aria-hidden />}
            {video ? 'Nhận video' : 'Nhận'}
          </Button>
          <Button variant="danger" className="min-h-11 rounded-xl px-2" onClick={decline}>
            <PhoneOff size={16} aria-hidden /> Từ chối
          </Button>
          {video && <Button variant="secondary" className={`col-span-2 ${mediaAction}`} onClick={acceptAudioOnly} disabled={busy}>
            <Mic size={16} aria-hidden /> Nhận bằng âm thanh
          </Button>}
        </> : <>
          {!preparing && view.phase !== 'ringing' && <Button size="sm" variant="secondary" className={mediaAction}
            disabled={view.phase === 'reconnecting'} onClick={toggleMute}>
            {view.muted ? <MicOff size={16} aria-hidden /> : <Mic size={16} aria-hidden />}
            {view.muted ? 'Bật micro' : 'Tắt micro'}
          </Button>}
          {video && (view.localVideo || view.phase === 'connected') && (
            <Button size="sm" variant="secondary" className={mediaAction} onClick={toggleCamera} isLoading={view.cameraBusy}>
              {view.localVideo ? <Video size={16} aria-hidden /> : <VideoOff size={16} aria-hidden />}
              {view.localVideo ? 'Tắt camera' : 'Bật camera'}
            </Button>
          )}
          <Button size="sm" variant="danger" className="min-h-11 rounded-full" onClick={end}>
            <PhoneOff size={16} aria-hidden /> {preparing || view.phase === 'ringing' ? 'Hủy gọi' : group ? 'Rời cuộc gọi' : 'Kết thúc'}
          </Button>
        </>}
      </div>
      {view.participants.map(participant => participant.remoteAudio && (
        <RemoteAudio key={participant.participationId} stream={participant.remoteAudio} />
      ))}
    </section>
  );
}

function RingCountdown({ expiresAt }: { expiresAt: string }) {
  const secondsLeft = () => Math.max(0, Math.ceil((Date.parse(expiresAt) - Date.now()) / 1_000));
  const [seconds, setSeconds] = useState(secondsLeft);
  useEffect(() => {
    const timer = setInterval(() => {
      setSeconds(Math.max(0, Math.ceil((Date.parse(expiresAt) - Date.now()) / 1_000)));
    }, 250);
    return () => clearInterval(timer);
  }, [expiresAt]);
  return <p className="mt-2 px-1 text-xs tabular-nums text-text-primary/70">Còn {seconds} giây</p>;
}

function useIncomingRing(active: boolean) {
  useEffect(() => {
    if (!active || typeof AudioContext === 'undefined') return;
    const context = new AudioContext();
    const play = () => {
      if (context.state !== 'running') return;
      const start = context.currentTime;
      for (const offset of [0, 0.27]) {
        const tone = context.createOscillator();
        const gain = context.createGain();
        tone.frequency.value = 440;
        gain.gain.setValueAtTime(0.08, start + offset);
        gain.gain.exponentialRampToValueAtTime(0.001, start + offset + 0.2);
        tone.connect(gain).connect(context.destination);
        tone.start(start + offset);
        tone.stop(start + offset + 0.21);
      }
    };
    void context.resume().then(play).catch(() => {});
    const timer = setInterval(play, 2_500);
    return () => {
      clearInterval(timer);
      void context.close().catch(() => {});
    };
  }, [active]);
}

function VideoStream({ stream, label, className }: { stream: MediaStream; label: string; className: string }) {
  const player = useRef<HTMLVideoElement>(null);

  useEffect(() => {
    const element = player.current;
    if (!element) return;
    element.srcObject = stream;
    return () => { element.srcObject = null; };
  }, [stream]);

  return <video ref={player} aria-label={label} autoPlay playsInline muted className={className} />;
}

function CallTimer({ startedAt }: { startedAt: number }) {
  const [elapsed, setElapsed] = useState(0);
  useEffect(() => {
    const timer = setInterval(() => setElapsed(Math.floor((performance.now() - startedAt) / 1_000)), 250);
    return () => clearInterval(timer);
  }, [startedAt]);

  const minutes = String(Math.floor(elapsed / 60)).padStart(2, '0');
  const seconds = String(elapsed % 60).padStart(2, '0');
  return <p role="timer" aria-label="Thời lượng cuộc gọi" className="shrink-0 rounded-full bg-primary/10 px-2.5 py-1 font-mono text-sm font-semibold tabular-nums text-text-link">
    {minutes}:{seconds}
  </p>;
}

function RemoteAudio({ stream }: { stream: MediaStream }) {
  const player = useRef<HTMLAudioElement>(null);
  const [blocked, setBlocked] = useState(false);

  useEffect(() => {
    const element = player.current;
    if (!element) return;
    let current = true;
    element.srcObject = stream;
    void element.play().then(() => { if (current) setBlocked(false); })
      .catch(() => { if (current) setBlocked(true); });
    return () => {
      current = false;
      element.srcObject = null;
    };
  }, [stream]);

  return <>
    <audio ref={player} autoPlay />
    {blocked && <Button size="sm" variant="outline" className="mt-2 min-h-11 w-full border-border text-text-primary hover:bg-bg" onClick={() => {
      void player.current?.play().then(() => setBlocked(false)).catch(() => {
        toast.error('Trình duyệt chưa cho phép phát âm thanh.');
      });
    }}>Phát âm thanh cuộc gọi</Button>}
  </>;
}
