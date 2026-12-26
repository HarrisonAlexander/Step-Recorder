import React from 'react';
import { AbsoluteFill, Easing, Img, interpolate, staticFile, useCurrentFrame } from 'remotion';
// Tokens copied from the Studio's own dark theme (src/StepRecorder/studio)
export const C = { bg: '#111318', side: '#14161c', panel: '#181b22', ink: '#e8eaef', ink2: '#c5cad4', muted: '#949bab', line: '#2a2f3a', accent: '#4c8dff', rec: '#dc2626', ok: '#4ade80' };
export const SANS = '"Segoe UI Variable Display","Segoe UI",sans-serif';
export const MONO = '"Cascadia Mono",Consolas,monospace';
export const E = {
  out: Easing.bezier(0.22, 1, 0.36, 1), snappy: Easing.bezier(0.16, 1, 0.3, 1), smooth: Easing.bezier(0.65, 0, 0.35, 1), swift: Easing.bezier(0.4, 0, 0.2, 1),
  exit: Easing.bezier(0.7, 0, 0.84, 0), over: Easing.bezier(0.34, 1.4, 0.44, 1), cam: Easing.bezier(0.33, 0, 0.15, 1), accel: Easing.bezier(0.5, 0, 0.25, 1),
};
export const ramp = (f: number, s: number, d: number, e: (t: number) => number = E.out) => interpolate(f, [s, s + d], [0, 1], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp', easing: e });
export const mix = (a: number, b: number, t: number) => a + (b - a) * t;

export const Backdrop: React.FC<{ x?: number; y?: number; glow?: string }> = ({ x = 50, y = 30, glow = 'rgba(76,141,255,0.13)' }) => (
  <AbsoluteFill style={{ background: `radial-gradient(1300px 900px at ${x}% ${y}%, ${glow}, transparent 70%), linear-gradient(180deg, #14161c, ${C.bg})` }} />
);

/** The product's brand dot: red centre in a light ring. */
export const Dot: React.FC<{ size: number; style?: React.CSSProperties }> = ({ size, style }) => (
  <div style={{ width: size, height: size, borderRadius: '50%', background: '#e9eaee', display: 'flex', alignItems: 'center', justifyContent: 'center', ...style }}>
    <div style={{ width: size * 0.62, height: size * 0.62, borderRadius: '50%', background: C.rec }} />
  </div>
);

export const Card: React.FC<{ children?: React.ReactNode; style?: React.CSSProperties }> = ({ children, style }) => (
  <div style={{ position: 'absolute', overflow: 'hidden', borderRadius: 18, background: C.panel, boxShadow: '0 0 0 1px rgba(255,255,255,.1), 0 40px 110px rgba(0,0,0,.6), 0 8px 24px rgba(0,0,0,.4)', ...style }}>{children}</div>
);

// ---------------------------------------------------------------- page camera (CSS zoom keeps text sharp)
export type Key = { f: number; cx: number; cy: number; z: number; rx?: number; ry?: number; rz?: number };
export const camAt = (keys: Key[], f: number, ease: (t: number) => number = E.cam): Required<Key> => {
  let a = keys[0], b = keys[0];
  if (f >= keys[keys.length - 1].f) a = b = keys[keys.length - 1];
  else for (let i = 0; i < keys.length - 1; i++) if (f >= keys[i].f && f <= keys[i + 1].f) { a = keys[i]; b = keys[i + 1]; break; }
  const t = a === b ? 0 : ramp(f, a.f, b.f - a.f, ease), m = (k: 'cx' | 'cy' | 'z' | 'rx' | 'ry' | 'rz') => mix(a[k] ?? 0, b[k] ?? 0, t);
  return { f, cx: m('cx'), cy: m('cy'), z: m('z'), rx: m('rx'), ry: m('ry'), rz: m('rz') };
};
export const Cam: React.FC<{ keys: Key[]; w: number; h: number; radius?: number; bg?: string; children: React.ReactNode; ease?: (t: number) => number }> = ({ keys, w, h, radius = 0, bg, children, ease }) => {
  const k = camAt(keys, useCurrentFrame(), ease);
  const flat = !keys.some((q) => q.rx || q.ry || q.rz);
  return (
    <AbsoluteFill style={{ overflow: 'hidden', perspective: flat ? undefined : 2200, perspectiveOrigin: '960px 540px' }}>
      <div style={{ position: 'absolute', left: 0, top: 0, width: w, height: h, zoom: k.z, background: bg, borderRadius: radius, transformOrigin: `${k.cx}px ${k.cy}px`,
        transform: `translate(${960 / k.z - k.cx}px, ${540 / k.z - k.cy}px)` + (flat ? '' : ` rotateY(${k.ry}deg) rotateX(${k.rx}deg) rotateZ(${k.rz}deg)`) }}>{children}</div>
    </AbsoluteFill>
  );
};
export const Tex: React.FC<{ src: string; x?: number; y?: number; w: number; h: number; style?: React.CSSProperties }> = ({ src, x = 0, y = 0, w, h, style }) => (
  <Img src={staticFile(`tex/${src}`)} style={{ position: 'absolute', left: x, top: y, width: w, height: h, display: 'block', maxWidth: 'none', ...style }} />
);
/** A rectangle cut from a larger capture. */
export const Cut: React.FC<{ src: string; pw: number; ph: number; r: { x: number; y: number; w: number; h: number }; style?: React.CSSProperties; children?: React.ReactNode }> = ({ src, pw, ph, r, style, children }) => (
  <div style={{ position: 'absolute', width: r.w, height: r.h, overflow: 'hidden', ...style }}><Tex src={src} x={-r.x} y={-r.y} w={pw} h={ph} />{children}</div>
);

export const Cursor: React.FC<{ path: { f: number; x: number; y: number }[]; clicks?: number[]; size?: number }> = ({ path, clicks = [], size = 54 }) => {
  const f = useCurrentFrame();
  let x = path[0].x, y = path[0].y;
  for (let i = 0; i < path.length - 1; i++) if (f >= path[i].f) { const t = ramp(f, path[i].f, path[i + 1].f - path[i].f, E.smooth); x = mix(path[i].x, path[i + 1].x, t); y = mix(path[i].y, path[i + 1].y, t); }
  const press = Math.max(0, ...clicks.map((c) => interpolate(f, [c - 3, c, c + 5], [0, 1, 0], { extrapolateLeft: 'clamp', extrapolateRight: 'clamp' })));
  return (<>
    {clicks.map((c) => { const t = ramp(f, c, 16); return f >= c && t < 1 ? <div key={c} style={{ position: 'absolute', left: x - size * 1.3 * t, top: y - size * 1.3 * t, width: size * 2.6 * t, height: size * 2.6 * t, borderRadius: '50%', border: `${size * 0.09}px solid ${C.accent}`, opacity: 1 - t }} /> : null; })}
    <svg width={size} height={size} viewBox="0 0 24 24" style={{ position: 'absolute', left: x - size * 0.17, top: y - size * 0.09, transform: `scale(${1 - 0.14 * press})`, transformOrigin: '17% 9%', filter: 'drop-shadow(0 3px 5px rgba(0,0,0,.45))' }}>
      <path d="M4 2 L4 19.5 L8.4 15.4 L11.2 21.8 L14 20.6 L11.2 14.3 L17.2 14 Z" fill="#fff" stroke="#111" strokeWidth="1.3" strokeLinejoin="round" />
    </svg>
  </>);
};

/** Words that surface from blur exactly when they are spoken (blur-slide card: one progress drives all three channels). */
export const Spoken: React.FC<{ words: { w: string; f: number }[]; size: number; weight?: number; color?: string; style?: React.CSSProperties }> = ({ words, size, weight = 700, color = C.ink, style }) => {
  const f = useCurrentFrame();
  return (
    <div style={{ display: 'flex', flexWrap: 'wrap', columnGap: '0.26em', fontFamily: SANS, fontSize: size, fontWeight: weight, letterSpacing: size > 80 ? '-0.03em' : '-0.012em', lineHeight: 1.12, color, ...style }}>
      {words.map((w, i) => { const p = ramp(f, w.f - 4, 20); return <span key={i} style={{ opacity: p, transform: `translateY(${(1 - p) * size * 0.36}px)`, filter: p < 0.99 ? `blur(${(1 - p) * size * 0.1}px)` : undefined }}>{w.w}</span>; })}
    </div>
  );
};

export const Caption: React.FC<{ words: { w: string; f: number }[]; duration: number; size?: number }> = ({ words, duration, size = 56 }) => {
  const f = useCurrentFrame(), i = ramp(f, 0, 6), o = 1 - ramp(f, duration - 4, 4, E.swift);
  return (
    <div style={{ position: 'absolute', left: 0, right: 0, bottom: 52, display: 'flex', justifyContent: 'center', opacity: Math.min(i, o) }}>
      <div style={{ padding: '10px 32px 15px', borderRadius: 18, background: 'rgba(13,15,19,.93)', boxShadow: '0 0 0 1px rgba(255,255,255,.12), 0 14px 40px rgba(0,0,0,.45)', fontFamily: SANS, fontWeight: 600, fontSize: size, letterSpacing: '-0.012em', lineHeight: 1.2, whiteSpace: 'pre' }}>
        {words.map((w, k) => <span key={k} style={{ color: f >= w.f - 1 ? '#fff' : 'rgba(255,255,255,.5)' }}>{w.w}{k < words.length - 1 ? ' ' : ''}</span>)}
      </div>
    </div>
  );
};
export const Pill: React.FC<{ children: React.ReactNode; style?: React.CSSProperties }> = ({ children, style }) => (
  <div style={{ position: 'absolute', display: 'flex', alignItems: 'center', gap: 16, padding: '9px 26px 12px', borderRadius: 40, background: 'rgba(13,15,19,.93)', boxShadow: '0 0 0 1px rgba(255,255,255,.14), 0 14px 40px rgba(0,0,0,.4)', color: C.ink, fontFamily: SANS, fontWeight: 600, fontSize: 36, ...style }}>{children}</div>
);
