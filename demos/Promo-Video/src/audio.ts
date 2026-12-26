// Every sound, pinned to the action it belongs to. `peak` is where the file's own energy peaks (audio-manifest.json),
// so the peak, not the start of the file, lands on the target frame.
import { interpolate } from 'remotion';
import { cardCue, GUIDE_CUES, PUBLISH_CLICK, STOP_CLICK, STUDIO, pubCue } from './scenesA';
import { elCue, QUIZ_CLICK, RESULT_CUES, STAMP, TAKEOVER } from './scenesB';
import { ORDER, OUTPUT_AUDIO_OFFSET_F, SHOTS, ShotId, TOTAL, at, lb } from './timeline';
const FX = {
  click: ['fs-687107.mp3', 4.35, 8], keys: ['fs-447909.mp3', 0, 0], riser: ['fs-859482.mp3', 68.5, 90], thud: ['fs-879272.mp3', 0.45, 16], boom: ['fs-856174.mp3', 31, 120],
  whoosh: ['fs-719637.mp3', 2.55, 15], swing: ['fs-389590.mp3', 2.85, 10], swoosh: ['fs-786514.mp3', 5.55, 9], shutter: ['fs-270435.mp3', 2.55, 5], ping: ['fs-878247.mp3', 0.15, 13], swish: ['fs-878248.mp3', 1.05, 7],
} as const;
export type Sfx = { from: number; duration: number; src: string; volume: number; trimBefore?: number; label: string };
const cue = (id: ShotId, f: number, fx: keyof typeof FX, volume: number, label: string, duration?: number): Sfx => {
  const raw = SHOTS[id].from + f - FX[fx][1] - OUTPUT_AUDIO_OFFSET_F, from = Math.max(0, Math.round(raw));
  return { from, duration: duration ?? FX[fx][2], src: `audio/sfx/${FX[fx][0]}`, volume, label };
};
const s = (t: number) => Math.round(t * 30);   // the intro is timed in seconds (intro/index.html)
export const SFX: Sfx[] = [
  cue('intro', s(0.25), 'whoosh', 0.3, 'Microsoft page rises'), cue('intro', s(1.85), 'swish', 0.32, 'deprecation marked'), cue('intro', s(3.05), 'swing', 0.8, 'down to the old tool'), cue('intro', s(3.75), 'ping', 0.2, 'phased-out banner ringed'),
  cue('intro', s(4.8), 'swoosh', 0.26, 'window lifts off the page'), cue('intro', s(6.17), 'thud', 0.42, 'it becomes Step Recorder'), cue('intro', s(8.5), 'thud', 0.6, 'grows into the Studio'), cue('intro', s(8.42), 'whoosh', 0.3, 'expansion'),
  ...[0, 1, 2, 3].map((i) => cue('intro', s(9.39 + i * 0.2459), i % 2 ? 'shutter' : 'swish', i % 2 ? 0.26 : 0.32, `intro step ${i + 1}`)),
  cue('intro', s(10.95), 'swing', 0.7, 'stack moves aside'), cue('intro', s(11.48), 'swish', 0.34, 'training module'), cue('intro', s(12.66), 'swish', 0.34, 'agent skill'),
  cue('hook', at('hook', 'And') - 2, 'swoosh', 0.22, 'the line turns'),
  cue('brand', 3, 'thud', 0.6, 'record dot lands'), cue('brand', at('brand', 'Step') + 2, 'whoosh', 0.2, 'dot slides, name appears'),
  cue('record', at('record', 'record') + 4, 'click', 1.3, 'Start recording'), cue('record', lb('record', 29.5), 'whoosh', 0.38, 'red iris opens'),
  ...Array.from({ length: 13 }, (_, i) => cue('record', cardCue(i), i % 2 ? 'shutter' : 'swish', (i % 2 ? 0.26 : 0.34) * (1 - i * 0.035), `step ${i + 1} captured`)),
  cue('why', 5, 'swoosh', 0.24, 'why card slides in'), cue('why', 22, 'keys', 0.26, 'typing the reason', 76),
  cue('guide', STOP_CLICK, 'click', 1.3, 'Stop'), cue('guide', STOP_CLICK + 10, 'whoosh', 0.34, 'guide rises'), ...GUIDE_CUES.map((c, i) => cue('guide', c + 11, i % 2 ? 'swing' : 'swish', i % 2 ? 1.0 : 0.38, `screenshot ${i + 1} drops in`)),
  cue('guide', at('guide', 'picture') - 12, 'swing', 0.9, 'fast scroll'), cue('guide', at('guide', 'right') + 8, 'ping', 0.3, 'reason highlighted'),
  cue('studio', STUDIO.type0, 'keys', 0.24, 'rewording', STUDIO.type1 - STUDIO.type0), cue('studio', STUDIO.lift, 'click', 0.9, 'grab step'), cue('studio', STUDIO.drop + 1, 'thud', 0.4, 'step drops'), cue('studio', STUDIO.red + 15, 'swish', 0.4, 'redaction lands'),
  cue('publish', PUBLISH_CLICK, 'click', 1.3, 'open Publish'), ...Array.from({ length: 6 }, (_, i) => cue('publish', pubCue(i), 'swish', 0.2 - i * 0.014, `option ${i + 1}`)), cue('publish', pubCue(6), 'ping', 0.24, 'three chosen'),
  cue('train', 4, 'swoosh', 0.24, 'quiz swings in'), cue('train', QUIZ_CLICK, 'click', 1.3, 'answer'), cue('train', QUIZ_CLICK + 5, 'ping', 0.34, 'correct'),
  cue('video', 6, 'whoosh', 0.3, 'player turns to face us'), cue('skill', 5, 'swoosh', 0.24, 'SKILL.md rises'), cue('skill', 8, 'keys', 0.17, 'file writes itself', 84),
  cue('ask', 20, 'keys', 0.3, 'typing the request', 92), cue('ask', SHOTS.ask.dur, 'riser', 0.26, 'build to the drop'),
  cue('agent', 1, 'thud', 0.6, 'skill opens on the drop'), cue('agent', TAKEOVER, 'whoosh', 0.42, 'Claude takes the mouse'),
  ...RESULT_CUES.map((c, i) => cue('result', c + 5, 'thud', 0.38 + i * 0.08, ['steps match', 'chart matches', 'total matches'][i])),
  ...[0, 2, 4, 6].map((i) => cue('outro', elCue(i) + 8, i % 4 ? 'swing' : 'swish', i % 4 ? 0.9 : 0.3, 'pieces gather')),
  cue('outro', STAMP, 'riser', 0.24, 'build to the name'), cue('outro', STAMP + 3, 'boom', 0.55, 'wordmark stamp'), cue('outro', STAMP + 26, 'ping', 0.26, 'after-ring'),
];
export const VOICE = ORDER.map((id) => ({ id, from: Math.round(SHOTS[id].from + SHOTS[id].vo - OUTPUT_AUDIO_OFFSET_F), duration: SHOTS[id].voDur + 6, src: `audio/vo/${id}.wav`, volume: 1 }));
/** Music sits under the voice and lifts in the gaps. */
export const bgmVolume = (f: number) => {
  const gap = Math.min(...VOICE.map((v) => Math.max(v.from - f, f - (v.from + v.duration), 0)));
  return interpolate(gap, [0, 14], [0.15, 0.32], { extrapolateRight: 'clamp' }) * interpolate(f, [0, 12, TOTAL - 50, TOTAL - 4], [0, 1, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' });
};
