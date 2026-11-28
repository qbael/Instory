import { createContext, useContext } from 'react';
import type { CallSnapshot } from './AudioCall';

interface AudioCallControls {
  canStart: boolean;
  videoEnabled: boolean;
  groupCalls: ReadonlyMap<number, CallSnapshot>;
  refreshGroup: (chatId: number) => void;
  start: (chatId: number, peerId?: number, groupCallId?: string) => void;
  startVideo: (chatId: number, peerId: number) => void;
}

export const AudioCallContext = createContext<AudioCallControls>({
  canStart: false,
  videoEnabled: false,
  groupCalls: new Map(),
  refreshGroup: () => {},
  start: () => {},
  startVideo: () => {},
});

export function useAudioCall() {
  return useContext(AudioCallContext);
}
