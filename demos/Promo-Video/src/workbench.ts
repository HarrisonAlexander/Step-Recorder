// Workbench manifest: the film as editable tracks. Everything is imported from the timeline, nothing is copied.
import { createElement, type FC } from 'react';
import { Main, SCENES } from './Main';
import { SFX as FX, VOICE } from './audio';
import { CAPTIONS, FPS, H, ORDER, SHOTS, TOTAL, W, type ShotId } from './timeline';
import { C, Caption } from './ui';

// Caption text is plain; `cues` are the frames at which each word is spoken.
export const CaptionUnit: FC<{ text?: string; cues?: string; size?: number; duration?: number }> = ({ text = '', cues = '', size = 56, duration = 40 }) => {
  const c = cues.split(',').map(Number);
  return createElement(Caption, { size, duration, words: text.split(' ').map((w, i) => ({ w, f: c[Math.min(i, c.length - 1)] ?? 0 })) });
};
CaptionUnit.displayName = 'Caption';
const LABEL: Record<ShotId, string> = { intro: 'Intro', hook: 'Hook', brand: 'Brand', record: 'Record', why: 'Why', guide: 'Guide', studio: 'Studio', publish: 'Publish', train: 'Training module', video: 'Tutorial video', skill: 'Agent skill', ask: 'Ask', agent: 'Claude at work', result: 'Same result', outro: 'Outro' };
export const WORKBENCH = {
  name: 'Step Recorder promo', fps: FPS, width: W, height: H, total: TOTAL, background: C.bg,
  shots: ORDER.map((id) => ({ id, label: LABEL[id], from: SHOTS[id].from, duration: SHOTS[id].dur, component: SCENES[id] })),
  transitions: [], overlays: [],
  captions: CAPTIONS.map((c, i) => ({ id: `cap${i}`, label: c.words.map((w) => w.w).join(' '), from: c.from, duration: c.duration, component: CaptionUnit, cardId: 'caption', cardName: 'Caption', durationProp: 'duration',
    props: { text: c.words.map((w) => w.w).join(' '), cues: c.words.map((w) => w.f).join(','), size: 56 },
    schema: [{ type: 'text', key: 'text', label: 'Text', default: '' }, { type: 'text', key: 'cues', label: 'Word frames', default: '' }, { type: 'slider', key: 'size', label: 'Size', default: 56, min: 32, max: 90, step: 1, unit: 'px' }] })),
  sfx: [...VOICE, ...FX].map((s) => ({ from: s.from, duration: s.duration, src: s.src, volume: s.volume })),
  bgm: [{ from: 0, duration: TOTAL, src: 'audio/bgm-with-intro.wav', volume: 0.17 }],
  original: Main,
};
