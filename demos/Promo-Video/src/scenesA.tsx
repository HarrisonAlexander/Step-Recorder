import React from 'react';
import { AbsoluteFill, Img, OffthreadVideo, Sequence, interpolate, staticFile, useCurrentFrame } from 'remotion';
import L from './layout.json';
import { SHOTS, at, lb } from './timeline';
import { Backdrop, C, Cam, Card, Cursor, Cut, Dot, E, Key, SANS, Spoken, Tex, mix, ramp } from './ui';

const Clip: React.FC<{ src: string; rate?: number; style?: React.CSSProperties }> = ({ src, rate = 1, style }) => <OffthreadVideo muted src={staticFile(`clips/${src}`)} playbackRate={rate} style={{ position: 'absolute', width: '100%', height: '100%', ...style }} />;

// ================================================================ 1 hook
export const SceneHook: React.FC = () => {
  const f = useCurrentFrame(), s = SHOTS.hook, i = s.words.findIndex((w) => w.w === 'And');
  const turn = ramp(f, s.words[i].f - 10, 22, E.smooth), out = ramp(f, s.dur - 7, 7, E.exit);
  return (
    <AbsoluteFill style={{ background: C.bg }}>
      <AbsoluteFill style={{ opacity: ramp(f, 0, 20) * mix(0.5, 0.22, turn), transform: `scale(${1.03 + f * 0.0004})`, filter: `saturate(${mix(1, 0.2, turn)})` }}><Clip src="hook.mp4" /></AbsoluteFill>
      <AbsoluteFill style={{ background: 'linear-gradient(90deg, rgba(17,19,24,.93) 0%, rgba(17,19,24,.8) 60%, rgba(17,19,24,.4) 100%)' }} />
      <AbsoluteFill style={{ opacity: 1 - out }}>
        <div style={{ position: 'absolute', left: 150, top: mix(380, 210, turn), width: 1760, opacity: mix(1, 0.4, turn) }}>
          <Spoken words={s.words.slice(0, 4)} size={112} /><Spoken words={s.words.slice(4, i)} size={112} weight={400} />
        </div>
        <div style={{ position: 'absolute', left: 150, top: 590, width: 1760 }}><Spoken words={s.words.slice(i)} size={112} /></div>
      </AbsoluteFill>
    </AbsoluteFill>
  );
};

// ================================================================ 2 brand
export const SceneBrand: React.FC = () => {
  const f = useCurrentFrame(), s = SHOTS.brand;
  const pop = ramp(f, 1, 14, E.over), slide = ramp(f, at('brand', 'Step') - 8, 20, E.swift), up = ramp(f, at('brand', 'You') - 10, 22, E.smooth);
  const k = s.words.findIndex((w) => w.w === 'You');
  const rings = [1, lb('brand', 16), lb('brand', 18)];
  const DX = -474;
  return (
    <AbsoluteFill><Backdrop y={45} glow="rgba(220,38,38,0.12)" />
      <AbsoluteFill style={{ transform: `translateY(${-70 * up}px) scale(${1 + f * 0.00012})` }}>
        {rings.map((r) => { const t = ramp(f, r, 34), R = 90 + 330 * t; return f >= r && t < 1 ? <div key={r} style={{ position: 'absolute', left: 960 + DX * slide - R, top: 520 - R, width: 2 * R, height: 2 * R, borderRadius: '50%', border: `5px solid ${C.rec}`, opacity: 0.6 * (1 - t) }} /> : null; })}
        <div style={{ position: 'absolute', left: 960 + DX * slide, top: 520, transform: `translate(-50%,-50%) scale(${pop * mix(1.25, 1, slide)})` }}><Dot size={150} /></div>
        <div style={{ position: 'absolute', left: 604, top: 422, fontFamily: SANS, fontWeight: 700, fontSize: 142, letterSpacing: '-0.035em', color: C.ink, whiteSpace: 'pre', lineHeight: 1.25 }}>
          {'Step Recorder'.split('').map((c, i) => { const p = ramp(f, at('brand', 'Step') + 3 + i * 1.1, 15); return <span key={i} style={{ display: 'inline-block', whiteSpace: 'pre', opacity: p, transform: `translateX(${(1 - p) * -36}px)`, filter: p < 0.99 ? `blur(${(1 - p) * 8}px)` : undefined }}>{c}</span>; })}
        </div>
      </AbsoluteFill>
      <div style={{ position: 'absolute', left: 0, right: 0, top: 620 }}><Spoken words={s.words.slice(k)} size={66} weight={400} color={C.ink2} style={{ justifyContent: 'center' }} /></div>
    </AbsoluteFill>
  );
};

// ================================================================ 3 record: press record -> work -> thirteen steps pile up
export const STEP_TEXT = ['Select the Data tab', 'Click From Web', 'Type the address', 'Click OK', 'Click Load', 'Select the Insert tab', 'Click PivotTable', 'Click OK', 'Tick Product line', 'Tick Total', 'Select the Insert tab', 'Click Insert Column Chart', 'Select Clustered Column'];
const SIZES: Record<number, [number, number]> = { 3: [702, 222], 4: [702, 222], 5: [880, 660], 8: [396, 283] };
export const PILE0 = lb('record', 35);                       // first card lands on beat 35, then every half beat
export const cardCue = (i: number) => lb('record', 35 + i * 0.5);
export const PileCard: React.FC<{ i: number; w?: number }> = ({ i, w = 1000 }) => {
  const [iw, ih] = SIZES[i + 1] ?? [1842, 995], h = w * 0.54, k = Math.min(w / iw, h / ih);
  return <div style={{ width: w, height: h, borderRadius: 14, overflow: 'hidden', background: '#20242d', boxShadow: '0 0 0 1px rgba(255,255,255,.16), 0 18px 44px rgba(0,0,0,.5)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}><Img src={staticFile(`tex/steps/${String(i + 1).padStart(2, '0')}.jpeg`)} style={{ width: iw * k, height: ih * k }} /></div>;
};
export const pose = (i: number) => ({ x: (((i * 7) % 9) - 4) * 9, y: 30 - i * 5, r: (((i * 11) % 7) - 3) * 1.1 });
export const SceneRecord: React.FC = () => {
  const f = useCurrentFrame(), click = at('record', 'record') + 4, cutA = lb('record', 29.5), M = L.modal, S = L.start;
  const keys: Key[] = [{ f: 0, cx: 960, cy: 540, z: 1.35 }, { f: 24, cx: 960, cy: 560, z: 1.72 }, { f: cutA, cx: 1000, cy: 590, z: 1.8 }];
  const iris = ramp(f, click + 6, cutA - click - 6, E.exit), IR = 1900 * iris;
  const toPile = ramp(f, PILE0 - 12, 18, E.swift);
  const n = Array.from({ length: 13 }, (_, i) => cardCue(i)).filter((c) => f >= c).length;
  const bump = n ? ramp(f, cardCue(n - 1), 7) : 1;
  return (
    <AbsoluteFill><Backdrop x={38} y={40} />
      {f < cutA ? (<>
        <Cam keys={keys} w={1920} h={1080}>
          <Tex src="st-new1.png" w={1920} h={1080} />
          <div style={{ position: 'absolute', left: S.x, top: S.y, width: S.w, height: S.h, borderRadius: 7, background: '#000', opacity: 0.28 * interpolate(f, [click - 2, click, click + 8], [0, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' }) }} />
          <Cursor size={34} clicks={[click]} path={[{ f: 0, x: M.x + 80, y: M.y + 420 }, { f: click - 5, x: S.x + 64, y: S.y + 21 }]} />
        </Cam>
        {/* the red button becomes the cut: a circle grows out of Start recording */}
        {iris > 0 && <div style={{ position: 'absolute', left: 960 + (S.x + 64 - 1000) * 1.8 - IR, top: 540 + (S.y + 20 - 590) * 1.8 - IR, width: 2 * IR, height: 2 * IR, borderRadius: '50%', background: C.rec }} />}
      </>) : (<>
        {f < PILE0 + 20 && <Card style={{ left: mix(160, 80, toPile), top: mix(70, 150, toPile), width: 1600, height: 900, transformOrigin: '0 0', transform: `scale(${mix(1, 0.69, toPile)})`, opacity: 1 - ramp(f, PILE0 + 6, 14), boxShadow: `0 0 0 5px ${C.rec}, 0 40px 110px rgba(0,0,0,.6)` }}><Sequence from={cutA} layout="none"><Clip src="work.mp4" /></Sequence></Card>}
        <AbsoluteFill style={{ background: C.rec, clipPath: `circle(${(1 - ramp(f, cutA, 14, E.out)) * 120}% at 50% 50%)` }} />
      </>)}
      {f >= PILE0 - 8 && Array.from({ length: 13 }, (_, i) => {
        const c = cardCue(i); if (f < c - 7) return null;
        const t = interpolate(f, [c - 7, c], [0, 1], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp', easing: E.accel }), p = pose(i), sq = interpolate(f, [c, c + 2, c + 7], [0, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' });
        return <div key={i} style={{ position: 'absolute', left: 130 + p.x, top: 210 + p.y, opacity: Math.min(1, t * 2.5), transform: `translateY(${(1 - t) * -260}px) rotate(${p.r + (1 - t) * 7}deg) scale(${1 + 0.16 * (1 - t) - 0.014 * sq})` }}><PileCard i={i} /></div>;
      })}
      {n > 0 && <div style={{ position: 'absolute', left: 1260, top: 250, fontFamily: SANS, color: C.ink, opacity: ramp(f, PILE0, 8) }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 20, fontSize: 40, fontWeight: 600, color: C.muted }}><Dot size={40} />Steps captured</div>
        <div style={{ fontSize: 300, fontWeight: 700, lineHeight: 1.08, letterSpacing: '-0.05em', fontVariantNumeric: 'tabular-nums', transform: `scale(${1 + 0.05 * (1 - bump)})`, transformOrigin: '0 60%' }}>{n}</div>
        <div style={{ fontSize: 46, fontWeight: 600, width: 600, lineHeight: 1.2 }}>{STEP_TEXT[n - 1]}</div>
      </div>}
    </AbsoluteFill>
  );
};

// ================================================================ 4 why
export const SceneWhy: React.FC = () => {
  const f = useCurrentFrame(), q = '“A thousand rows is too many to read. A PivotTable adds them up.”';
  const n = Math.floor(interpolate(f, [22, 100], [0, q.length], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' })), inn = ramp(f, 0, 18), b = ramp(f, 8, 16);
  return (
    <AbsoluteFill><Backdrop x={30} />
      <Card style={{ left: 90, top: 150, width: 900, height: 700, background: '#fff', transform: `translateX(${(1 - inn) * -120}px) scale(${1 + f * 0.0002})`, opacity: inn }}>
        <div style={{ position: 'absolute', width: 1920, height: 1080, left: 450 - 960 * 1.7, top: 350 - 505 * 1.7, transformOrigin: '0 0', transform: 'scale(1.7)' }}><Clip src="why.mp4" rate={0.72} /></div>
      </Card>
      <div style={{ position: 'absolute', left: 1060, top: 250, width: 800, fontFamily: SANS, opacity: b, transform: `translateY(${(1 - b) * 30}px)` }}>
        <div style={{ display: 'inline-block', padding: '4px 24px 9px', borderRadius: 12, background: C.accent, color: '#fff', fontSize: 44, fontWeight: 700 }}>Why</div>
        <div style={{ marginTop: 34, fontSize: 66, fontWeight: 600, lineHeight: 1.2, letterSpacing: '-0.022em', color: C.ink }}>{q.slice(0, n)}<span style={{ opacity: 0 }}>{q.slice(n)}</span></div>
      </div>
    </AbsoluteFill>
  );
};

// ================================================================ 5 guide
const G = L.guide;
export const STOP_CLICK = at('guide', 'stop') + 2;
export const GUIDE_CUES = [STOP_CLICK + 22, STOP_CLICK + 37, STOP_CLICK + 52];
export const SceneGuide: React.FC = () => {
  const f = useCurrentFrame(), step = at('guide', 'Every'), why = at('guide', 'your'), w = G.whys[0], S = STOP_CLICK;
  const keys: Key[] = [
    { f: S + 2, cx: 70, cy: 1100, z: 0.36, rx: 26, rz: -4 }, { f: S + 24, cx: 70, cy: 1500, z: 0.42, rx: 0, rz: 0 }, { f: S + 66, cx: 80, cy: 1500, z: 0.425 }, { f: step + 24, cx: 620, cy: 2300, z: 1.12 },
    { f: why - 14, cx: 620, cy: 5560, z: 1.12 }, { f: why + 22, cx: 440, cy: 6190, z: 2.35 }, { f: SHOTS.guide.dur, cx: 440, cy: 6185, z: 2.45 }];
  const slots = [G.imgs[0], G.imgs[2], G.imgs[4]], hi = ramp(f, at('guide', 'right') - 4, 18, E.swift), rise = ramp(f, S + 2, 24);
  const bar = ramp(f, 0, 12), barOut = ramp(f, S + 3, 13, E.exit), K = 2.2;
  const PX = -1100, PY = 1250, PW = 1000;
  return (
    <AbsoluteFill><Backdrop x={60} y={20} />
      {barOut < 1 && <div style={{ position: 'absolute', left: 960 - 382 * K, top: 440 - 40 * K, opacity: bar, transform: `translateY(${(1 - bar) * 60 - barOut * 800}px)` }}>
        <div style={{ zoom: K }}><Cut src="toolbar.png" pw={790} ph={96} r={{ x: 11, y: 3, w: 764, h: 79 }} style={{ borderRadius: 4, boxShadow: '0 14px 40px rgba(0,0,0,.6)' }}>
          <div style={{ position: 'absolute', left: 692, top: 41, width: 62, height: 27, borderRadius: 3, background: '#000', opacity: 0.25 * interpolate(f, [S - 2, S, S + 8], [0, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' }) }} />
        </Cut></div>
        <Cursor size={64} clicks={[S]} path={[{ f: 0, x: 1180, y: 330 }, { f: S - 4, x: 723 * K, y: 57 * K }]} />
      </div>}
      {f > S + 1 && <AbsoluteFill style={{ transform: `translateY(${(1 - rise) * 1000}px)` }}>
        <Cam keys={keys} w={1240} h={G.h} radius={18} bg="#f5f7fa">
          {G.tiles.map((t, i) => <Tex key={i} src={`guide${i}.png`} y={t.y} w={1240} h={t.h} style={i === 0 ? { borderRadius: '18px 18px 0 0' } : undefined} />)}
          {slots.map((r, i) => (f < GUIDE_CUES[i] + 12 ? <div key={i} style={{ position: 'absolute', left: r.x, top: r.y, width: r.w, height: r.h, background: '#dfe4ec', borderRadius: 8 }} /> : null))}
          {[...Array(13).keys()].reverse().map((i) => {
            const p = pose(12 - i);
            if (i >= 3) return <div key={i} style={{ position: 'absolute', left: PX + p.x, top: PY + p.y, transform: `rotate(${p.r}deg)` }}><PileCard i={i} w={PW} /></div>;
            const t = ramp(f, GUIDE_CUES[i], 12, E.accel), r = slots[i];
            if (t >= 1) return null;
            return <Img key={i} src={staticFile(`tex/steps/0${i + 1}.jpeg`)} style={{ position: 'absolute', left: mix(PX + p.x, r.x, t), top: mix(PY + p.y, r.y, t), width: mix(PW, r.w, t), borderRadius: 10, boxShadow: `0 ${10 + 40 * Math.sin(t * Math.PI)}px 60px rgba(0,0,0,.4)`, transform: `rotate(${p.r * (1 - t)}deg) scale(${1 + 0.07 * Math.sin(t * Math.PI)})` }} />;
          })}
          <div style={{ position: 'absolute', left: w.x - 10, top: w.y - 6, height: w.h + 12, width: (w.w + 20) * hi, borderRadius: 7, background: 'rgba(76,141,255,.2)', boxShadow: `0 0 0 2px ${C.accent}`, opacity: hi > 0 ? 1 : 0 }} />
        </Cam>
      </AbsoluteFill>}
    </AbsoluteFill>
  );
};

// ================================================================ 6 studio
const s1 = L.step1, s2 = L.step2;
export const STUDIO = { type0: at('studio', 'Reword') - 2, type1: at('studio', 'step') + 5, lift: at('studio', 'change') + 4, drop: at('studio', 'order') + 9, red: at('studio', 'anything') };
export const SceneStudio: React.FC = () => {
  const f = useCurrentFrame(), T = STUDIO, DY = s2.y - s1.y, PAGE = 1010;
  const keys: Key[] = [{ f: 0, cx: 960, cy: 600, z: 0.92, rx: 14 }, { f: 24, cx: 960, cy: 540, z: 1.0 }, { f: T.type0 - 16, cx: 960, cy: 540, z: 1.02 }, { f: T.type0 + 4, cx: 775, cy: 285, z: 2.35 }, { f: T.type1 + 2, cx: 775, cy: 285, z: 2.4 },
    { f: T.lift, cx: 1110, cy: 620, z: 1.08 }, { f: T.drop + 3, cx: 1110, cy: 620, z: 1.08 }, { f: T.red, cx: 1250, cy: s1.y + 150, z: 2.7 }, { f: SHOTS.studio.dur, cx: 1250, cy: s1.y + 150, z: 2.76 }];
  const tp = interpolate(f, [T.type0, T.type1], [0, 1], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' });
  const tex = f < T.type0 - 3 ? 'ed0.png' : f < T.type1 + 3 ? 'ed2.png' : 'ed3.png';
  const scroll = ramp(f, T.type1 + 4, T.lift - T.type1 - 4, E.smooth) * (1 - ramp(f, T.drop + 5, T.red - T.drop - 6, E.smooth));
  const mv = ramp(f, T.lift + 3, T.drop - T.lift - 3, E.smooth), up = ramp(f, T.lift, 6) * (1 - ramp(f, T.drop - 1, 6));
  const drag = ramp(f, T.red + 2, 13, E.swift), done = f >= T.red + 17, R = L.redact, IE = L.instrEdit, TW = 306, OX = 420, OY = 146;
  const badge = (n: number) => <div style={{ position: 'absolute', left: 41, top: 11, width: 28, height: 28, borderRadius: 14, background: C.accent, color: '#fff', fontFamily: SANS, fontWeight: 600, fontSize: 14, lineHeight: '27px', textAlign: 'center' }}>{n}</div>;
  const card = (src: string, y: number, n: number, u = 0) => (
    <div style={{ position: 'absolute', left: s1.x - OX, top: y - OY, width: s1.w, height: s1.h, borderRadius: 10, overflow: 'hidden', transform: `scale(${1 + 0.035 * u}) rotate(${-0.7 * u}deg)`, boxShadow: `0 ${40 * u}px ${90 * u}px rgba(0,0,0,.7), 0 0 0 ${3 * u}px ${C.accent}` }}><Tex src={src} w={s1.w} h={s1.h} />{f >= T.drop && badge(n)}</div>);
  const gx = s2.x + 20 - 22 * up;
  return (
    <AbsoluteFill><Backdrop />
      <Cam keys={keys} w={1920} h={1130} bg="#111318">
        <Tex src={tex} w={1920} h={1080} />
        {f >= T.type0 - 3 && f < T.type1 + 3 && <>
          <div style={{ position: 'absolute', left: IE.x + 9 + TW * tp, top: IE.y + 4, right: 1920 - IE.x - IE.w + 5, height: IE.h - 8, background: '#181b22' }} />
          <div style={{ position: 'absolute', left: IE.x + 10 + TW * tp, top: IE.y + 9, width: 1.5, height: 20, background: C.ink }} /></>}
        {f >= T.type1 + 4 && <div style={{ position: 'absolute', left: OX, top: OY, width: 1400, height: 1130 - OY, overflow: 'hidden', background: '#111318' }}>
          <div style={{ position: 'absolute', inset: 0, transform: `translateY(${-PAGE * scroll}px)` }}>
            <Cut src={done ? 'ed4.png' : 'ed3.png'} pw={1920} ph={1080} r={s1} style={{ left: s1.x - OX, top: s1.y - OY, borderRadius: 10 }}>
              {drag > 0 && <div style={{ position: 'absolute', left: R.x - s1.x - 3, top: R.y - s1.y - 2, width: (R.w + 6) * drag, height: R.h + 4, borderRadius: 3, background: '#000', boxShadow: `0 0 0 ${2 + (done ? 5 * (1 - ramp(f, T.red + 17, 12)) : 0)}px ${C.accent}` }} />}
            </Cut>
            <Cut src="ed3.png" pw={1920} ph={1080} r={s2} style={{ left: s2.x - OX, top: s2.y - OY, borderRadius: 10, height: 438 }} />
          </div>
          {scroll > 0 && <div style={{ position: 'absolute', inset: 0, transform: `translateY(${PAGE * (1 - scroll)}px)` }}>
            {card('step9.png', s1.y + DY * mv, 10)}{card('step10.png', s2.y - DY * mv, 9, up)}
          </div>}
        </div>}
        {f >= T.lift - 6 && f < T.drop + 8 && <Cursor size={40} path={[{ f: T.lift - 6, x: s2.x + 130, y: s2.y - 60 }, { f: T.lift, x: gx, y: s2.y + 26 }, { f: T.lift + 3, x: gx, y: s2.y + 26 }, { f: T.drop, x: gx, y: s1.y + 26 }]} />}
        {f >= T.red - 6 && <Cursor size={20} path={[{ f: T.red - 6, x: R.x - 60, y: R.y + 50 }, { f: T.red + 2, x: R.x, y: R.y }, { f: T.red + 15, x: R.x + R.w, y: R.y + R.h }]} />}
      </Cam>
    </AbsoluteFill>
  );
};

// ================================================================ 7 publish
export const PUBLISH_CLICK = at('publish', 'publish') + 3;
export const pubCue = (i: number) => lb('publish', 92.5 + i * 0.5);
export const ScenePublish: React.FC = () => {
  const f = useCurrentFrame(), B = L.pubBtn, c = PUBLISH_CLICK, open = ramp(f, c + 1, 9), menu = { x: 1562, y: 61, w: 287, h: 341 };
  const keys: Key[] = [{ f: 0, cx: 1180, cy: 420, z: 1.2 }, { f: c, cx: 1500, cy: 280, z: 1.6 }, { f: c + 26, cx: 1640, cy: 244, z: 2.2 }, { f: SHOTS.publish.dur, cx: 1640, cy: 244, z: 2.23 }];
  const items = L.pubItems.slice(0, 6);
  let cur = -1; items.forEach((_, i) => { if (f >= pubCue(i)) cur = i; });
  const settle = f >= pubCue(6);
  return (
    <AbsoluteFill><Backdrop />
      <Cam keys={keys} w={1920} h={1080} bg={C.bg}>
        <Tex src="ed3.png" w={1920} h={1080} />
        <div style={{ position: 'absolute', left: L.redact.x - 3, top: L.redact.y - 2, width: L.redact.w + 6, height: L.redact.h + 4, borderRadius: 3, background: '#000', boxShadow: `0 0 0 2px ${C.accent}` }} />
        <div style={{ position: 'absolute', inset: 0, background: 'rgba(8,9,12,.62)', opacity: open }} />
        <Cut src="pub.png" pw={1920} ph={1080} r={{ x: B.x, y: B.y, w: B.w, h: B.h }} style={{ left: B.x, top: B.y, borderRadius: 7 }} />
        {f > c && <Cut src="pub.png" pw={1920} ph={1080} r={menu} style={{ left: menu.x, top: menu.y, borderRadius: 11, opacity: open, transform: `translateY(${(1 - open) * -14}px) scale(${mix(0.94, 1, open)})`, transformOrigin: '85% 0', boxShadow: '0 20px 60px rgba(0,0,0,.7), 0 0 0 1px rgba(255,255,255,.1)' }}>
          {items.map((it, i) => { const on = settle ? [0, 2, 4].includes(i) : i === cur; return on ? <div key={i} style={{ position: 'absolute', left: it.x - menu.x, top: it.y - menu.y, width: it.w, height: it.h, borderRadius: 8, background: 'rgba(76,141,255,.2)', boxShadow: `inset 0 0 0 1.7px ${C.accent}`, opacity: settle ? ramp(f, pubCue(6), 8) : 1 }} /> : null; })}
        </Cut>}
        <Cursor size={26} clicks={[c]} path={[{ f: 0, x: 1480, y: 330 }, { f: c - 3, x: B.x + 50, y: B.y + 19 }, { f: c + 10, x: B.x + 50, y: B.y + 19 }, { f: Math.max(c + 24, pubCue(0)), x: 1905, y: 120 }]} />
      </Cam>
    </AbsoluteFill>
  );
};
