import React from 'react';
import { AbsoluteFill, OffthreadVideo, Sequence, interpolate, staticFile, useCurrentFrame } from 'remotion';
import L from './layout.json';
import { SHOTS, at, lb } from './timeline';
import { Backdrop, C, Cam, Card, Cursor, Cut, Dot, E, Key, MONO, Pill, SANS, Spoken, Tex, mix, ramp } from './ui';
import { PileCard } from './scenesA';

const Clip: React.FC<{ src: string; rate?: number; style?: React.CSSProperties }> = ({ src, rate = 1, style }) => <OffthreadVideo muted src={staticFile(`clips/${src}`)} playbackRate={rate} style={{ position: 'absolute', width: '100%', height: '100%', ...style }} />;

// ================================================================ 8 training quiz
export const QUIZ_CLICK = at('train', 'quiz') + 2;
export const SceneTrain: React.FC = () => {
  const f = useCurrentFrame(), c = QUIZ_CLICK, q = L.quiz.click, ok = ramp(f, c + 1, 10, E.over);
  const keys: Key[] = [{ f: 0, cx: 800, cy: 420, z: 1.08, ry: -16, rx: 8 }, { f: 26, cx: 760, cy: 400, z: 1.25, ry: 0, rx: 0 }, { f: c - 2, cx: 740, cy: 420, z: 1.3 }, { f: c + 18, cx: 800, cy: 600, z: 1.2 }, { f: SHOTS.train.dur + 10, cx: 800, cy: 600, z: 1.21 }];
  return (
    <AbsoluteFill><Backdrop />
      <AbsoluteFill style={{ opacity: ramp(f, 0, 6) }}><Cam keys={keys} w={1600} h={1000} bg="#f4f5f8" radius={16}>
        <Tex src={f < c + 1 ? 'quiz0.png' : 'quiz1.png'} w={1600} h={1000} style={{ borderRadius: 16 }} />
        {f > c && <div style={{ position: 'absolute', left: 260, top: 813, width: 1080, height: 47, borderRadius: 9, boxShadow: `0 0 0 ${4 * ok}px #16a34a` }} />}
        <Cursor size={42} clicks={[c]} path={[{ f: 0, x: 1000, y: 620 }, { f: 16, x: 960, y: 600 }, { f: c - 4, x: q.x, y: q.y }, { f: c + 12, x: q.x, y: q.y }, { f: c + 26, x: q.x + 120, y: q.y + 180 }]} />
      </Cam></AbsoluteFill>
    </AbsoluteFill>
  );
};

// ================================================================ 9 tutorial video (the file Step Recorder rendered)
export const SceneVideo: React.FC = () => {
  const f = useCurrentFrame(), t = ramp(f, 0, 20), d = SHOTS.video.dur;
  return (
    <AbsoluteFill><Backdrop />
      <AbsoluteFill style={{ perspective: 2000 }}>
        <Card style={{ left: 240, top: 44, width: 1440, height: 866, transform: `rotateY(${(1 - t) * 78}deg) scale(${mix(0.86, 1, t) + f * 0.0002})`, background: '#000' }}>
          <div style={{ position: 'absolute', left: 0, top: 0, width: 1440, height: 810 }}><Clip src="tutorial.mp4" rate={1.6} /></div>
          <div style={{ position: 'absolute', left: 0, right: 0, bottom: 0, height: 56, background: C.side, display: 'flex', alignItems: 'center', gap: 22, padding: '0 26px', fontFamily: SANS, fontSize: 32, fontWeight: 600, color: C.ink }}>
            <svg width="26" height="26" viewBox="0 0 24 24"><path d="M5 3 L20 12 L5 21 Z" fill="#fff" /></svg>
            <div style={{ flex: 1, height: 8, borderRadius: 4, background: C.line }}><div style={{ width: `${interpolate(f, [0, d], [9, 20])}%`, height: 8, borderRadius: 4, background: C.accent }} /></div>
            <span style={{ marginTop: -4 }}>Tutorial.mp4</span>
          </div>
        </Card>
      </AbsoluteFill>
    </AbsoluteFill>
  );
};

// ================================================================ 10 agent skill (lines from the SKILL.md it wrote)
const MD: [string, string?][] = [
  ['name: chart-sales-data-from-the-web', 'k'], ['description: "Chart sales data from the web in Excel,', 'k'], ['  following a procedure recorded from a real session."', 'k'], [''],
  ['# Chart sales data from the web', 'h'], [''], ['## Procedure', 'h'], [''],
  ['1. Select the **Data** tab.'], ['2. Click the **From Web** button.'], ['3. In the **URL** box, type the address.'], ['4. Click the **OK** button.'], ['5. Click the **Load** button.'], ['6. Select the **Insert** tab.'], ['7. Click the **PivotTable** button.'], ['8. Click the **OK** button.'],
  ['   - Why: A thousand rows is too many to read.', 'w'], ['     A PivotTable adds them up.', 'w'], ['9. Select the **Product line** check box.'], ['10. Select the **Total** check box.'],
];
const LH = 60;
const Md: React.FC<{ t: string }> = ({ t }) => <>{t.split('**').map((p, i) => (i % 2 ? <b key={i} style={{ color: '#fff' }}>{p}</b> : p))}</>;
export const SkillDoc: React.FC<{ n: number; hi?: number; scroll?: number }> = ({ n, hi = 0, scroll = 0 }) => {
  let left = n;
  return (
    <div style={{ width: 1400, height: 830, borderRadius: 18, overflow: 'hidden', background: C.panel, boxShadow: '0 0 0 1px rgba(255,255,255,.12), 0 40px 110px rgba(0,0,0,.6)', fontFamily: MONO }}>
      <div style={{ position: 'relative', zIndex: 1, height: 72, background: C.side, borderBottom: `1px solid ${C.line}`, display: 'flex', alignItems: 'center', gap: 18, padding: '0 34px', fontFamily: SANS, fontSize: 34, fontWeight: 600, color: C.ink }}><Dot size={30} />SKILL.md</div>
      <div style={{ height: 757, overflow: 'hidden' }}><div style={{ padding: '26px 44px', fontSize: 38, lineHeight: `${LH}px`, whiteSpace: 'pre', color: C.ink2, transform: `translateY(${-scroll}px)` }}>
        {MD.map(([t, k], i) => {
          const s = t.slice(0, Math.max(0, left)); left -= t.length + 1;
          return <div key={i} style={{ height: LH, position: 'relative', color: k === 'h' ? C.accent : k === 'k' ? C.muted : k === 'w' ? mixCol(hi) : undefined, fontWeight: k === 'h' ? 700 : 400 }}>{k === 'w' && <div style={{ position: 'absolute', left: 60, top: 0, height: LH, width: 1120 * hi, background: 'rgba(76,141,255,.2)' }} />}<span style={{ position: 'relative' }}><Md t={s} /></span></div>;
        })}
      </div></div>
    </div>
  );
};
const mixCol = (t: number) => (t > 0.4 ? '#fff' : C.ink2);
const CHARS = MD.reduce((a, m) => a + m[0].length + 1, 0);
export const SceneSkill: React.FC = () => {
  const f = useCurrentFrame(), i = ramp(f, 0, 18), n = Math.floor(interpolate(f, [6, 92], [0, CHARS], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' }));
  return (
    <AbsoluteFill><Backdrop x={70} />
      <AbsoluteFill style={{ perspective: 2000 }}><div style={{ position: 'absolute', left: 260, top: 60, opacity: i, transform: `translateY(${(1 - i) * 140}px) rotateX(${(1 - i) * 14}deg) scale(${1 + f * 0.00016})` }}>
        <SkillDoc n={n} scroll={interpolate(f, [44, 96], [0, 500], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp', easing: E.smooth })} hi={ramp(f, at('skill', 'same') - 6, 14, E.swift)} />
      </div></AbsoluteFill>
    </AbsoluteFill>
  );
};

// ================================================================ 11 ask
const Prompt: React.FC<{ h: number; clipH?: number; children: React.ReactNode; top: number; s?: number }> = ({ h, clipH = h, children, top, s = 1 }) => (
  <Card style={{ left: 60, top, width: 1800, height: h + 76, background: '#000', transform: `scale(${s})` }}>
    <div style={{ height: 76, background: '#1b1d24', display: 'flex', alignItems: 'center', padding: '0 34px 4px', fontFamily: SANS, fontWeight: 600, fontSize: 36, color: C.ink }}>Claude Code</div>
    <div style={{ position: 'absolute', left: 12, top: 76, width: 1776, height: clipH }}>{children}</div>
  </Card>
);
export const SceneAsk: React.FC = () => {
  const f = useCurrentFrame(), i = ramp(f, 16, 16);
  return (
    <AbsoluteFill style={{ background: C.bg }}>
      <AbsoluteFill style={{ transform: `scale(${1.02 + f * 0.0003})`, opacity: mix(1, 0.42, ramp(f, 12, 20)) }}><Tex src="blank.jpg" w={1920} h={1080} /></AbsoluteFill>
      <div style={{ position: 'absolute', inset: 0, opacity: i, transform: `translateY(${(1 - i) * 160}px)` }}><Prompt h={128} clipH={150} top={400}><Sequence from={18} layout="none"><Clip src="ask.mp4" /></Sequence></Prompt></div>
    </AbsoluteFill>
  );
};

// ================================================================ 12 the agent does it
export const TAKEOVER = lb('agent', 132);
export const SceneAgent: React.FC = () => {
  const f = useCurrentFrame(), t = ramp(f, TAKEOVER, 14), push = ramp(f, 0, TAKEOVER, E.smooth);
  const b = ramp(f, TAKEOVER + 6, 12);
  return (
    <AbsoluteFill style={{ background: C.bg }}>
      {f < TAKEOVER ? (<>
        <AbsoluteFill style={{ opacity: 0.42 }}><Tex src="blank.jpg" w={1920} h={1080} style={{ transform: 'scale(1.056)' }} /></AbsoluteFill>
        <Prompt h={256} top={350} s={1 + 0.035 * push}><Clip src="skill-loaded.mp4" rate={0.85} /></Prompt>
      </>) : (
        <Sequence from={TAKEOVER} layout="none">
          <AbsoluteFill style={{ transform: `scale(${mix(1.14, 1.0, t)})` }}><Clip src="agent.mp4" rate={1.13} /></AbsoluteFill>
          <Pill style={{ left: 40, top: 4, padding: '4px 26px 8px', opacity: b, transform: `translateY(${(1 - b) * -60}px)` }}><div style={{ width: 18, height: 18, borderRadius: 9, background: C.ok }} />Claude at work<span style={{ color: C.muted, fontWeight: 400 }}>real run, waits cut, sped up</span></Pill>
        </Sequence>
      )}
    </AbsoluteFill>
  );
};

// ================================================================ 13 same result
const CH = { x: 897, y: 470, w: 908, h: 532 }, TT = { x: 36, y: 433, w: 468, h: 37 };
export const RESULT_CUES = [at('result', 'steps') - 4, at('result', 'chart') - 4, at('result', 'total') - 4];
const SHORT = ['Data tab', 'From Web', 'Type the address', 'OK', 'Load', 'Insert tab', 'PivotTable', 'OK', 'Product line', 'Total', 'Insert tab', 'Column Chart', 'Clustered Column'];
const Side: React.FC<{ who: string; src: string; chart: typeof CH; total: typeof TT; dir: number }> = ({ who, src, chart, total, dir }) => {
  const f = useCurrentFrame(), i = ramp(f, 0, 18), [a, b, c] = RESULT_CUES.map((q) => ramp(f, q, 14)), k = 820 / chart.w, kt = 820 / total.w;
  return (
    <div style={{ position: 'absolute', left: dir < 0 ? 90 : 1010, top: 50, width: 820, fontFamily: SANS, color: C.ink, opacity: i, transform: `translateX(${(1 - i) * 160 * dir}px)` }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'baseline', height: 92 }}>
        <span style={{ fontSize: 60, fontWeight: 700, letterSpacing: '-.02em' }}>{who}</span>
        <span style={{ fontSize: 60, fontWeight: 600, opacity: a, transform: `translateY(${(1 - a) * 24}px)`, color: C.accent }}>13 steps</span>
      </div>
      <div style={{ position: 'relative', height: chart.h * k, borderRadius: 16, overflow: 'hidden', background: '#20242d', boxShadow: '0 0 0 1px rgba(255,255,255,.12), 0 30px 80px rgba(0,0,0,.5)' }}>
        <div style={{ position: 'absolute', inset: 0, padding: '26px 36px', display: 'grid', gridTemplateColumns: '1fr 1fr', gridTemplateRows: 'repeat(7, 1fr)', gridAutoFlow: 'column', fontSize: 32, fontWeight: 600, alignItems: 'center', whiteSpace: 'nowrap' }}>{SHORT.map((t, n) => { const q = ramp(f, RESULT_CUES[0] - 6 + n * 1.6, 9); return <div key={n} style={{ opacity: q, transform: `translateX(${(1 - q) * -18}px)`, display: 'flex', gap: 16 }}><span style={{ color: C.accent, width: 40, textAlign: 'right' }}>{n + 1}</span>{t}</div>; })}</div>
        <div style={{ position: 'absolute', inset: 0, clipPath: `inset(${(1 - b) * 100}% 0 0 0)`, background: '#fff' }}><div style={{ zoom: k }}><Cut src={src} pw={1920} ph={1080} r={chart} /></div></div>
      </div>
      <div style={{ position: 'relative', marginTop: 30, height: total.h * kt, borderRadius: 12, overflow: 'hidden', opacity: c, transform: `translateY(${(1 - c) * 40}px)`, boxShadow: `0 0 0 5px ${C.accent}` }}><div style={{ zoom: kt }}><Cut src={src} pw={1920} ph={1080} r={total} /></div></div>
    </div>
  );
};
export const SceneResult: React.FC = () => {
  const f = useCurrentFrame(), s = SHOTS.result;
  return (
    <AbsoluteFill><Backdrop y={45} /><AbsoluteFill style={{ transform: `scale(${1 + f * 0.00022})` }}>
      <Side who="You, once" src="res-you.png" chart={CH} total={TT} dir={-1} />
      <Side who="Claude, after" src="res-claude.png" chart={{ x: 880, y: 470, w: 892, h: 522.6 }} total={{ x: 36, y: 435.5, w: 460, h: 36 }} dir={1} />
      <div style={{ position: 'absolute', left: 0, right: 0, top: 800 }}><Spoken words={s.words} size={92} style={{ justifyContent: 'center' }} /></div></AbsoluteFill>
    </AbsoluteFill>
  );
};

// ================================================================ 14 outro: everything one recording made, around the wordmark
export const STAMP = at('outro', 'Step') - 2;
type El = { k: string; w: number; h: number; cx: number; cy: number; s: number; r: number; dx: number; dy: number; n: React.ReactNode };
const ELS: El[] = [
  { k: 'studio', w: 1920, h: 1080, cx: 300, cy: 190, s: 0.36, r: -5, dx: -600, dy: -200, n: <Tex src="ed3.png" w={1920} h={1080} /> },
  { k: 'guide', w: 1240, h: 1000, cx: 1745, cy: 225, s: 0.42, r: 4, dx: 600, dy: -160, n: <Tex src="guide0.png" w={1240} h={2000} /> },
  { k: 'steps', w: 1000, h: 540, cx: 965, cy: 120, s: 0.44, r: -1.5, dx: 0, dy: -420, n: <PileCard i={6} /> },
  { k: 'quiz', w: 1600, h: 1000, cx: 275, cy: 880, s: 0.36, r: 4, dx: -600, dy: 300, n: <Tex src="quiz1.png" w={1600} h={1000} /> },
  { k: 'video', w: 1920, h: 1080, cx: 800, cy: 985, s: 0.26, r: -2, dx: -60, dy: 440, n: <Tex src="tutorial.png" w={1920} h={1080} /> },
  { k: 'skill', w: 1400, h: 830, cx: 1690, cy: 880, s: 0.38, r: -4, dx: 620, dy: 260, n: <SkillDoc n={9999} scroll={430} hi={1} /> },
  { k: 'chart', w: 892, h: 522, cx: 1195, cy: 975, s: 0.4, r: 2.5, dx: 80, dy: 440, n: <Cut src="res-claude.png" pw={1920} ph={1080} r={{ x: 880, y: 470, w: 892, h: 522 }} /> },
];
export const elCue = (i: number) => -5 + i * 5;
export const SceneOutro: React.FC = () => {
  const f = useCurrentFrame(), s = SHOTS.outro, crane = ramp(f, 0, 40, E.swift), push = ramp(f, 36, s.dur - 36, E.smooth), back = ramp(f, STAMP - 6, 14, E.swift);
  const word = ramp(f, STAMP, 9, E.out), ring = ramp(f, STAMP + 3, 34), k = s.words.findIndex((w) => w.w === 'Record'), out = ramp(f, s.dur - 14, 13, E.swift);
  return (
    <AbsoluteFill style={{ background: C.bg }}><AbsoluteFill style={{ opacity: 1 - out }}>
      <Backdrop y={50} glow="rgba(76,141,255,0.16)" />
      <AbsoluteFill style={{ transform: `perspective(1400px) rotateX(${4 * (1 - crane)}deg) scale(${1.06 - 0.06 * crane + 0.03 * push})` }}>
        {ELS.map((e, i) => {
          const c = elCue(i); if (f < c) return null;
          const t = ramp(f, c, 13, E.over), land = interpolate(f, [c + 9, c + 12, c + 16], [0, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' });
          return <div key={e.k} style={{ position: 'absolute', left: e.cx - e.w / 2, top: e.cy - e.h / 2, width: e.w, height: e.h, borderRadius: 26, overflow: 'hidden', opacity: ramp(f, c, 3), filter: `brightness(${mix(1, 0.42, back)})`, transform: `translate(${e.dx * (1 - t)}px,${e.dy * (1 - t)}px) rotate(${e.r * (2 - t)}deg) scale(${e.s * (1.12 - 0.12 * t) * (1 - 0.015 * land)})`, boxShadow: '0 0 0 2px rgba(255,255,255,.14), 0 50px 120px rgba(0,0,0,.6)' }}>{e.n}</div>;
        })}
      </AbsoluteFill>
      <AbsoluteFill style={{ background: 'radial-gradient(1050px 400px at 50% 50%, rgba(17,19,24,.98) 45%, rgba(17,19,24,.72) 72%, transparent)', opacity: back }} />
      {ring > 0 && ring < 1 && <div style={{ position: 'absolute', left: 486, top: 470, width: 0, height: 0 }}><div style={{ position: 'absolute', left: -1500 * ring, top: -1500 * ring, width: 3000 * ring, height: 3000 * ring, borderRadius: '50%', border: `7px solid ${C.rec}`, opacity: 0.8 * (1 - ring) }} /></div>}
      <div style={{ position: 'absolute', left: 486, top: 470, transform: `translate(-50%,-50%) scale(${mix(1.7, 1, word)})`, opacity: word }}><Dot size={150} /></div>
      <div style={{ position: 'absolute', left: 604, top: 372, fontFamily: SANS, fontWeight: 700, fontSize: 142, letterSpacing: '-0.035em', color: C.ink, whiteSpace: 'pre', lineHeight: 1.25 }}>
        {'Step Recorder'.split('').map((c, i) => { const p = ramp(f, STAMP + i * 0.9, 9); return <span key={i} style={{ display: 'inline-block', whiteSpace: 'pre', opacity: p, transform: `scale(${mix(1.35, 1, p)})`, filter: p < 0.99 ? `blur(${(1 - p) * 6}px)` : undefined }}>{c}</span>; })}
      </div>
      <div style={{ position: 'absolute', left: 0, right: 0, top: 578 }}><Spoken words={s.words.slice(k)} size={64} weight={400} color={C.ink} style={{ justifyContent: 'center' }} /></div>
    </AbsoluteFill></AbsoluteFill>
  );
};
