// The one source of truth for time. Cuts are written in beats of the music (House Vibez, 122 BPM).
import vo from './vo.json';
export const FPS = 30, W = 1920, H = 1080;
export const BEAT0 = 0.0691, BEAT = 0.4918;           // measured from the track (analysis/beats.json)
export const OUTPUT_AUDIO_OFFSET_F = 0;               // measured on the rendered file: voice lands within 0.5 ms
/** The HyperFrames intro (intro/) plays first: 32 beats, on the track's own breakdown. The film's beat 0 follows it. */
export const INTRO = 472;
export const beatF = (n: number) => INTRO + Math.round((BEAT0 + n * BEAT) * FPS);

export type ShotId = 'intro' | 'hook' | 'brand' | 'record' | 'why' | 'guide' | 'studio' | 'publish' | 'train' | 'video' | 'skill' | 'ask' | 'agent' | 'result' | 'outro';
// [shot, first beat, beat where its voice line starts]
export const PLAN: [ShotId, number, number][] = [
  ['hook', 0, 0.8], ['brand', 14, 15], ['record', 26, 26.5], ['why', 44, 44.5], ['guide', 54, 54.5],
  ['studio', 76, 76.3], ['publish', 89, 89.3], ['train', 98, 98.4], ['video', 104, 104.4], ['skill', 110, 110.4],
  ['ask', 120, 120.4], ['agent', 128, 128.4], ['result', 146, 146.5], ['outro', 158, 161],
];
const END_BEAT = 178;
const start = (b: number) => (b === 0 ? INTRO : beatF(b));
export const TOTAL = beatF(END_BEAT);

type Word = { w: string; s: number; e: number };
const VO = vo as Record<ShotId, { dur: number; words: Word[] }>;
export type Shot = { id: ShotId; from: number; dur: number; vo: number; words: { w: string; f: number; e: number }[]; voDur: number };
// words[].f / .e are frames relative to the shot
const INTRO_VO = 14;
export const SHOTS = Object.fromEntries([['intro', { id: 'intro', from: 0, dur: INTRO, vo: INTRO_VO, voDur: Math.ceil(VO.intro.dur * FPS),
  words: VO.intro.words.map((x) => ({ w: x.w, f: INTRO_VO + Math.round(x.s * FPS), e: INTRO_VO + Math.round(x.e * FPS) })) }], ...PLAN.map(([id, b, v], i) => {
  const from = start(b), to = i + 1 < PLAN.length ? start(PLAN[i + 1][1]) : TOTAL, voAt = beatF(v) - from;
  return [id, { id, from, dur: to - from, vo: voAt, voDur: Math.ceil(VO[id].dur * FPS),
    words: VO[id].words.map((x) => ({ w: x.w, f: voAt + Math.round(x.s * FPS), e: voAt + Math.round(x.e * FPS) })) }];
})]) as Record<ShotId, Shot>;
export const ORDER: ShotId[] = ['intro', ...PLAN.map((p) => p[0])];
/** frame (relative to its shot) where the nth word starting with `w` is spoken */
export const at = (id: ShotId, w: string, nth = 0) => {
  const hit = SHOTS[id].words.filter((x) => x.w.toLowerCase().startsWith(w.toLowerCase()))[nth];
  if (!hit) throw new Error(`no word ${w} in ${id}`);
  return hit.f;
};
/** beat n of the film, relative to a shot */
export const lb = (id: ShotId, n: number) => beatF(n) - SHOTS[id].from;

// ---------------------------------------------------------------- captions (title shots show their own words)
export type Cap = { from: number; duration: number; words: { w: string; f: number }[] };
export const CAPTIONS: Cap[] = (['intro', 'record', 'why', 'guide', 'studio', 'publish', 'train', 'video', 'skill', 'ask', 'agent'] as ShotId[]).flatMap((id) => {
  const s = SHOTS[id], len = (g: Shot['words']) => g.reduce((n, x) => n + x.w.length + 1, -1), MAX = 36;
  // clauses first, long ones cut near the middle, then short neighbours joined, so no word is left on its own
  const clauses: Shot['words'][] = [[]];
  for (const w of s.words) { clauses[clauses.length - 1].push(w); if (/[.,:]$/.test(w.w)) clauses.push([]); }
  const parts = clauses.filter((c) => c.length).flatMap((c) => {
    if (len(c) <= MAX) return [c];
    const cost = (i: number) => Math.abs(len(c.slice(0, i)) - len(c) / 2) + (/^(a|an|the|ai)$/i.test(c[i - 1].w) ? 9 : 0);   // never break after an article
    let k = 1; for (let i = 1; i < c.length; i++) if (cost(i) < cost(k)) k = i;
    return [c.slice(0, k), c.slice(k)];
  });
  const groups: Shot['words'][] = [];
  for (const p of parts) { const g = groups[groups.length - 1]; if (g && !/\.$/.test(g[g.length - 1].w) && len(g) + 1 + len(p) <= MAX) g.push(...p); else groups.push([...p]); }
  return groups.map((g, i) => {
    const from = s.from + g[0].f - 3, end = i + 1 < groups.length ? s.from + groups[i + 1][0].f - 3 : Math.min(s.from + s.dur, s.from + g[g.length - 1].e + 14);
    return { from, duration: end - from, words: g.map((w) => ({ w: w.w, f: s.from + w.f - from })) };
  });
});
